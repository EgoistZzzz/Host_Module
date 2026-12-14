using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace MotorHost
{
    public sealed partial class FeedbackPlot : Control
    {
        public int Channel;
        public int FirmwareMode;
        FeedbackSample[] samples = new FeedbackSample[0];
        public FeedbackSample[] Samples
        {
            get { return samples; }
            set
            {
                samples = value ?? new FeedbackSample[0];
                PruneAnnotations();
            }
        }
        public readonly PlotViewport View = new PlotViewport();
        public bool ManualZoom { get { return !View.AutoX || !View.AutoY; } set { View.AutoX = View.AutoY = !value; } }
        public bool IsPanning { get; private set; }
        PlotZoomRegion panRegion;
        Point panOrigin;
        PlotAxisRange panX, panY;
        bool panMoved, clickCandidate;
        Point clickOrigin;
        public event Action<FeedbackPlot, PlotZoomRegion> ViewChanged;
        public event Action<FeedbackPlot, PlotZoomRegion> AutoScaleRequested;
        public int VisibleMarkerCount { get { return MarkerLocations(PlotBounds(ClientRectangle, MotorHost.DisplayLayout.DpiFor(this) / 96f), MotorHost.DisplayLayout.DpiFor(this) / 96f).Length; } }
        public double StartSeconds { get { return View.X.Minimum; } }
        public double EndSeconds { get { return View.X.Maximum; } }
        static readonly string[] Titles = { "输出轴角度反馈  (°)", "输出轴速度反馈  (rpm)", "Iq 电流反馈  (A)" };
        static readonly Color[] Colors = { Color.FromArgb(37, 99, 216), Color.FromArgb(0, 139, 130), Color.FromArgb(150, 82, 190) };
        public FeedbackPlot()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.StandardDoubleClick, true);
            SetStyle(ControlStyles.Selectable, false); TabStop = false;
            BackColor = Color.White; Margin = new Padding(0, 0, 0, 2);
        }
        protected override void OnPaint(PaintEventArgs e) { base.OnPaint(e); Render(e.Graphics, ClientRectangle); }
        static RectangleF PlotBounds(Rectangle bounds, float scale)
        { return new RectangleF(bounds.X + 76 * scale, bounds.Y + 24 * scale, bounds.Width - 92 * scale, bounds.Height - 48 * scale); }
        PointF SampleLocation(FeedbackSample sample, RectangleF plot)
        {
            PlotPoint pixel = PlotDrawing.ToPixel(plot, View.X, View.Y, sample.Seconds, sample.Value(Channel));
            return new PointF((float)pixel.X, (float)pixel.Y);
        }
        bool SampleVisible(FeedbackSample sample)
        { return sample.Mode == FirmwareMode && sample.Seconds >= StartSeconds && sample.Seconds <= EndSeconds &&
                sample.Value(Channel) >= View.Y.Minimum && sample.Value(Channel) <= View.Y.Maximum; }
        public bool TryGetSampleLocation(FeedbackSample sample, out Point point)
        {
            RectangleF plot = PlotBounds(ClientRectangle, MotorHost.DisplayLayout.DpiFor(this) / 96f);
            point = Point.Empty;
            if (plot.Width <= 0 || plot.Height <= 0 || !SampleVisible(sample)) return false;
            point = Point.Round(SampleLocation(sample, plot)); return true;
        }
        public PlotZoomRegion HitTest(Point point)
        {
            RectangleF plot = PlotBounds(ClientRectangle, MotorHost.DisplayLayout.DpiFor(this) / 96f);
            return ClientRectangle.Contains(point) ? PlotDrawing.HitTest(plot, point, true) : PlotZoomRegion.None;
        }
        public bool ZoomAt(Point point, int wheelDelta)
        {
            EndPan();
            PlotZoomRegion region = HitTest(point);
            RectangleF plot = PlotBounds(ClientRectangle, MotorHost.DisplayLayout.DpiFor(this) / 96f);
            if (!View.Zoom(region, wheelDelta, (point.X - plot.Left) / plot.Width, (plot.Bottom - point.Y) / plot.Height)) return false;
            if (ViewChanged != null) ViewChanged(this, region);
            Invalidate(); return true;
        }
        public bool AutoScaleAt(Point point)
        {
            PlotZoomRegion region = HitTest(point);
            if (region == PlotZoomRegion.None || AutoScaleRequested == null) return false;
            EndPan(); AutoScaleRequested(this, region); Invalidate(); return true;
        }
        protected override void OnMouseDoubleClick(MouseEventArgs e)
        { if (e.Button == MouseButtons.Left) AutoScaleAt(e.Location); base.OnMouseDoubleClick(e); }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (ZoomAt(e.Location, e.Delta))
            { var handled = e as HandledMouseEventArgs; if (handled != null) handled.Handled = true; }
            else base.OnMouseWheel(e);
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (IsDraggingAnnotation) { DragAnnotationTo(e.Location); return; }
            if (clickCandidate && PlotDrawing.BeyondDragThreshold(e.Location, clickOrigin)) clickCandidate = false;
            if (IsPanning) { PanTo(e.Location); return; }
            PlotZoomRegion region = HitTest(e.Location);
            Cursor = AnnotationAt(e.Location) != null ? Cursors.Hand : region == PlotZoomRegion.XAxis ? Cursors.SizeWE : region == PlotZoomRegion.YAxis ? Cursors.SizeNS :
                region == PlotZoomRegion.PlotArea ? Cursors.Cross : Cursors.Default;
        }
        public bool BeginPan(Point point)
        {
            PlotZoomRegion region = HitTest(point);
            if (region == PlotZoomRegion.None) return false;
            panRegion = region; panOrigin = point; panX = View.X; panY = View.Y;
            panMoved = false; IsPanning = true; Capture = true;
            Cursor = region == PlotZoomRegion.XAxis ? Cursors.SizeWE : region == PlotZoomRegion.YAxis ? Cursors.SizeNS : Cursors.SizeAll;
            return true;
        }
        public bool PanTo(Point point)
        {
            if (!IsPanning) { EndPan(); return false; }
            if (!panMoved && !PlotDrawing.BeyondDragThreshold(point, panOrigin)) return true;
            panMoved = true; clickCandidate = false;
            RectangleF plot = PlotBounds(ClientRectangle, MotorHost.DisplayLayout.DpiFor(this) / 96f);
            if (plot.Width <= 0 || plot.Height <= 0) { EndPan(); return false; }
            View.X = panX; View.Y = panY;
            View.Pan(panRegion, (point.X - panOrigin.X) / plot.Width, (point.Y - panOrigin.Y) / plot.Height);
            if (ViewChanged != null) ViewChanged(this, panRegion);
            Invalidate(); return true;
        }
        public void EndPan() { clickCandidate = false; IsPanning = false; draggedAnnotation = null; if (Capture) Capture = false; Cursor = Cursors.Default; }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (e.Clicks > 1) { RestoreBeforeDoubleClick(); EndPan(); return; }
            selectionBeforeClick = new List<PlotAnnotation>(annotations);
            if (BeginAnnotationDrag(e.Location)) return;
            clickOrigin = e.Location; clickCandidate = HitTest(e.Location) == PlotZoomRegion.PlotArea;
            panMoved = false; BeginPan(e.Location);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            bool select = e.Button == MouseButtons.Left && !IsDraggingAnnotation && clickCandidate && !panMoved && !PlotDrawing.BeyondDragThreshold(e.Location, clickOrigin);
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            EndPan(); if (select) SelectPointAt(e.Location);
        }
        protected override void OnMouseCaptureChanged(EventArgs e)
        { base.OnMouseCaptureChanged(e); if (!Capture) { IsPanning = false; draggedAnnotation = null; clickCandidate = false; Cursor = Cursors.Default; } }
        protected override void OnResize(EventArgs e) { EndPan(); base.OnResize(e); }
        public PlotAxisRange AutomaticYRange()
        {
            double low = double.PositiveInfinity, high = double.NegativeInfinity;
            foreach (FeedbackSample s in Samples)
                if (s.Mode == FirmwareMode && s.Seconds >= StartSeconds && s.Seconds <= EndSeconds)
                { double value = s.Value(Channel); low = Math.Min(low, value); high = Math.Max(high, value); }
            if (double.IsInfinity(low)) { low = -1; high = 1; }
            double padding = Math.Max(Channel == 2 ? .02 : .1,
                Math.Max((high - low) * .12, Math.Max(Math.Abs(low), Math.Abs(high)) * 1e-6));
            return new PlotAxisRange(low - padding, high + padding);
        }
        public void Render(Graphics g, Rectangle bounds)
        {
            if (bounds.Width < 140 || bounds.Height < 70) return;
            float scale = MotorHost.DisplayLayout.DpiFor(this) / 96f;
            var plot = PlotBounds(bounds, scale);
            if (plot.Height < 10 || plot.Width < 20) return;
            Color muted = Color.FromArgb(105, 119, 138), accent = Colors[Channel];
            using (var text = new SolidBrush(muted))
            using (var color = new SolidBrush(accent))
            using (var pen = new Pen(accent, 1.6f * scale))
            using (var right = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
            using (var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                g.FillRectangle(Brushes.White, bounds);
                g.DrawString(Titles[Channel], Font, color, bounds.X + 12 * scale, bounds.Y + 4 * scale);
                FeedbackSample? latest = null;
                foreach (FeedbackSample s in Samples)
                    if (s.Mode == FirmwareMode && s.Seconds >= StartSeconds && s.Seconds <= EndSeconds)
                    { latest = s; }
                if (latest.HasValue)
                    g.DrawString(latest.Value.Value(Channel).ToString("G6", CultureInfo.InvariantCulture), Font, color,
                        new RectangleF(bounds.X, bounds.Y, bounds.Width - 18 * scale, 24 * scale), right);
                PlotDrawing.DrawAxes(g, Font, View.X, bounds, plot, View.Y, scale, true);
                if (!latest.HasValue)
                { g.DrawString("等待有效反馈…", Font, text, plot, center); return; }

                var saved = g.Save(); g.SetClip(plot); g.SmoothingMode = SmoothingMode.AntiAlias;
                var line = new List<PlotPoint>(); double previous = double.NegativeInfinity;
                foreach (FeedbackSample s in Samples)
                {
                    if (s.Mode != FirmwareMode || s.Seconds < StartSeconds || s.Seconds > EndSeconds) continue;
                    // Missing data stays a gap instead of implying a measured transition.
                    if (s.Seconds - previous > .25) { PlotDrawing.DrawSegment(g, pen, color, line, plot); line.Clear(); }
                    line.Add(PlotDrawing.ToPixel(plot, View.X, View.Y, s.Seconds, s.Value(Channel)));
                    previous = s.Seconds;
                }
                PlotDrawing.DrawSegment(g, pen, color, line, plot);
                using (var markerPen = new Pen(accent, 1.1f * scale))
                    foreach (PointF point in MarkerLocations(plot, scale))
                    {
                        float radius = 2.6f * scale;
                        PlotDrawing.DrawMarker(g, markerPen, point, radius);
                    }
                g.Restore(saved);
                DrawSelections(g, bounds, plot, scale, accent);
            }
        }
        PointF[] MarkerLocations(RectangleF plot, float scale)
        {
            if (plot.Width <= 0 || plot.Height <= 0) return new PointF[0];
            var points = new List<PointF>();
            foreach (FeedbackSample sample in Samples)
            {
                if (!SampleVisible(sample)) continue;
                PointF point = SampleLocation(sample, plot);
                if (points.Count > 0)
                {
                    PointF previous = points[points.Count - 1];
                    double dx = point.X - previous.X, dy = point.Y - previous.Y;
                    double distance = dx * dx + dy * dy;
                    // Coincident samples share a marker; densely packed samples stay a line.
                    if (distance < 1e-6) continue;
                    if (distance < 64 * scale * scale) return new PointF[0];
                }
                points.Add(point);
            }
            return points.ToArray();
        }
    }
}
