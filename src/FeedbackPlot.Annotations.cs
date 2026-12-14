using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace MotorHost
{
    public sealed partial class FeedbackPlot
    {
        readonly List<PlotAnnotation> annotations = new List<PlotAnnotation>();
        List<PlotAnnotation> selectionBeforeClick;
        PlotAnnotation draggedAnnotation;
        bool annotationMoved;
        Point annotationDragOrigin;
        public PlotAnnotation[] Annotations { get { return annotations.ToArray(); } }
        public bool IsDraggingAnnotation { get { return draggedAnnotation != null; } }
        public FeedbackSample? SelectedSample { get { return annotations.Count == 0 ? (FeedbackSample?)null : annotations[annotations.Count - 1].Sample; } }
        public string SelectedPointText { get { return SelectedSample.HasValue ? PointText(SelectedSample.Value) : ""; } }
        string PointText(FeedbackSample sample)
        { return "时间：" + sample.Seconds.ToString("0.######", CultureInfo.InvariantCulture) + " s\n" +
                new string[] { "角度：", "速度：", "Iq：" }[Channel] + sample.Value(Channel).ToString("G7", CultureInfo.InvariantCulture) + " " +
                new string[] { "°", "rpm", "A" }[Channel]; }
        void PruneAnnotations()
        {
            if (annotations.Count == 0) return;
            var retained = new HashSet<FeedbackSample>(samples);
            annotations.RemoveAll(delegate(PlotAnnotation item) { return !retained.Contains(item.Sample); });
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
            if (HitTest(point) != PlotZoomRegion.PlotArea) return false;
            RectangleF plot = PlotBounds(ClientRectangle, MotorHost.DisplayLayout.DpiFor(this) / 96f);
            double bestDistance = Math.Pow(8 * MotorHost.DisplayLayout.DpiFor(this) / 96.0, 2); FeedbackSample? best = null;
            foreach (FeedbackSample sample in Samples)
            {
                if (!SampleVisible(sample)) continue;
                PointF location = SampleLocation(sample, plot);
                double distance = Math.Pow(location.X - point.X, 2) + Math.Pow(location.Y - point.Y, 2);
                if (distance > bestDistance) continue;
                bestDistance = distance; best = sample;
            }
            if (!best.HasValue) { annotations.Clear(); Invalidate(); return false; }
            int index = annotations.FindIndex(delegate(PlotAnnotation item) { return item.Sample.Equals(best.Value); });
            if (index >= 0) annotations.RemoveAt(index);
            else annotations.Add(new PlotAnnotation(best.Value));
            Invalidate(); return true;
        }
        RectangleF LabelBounds(Graphics graphics, Rectangle bounds, RectangleF plot, float scale, PlotAnnotation item, out string label)
        {
            PointF anchor = SampleLocation(item.Sample, plot); label = PointText(item.Sample);
            SizeF size = graphics.MeasureString(label, Font); size = new SizeF((float)Math.Ceiling(size.Width) + 14 * scale, (float)Math.Ceiling(size.Height) + 8 * scale);
            if (size.Height > Math.Max(anchor.Y - bounds.Top, bounds.Bottom - anchor.Y) - 2 * scale)
            { label = label.Replace("\n", "  "); size = graphics.MeasureString(label, Font); size = new SizeF((float)Math.Ceiling(size.Width) + 14 * scale, (float)Math.Ceiling(size.Height) + 8 * scale); }
            RectangleF wanted = PlotAnnotation.Bounds(anchor, size, item.Quadrant);
            RectangleF available = bounds; available.Inflate(-1 * scale, -1 * scale);
            if (available.Contains(wanted)) return wanted;
            foreach (PlotLabelQuadrant quadrant in Enum.GetValues(typeof(PlotLabelQuadrant)))
            { RectangleF alternate = PlotAnnotation.Bounds(anchor, size, quadrant); if (available.Contains(alternate)) return alternate; }
            return wanted; // Never detach the corner to clamp a label at an edge.
        }
        public RectangleF AnnotationBounds(int index)
        {
            if (index < 0 || index >= annotations.Count || !SampleVisible(annotations[index].Sample)) return RectangleF.Empty;
            using (Graphics graphics = CreateGraphics())
            { string label; float scale = MotorHost.DisplayLayout.DpiFor(this) / 96f; return LabelBounds(graphics, ClientRectangle, PlotBounds(ClientRectangle, scale), scale, annotations[index], out label); }
        }
        PlotAnnotation AnnotationAt(Point point)
        {
            if (annotations.Count == 0) return null;
            float scale = MotorHost.DisplayLayout.DpiFor(this) / 96f; RectangleF plot = PlotBounds(ClientRectangle, scale);
            foreach (PlotAnnotation item in annotations)
            {
                if (!SampleVisible(item.Sample)) continue;
                PointF anchor = SampleLocation(item.Sample, plot);
                if (Math.Pow(anchor.X - point.X, 2) + Math.Pow(anchor.Y - point.Y, 2) <= 64 * scale * scale) return null;
            }
            using (Graphics graphics = CreateGraphics())
                for (int i = annotations.Count - 1; i >= 0; i--)
                {
                    if (!SampleVisible(annotations[i].Sample)) continue;
                    string label; if (LabelBounds(graphics, ClientRectangle, plot, scale, annotations[i], out label).Contains(point)) return annotations[i];
                }
            return null;
        }
        public bool BeginAnnotationDrag(Point point)
        {
            PlotAnnotation item = AnnotationAt(point); if (item == null) return false;
            EndPan(); draggedAnnotation = item; annotationDragOrigin = point; annotationMoved = false;
            annotations.Remove(item); annotations.Add(item); Capture = true; Cursor = Cursors.SizeAll; return true;
        }
        public bool DragAnnotationTo(Point point)
        {
            if (draggedAnnotation == null) return false;
            if (!annotationMoved && !BeyondDragThreshold(point, annotationDragOrigin)) return true;
            annotationMoved = true;
            draggedAnnotation.Quadrant = PlotAnnotation.Direction(SampleLocation(draggedAnnotation.Sample, PlotBounds(ClientRectangle, MotorHost.DisplayLayout.DpiFor(this) / 96f)), point);
            Invalidate(); return true;
        }
        void DrawSelections(Graphics graphics, Rectangle bounds, RectangleF plot, float scale, Color accent)
        {
            using (var guide = new Pen(Color.FromArgb(100, accent)) { DashStyle = DashStyle.Dot })
            using (var edge = new Pen(accent, scale))
            using (var background = new SolidBrush(Color.FromArgb(246, 249, 255)))
            using (var text = new SolidBrush(Color.FromArgb(37, 49, 67)))
            {
                var saved = graphics.Save(); graphics.SetClip(bounds);
                foreach (PlotAnnotation item in annotations)
                {
                    if (!SampleVisible(item.Sample)) continue;
                    PointF location = SampleLocation(item.Sample, plot);
                    if (item == annotations[annotations.Count - 1])
                    { graphics.DrawLine(guide, plot.Left, location.Y, plot.Right, location.Y); graphics.DrawLine(guide, location.X, plot.Top, location.X, plot.Bottom); }
                    string label; RectangleF box = LabelBounds(graphics, bounds, plot, scale, item, out label);
                    graphics.FillRectangle(background, box); graphics.DrawRectangle(edge, box.X, box.Y, box.Width, box.Height);
                    graphics.DrawString(label, Font, text, new RectangleF(box.X + 7 * scale, box.Y + 3 * scale, box.Width - 10 * scale, box.Height - 4 * scale));
                    DrawMarker(graphics, edge, location, 4 * scale);
                }
                graphics.Restore(saved);
            }
        }
    }
}
