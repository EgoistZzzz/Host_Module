using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;
using MotorHost;

namespace PhaseCurrentHost
{
    // Same corner-anchored card interaction as the CAN plot, with a series identity.
    internal sealed class ScopeAnnotation
    {
        internal readonly ScopeSeries Series;
        internal readonly CurrentSample Sample;
        internal PlotLabelQuadrant Quadrant = PlotLabelQuadrant.UpperRight;
        internal ScopeAnnotation(ScopeSeries series, CurrentSample sample) { Series = series; Sample = sample; }
    }

    public sealed partial class CurrentPlot
    {
        readonly List<ScopeAnnotation> annotations = new List<ScopeAnnotation>();
        List<ScopeAnnotation> selectionBeforeClick;
        ScopeAnnotation draggedAnnotation;
        bool annotationMoved;
        Point annotationDragOrigin;
        internal ScopeAnnotation[] Annotations { get { return annotations.ToArray(); } }
        public bool IsDraggingAnnotation { get { return draggedAnnotation != null; } }
        public string SelectedPointText { get { return annotations.Count == 0 ? "" : PointText(annotations[annotations.Count - 1]); } }

        string PointText(ScopeAnnotation item)
        {
            return "时间：" + item.Sample.Seconds.ToString("0.######", CultureInfo.InvariantCulture) + " s\n" +
                item.Series.Signal + "：" + item.Sample.Value(item.Series.Signal.Index).ToString("G7", CultureInfo.InvariantCulture);
        }
        void PruneAnnotations()
        {
            if (annotations.Count == 0) return;
            annotations.RemoveAll(delegate(ScopeAnnotation item) {
                return !Series.Contains(item.Series) || (IsSampleRetained != null
                    ? !IsSampleRetained(item.Series, item.Sample) : Array.IndexOf(item.Series.Samples, item.Sample) < 0);
            });
            if (draggedAnnotation != null && !annotations.Contains(draggedAnnotation)) EndPan();
        }
        public void ClearSelections() { EndPan(); annotations.Clear(); selectionBeforeClick = null; Invalidate(); }
        void RestoreBeforeDoubleClick()
        {
            if (selectionBeforeClick == null) return;
            annotations.Clear(); annotations.AddRange(selectionBeforeClick); selectionBeforeClick = null; PruneAnnotations();
        }
        public bool SelectPointAt(Point point)
        {
            if (HitTest(point) != PhaseCurrentHost.PlotZoomRegion.PlotArea) return false;
            double bestDistance = Math.Pow(8 * MotorHost.DisplayLayout.DpiFor(this) / 96.0, 2);
            ScopeSeries bestSeries = null; CurrentSample bestSample = default(CurrentSample);
            foreach (var series in Series) {
                RectangleF plot = PlotBounds(series);
                foreach (var sample in series.Samples) {
                    if (!SampleVisible(sample, series)) continue;
                    PointF location = SampleLocation(sample, series, plot);
                    double distance = Math.Pow(location.X - point.X, 2) + Math.Pow(location.Y - point.Y, 2);
                    if (distance > bestDistance) continue;
                    bestDistance = distance; bestSeries = series; bestSample = sample;
                }
            }
            if (bestSeries == null) { annotations.Clear(); Invalidate(); return false; }
            int index = annotations.FindIndex(delegate(ScopeAnnotation item) { return item.Series == bestSeries && item.Sample.Equals(bestSample); });
            if (index >= 0) annotations.RemoveAt(index);
            else annotations.Add(new ScopeAnnotation(bestSeries, bestSample));
            Invalidate(); return true;
        }
        RectangleF LabelBounds(Graphics graphics, Rectangle bounds, float scale, ScopeAnnotation item, out string label)
        {
            RectangleF plot = PlotBounds(bounds, scale, LaneOf(item.Series));
            PointF anchor = SampleLocation(item.Sample, item.Series, plot); label = PointText(item);
            SizeF measured = graphics.MeasureString(label, Font);
            SizeF size = new SizeF((float)Math.Ceiling(measured.Width) + 14 * scale, (float)Math.Ceiling(measured.Height) + 8 * scale);
            if (size.Height > Math.Max(anchor.Y - bounds.Top, bounds.Bottom - anchor.Y) - 2 * scale) {
                label = label.Replace("\n", "  "); measured = graphics.MeasureString(label, Font);
                size = new SizeF((float)Math.Ceiling(measured.Width) + 14 * scale, (float)Math.Ceiling(measured.Height) + 8 * scale);
            }
            RectangleF wanted = PlotAnnotation.Bounds(anchor, size, item.Quadrant);
            RectangleF available = bounds; available.Inflate(-scale, -scale);
            if (available.Contains(wanted)) return wanted;
            foreach (PlotLabelQuadrant quadrant in Enum.GetValues(typeof(PlotLabelQuadrant))) {
                RectangleF alternate = PlotAnnotation.Bounds(anchor, size, quadrant);
                if (available.Contains(alternate)) return alternate;
            }
            return wanted;
        }
        public RectangleF AnnotationBounds(int index)
        {
            if (index < 0 || index >= annotations.Count || !SampleVisible(annotations[index].Sample, annotations[index].Series)) return RectangleF.Empty;
            using (Graphics graphics = CreateGraphics()) {
                string label;
                return LabelBounds(graphics, ClientRectangle, MotorHost.DisplayLayout.DpiFor(this) / 96f, annotations[index], out label);
            }
        }
        ScopeAnnotation AnnotationAt(Point point)
        {
            if (annotations.Count == 0) return null;
            float scale = MotorHost.DisplayLayout.DpiFor(this) / 96f;
            foreach (var item in annotations) {
                if (!SampleVisible(item.Sample, item.Series)) continue;
                PointF anchor = SampleLocation(item.Sample, item.Series, PlotBounds(item.Series));
                if (Math.Pow(anchor.X - point.X, 2) + Math.Pow(anchor.Y - point.Y, 2) <= 64 * scale * scale) return null;
            }
            using (Graphics graphics = CreateGraphics())
                for (int i = annotations.Count - 1; i >= 0; i--) {
                    var item = annotations[i]; if (!SampleVisible(item.Sample, item.Series)) continue;
                    string label;
                    if (LabelBounds(graphics, ClientRectangle, scale, item, out label).Contains(point)) return item;
                }
            return null;
        }
        public bool BeginAnnotationDrag(Point point)
        {
            var item = AnnotationAt(point); if (item == null) return false;
            EndPan(); draggedAnnotation = item; annotationDragOrigin = point; annotationMoved = false;
            annotations.Remove(item); annotations.Add(item); Capture = true; Cursor = Cursors.SizeAll; return true;
        }
        public bool DragAnnotationTo(Point point)
        {
            if (draggedAnnotation == null) return false;
            if (!annotationMoved && !BeyondDragThreshold(point, annotationDragOrigin)) return true;
            annotationMoved = true;
            var item = draggedAnnotation;
            item.Quadrant = PlotAnnotation.Direction(SampleLocation(item.Sample, item.Series, PlotBounds(item.Series)), point);
            Invalidate(); return true;
        }
        void DrawSelections(Graphics graphics, Rectangle bounds, float scale)
        {
            var saved = graphics.Save(); graphics.SetClip(bounds);
            foreach (var item in annotations) {
                if (!SampleVisible(item.Sample, item.Series)) continue;
                var plot = PlotBounds(bounds, scale, LaneOf(item.Series));
                PointF location = SampleLocation(item.Sample, item.Series, plot);
                Color accent = item.Series.Color;
                using (var guide = new Pen(Color.FromArgb(100, accent)) { DashStyle = DashStyle.Dot })
                using (var edge = new Pen(accent, scale))
                using (var background = new SolidBrush(Color.FromArgb(246, 249, 255)))
                using (var text = new SolidBrush(Color.FromArgb(37, 49, 67))) {
                    if (item == annotations[annotations.Count - 1]) {
                        graphics.DrawLine(guide, plot.Left, location.Y, plot.Right, location.Y);
                        graphics.DrawLine(guide, location.X, plot.Top, location.X, plot.Bottom);
                    }
                    string label; RectangleF box = LabelBounds(graphics, bounds, scale, item, out label);
                    graphics.FillRectangle(background, box); graphics.DrawRectangle(edge, box.X, box.Y, box.Width, box.Height);
                    graphics.DrawString(label, Font, text, new RectangleF(box.X + 7 * scale, box.Y + 3 * scale, box.Width - 10 * scale, box.Height - 4 * scale));
                    DrawMarker(graphics, edge, location, 4 * scale);
                }
            }
            graphics.Restore(saved);
        }
    }
}
