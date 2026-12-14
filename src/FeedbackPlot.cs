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
        { return new PointF((float)(plot.Left + (sample.Seconds - StartSeconds) / View.X.Span * plot.Width),
                (float)(plot.Bottom - (sample.Value(Channel) - View.Y.Minimum) / View.Y.Span * plot.Height)); }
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
            if (plot.Width < 20 || plot.Height < 10 || !ClientRectangle.Contains(point)) return PlotZoomRegion.None;
            if (point.X >= plot.Left && point.X <= plot.Right && point.Y >= plot.Top && point.Y <= plot.Bottom) return PlotZoomRegion.PlotArea;
            if (point.X >= plot.Left && point.X <= plot.Right && point.Y >= plot.Bottom) return PlotZoomRegion.XAxis;
            if (point.Y >= plot.Top && point.Y <= plot.Bottom && point.X < plot.Left) return PlotZoomRegion.YAxis;
            return PlotZoomRegion.None;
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
            if (clickCandidate && BeyondDragThreshold(e.Location, clickOrigin)) clickCandidate = false;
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
            if (!panMoved && !BeyondDragThreshold(point, panOrigin)) return true;
            panMoved = true; clickCandidate = false;
            RectangleF plot = PlotBounds(ClientRectangle, MotorHost.DisplayLayout.DpiFor(this) / 96f);
            if (plot.Width <= 0 || plot.Height <= 0) { EndPan(); return false; }
            View.X = panX; View.Y = panY;
            View.Pan(panRegion, (point.X - panOrigin.X) / plot.Width, (point.Y - panOrigin.Y) / plot.Height);
            if (ViewChanged != null) ViewChanged(this, panRegion);
            Invalidate(); return true;
        }
        public void EndPan() { clickCandidate = false; IsPanning = false; draggedAnnotation = null; if (Capture) Capture = false; Cursor = Cursors.Default; }
        static bool BeyondDragThreshold(Point point, Point origin)
        { return Math.Abs(point.X - origin.X) >= Math.Max(2, SystemInformation.DragSize.Width / 2) ||
                Math.Abs(point.Y - origin.Y) >= Math.Max(2, SystemInformation.DragSize.Height / 2); }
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
            bool select = e.Button == MouseButtons.Left && !IsDraggingAnnotation && clickCandidate && !panMoved && !BeyondDragThreshold(e.Location, clickOrigin);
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
            using (var border = new Pen(Color.FromArgb(223, 230, 239)))
            using (var grid = new Pen(Color.FromArgb(234, 239, 245)))
            using (var text = new SolidBrush(muted))
            using (var color = new SolidBrush(accent))
            using (var pen = new Pen(accent, 1.6f * scale))
            using (var right = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
            using (var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                g.FillRectangle(Brushes.White, bounds);
                g.DrawString(Titles[Channel], Font, color, bounds.X + 12 * scale, bounds.Y + 4 * scale);
                double low = View.Y.Minimum, high = View.Y.Maximum;
                FeedbackSample? latest = null;
                foreach (FeedbackSample s in Samples)
                    if (s.Mode == FirmwareMode && s.Seconds >= StartSeconds && s.Seconds <= EndSeconds)
                    { latest = s; }
                if (latest.HasValue)
                    g.DrawString(latest.Value.Value(Channel).ToString("G6", CultureInfo.InvariantCulture), Font, color,
                        new RectangleF(bounds.X, bounds.Y, bounds.Width - 18 * scale, 24 * scale), right);
                var yTicks = new PlotTicks(View.Y, Math.Max(2, Math.Min(8, (int)(plot.Height / (38 * scale)))));
                foreach (double value in yTicks.Values)
                {
                    float y = (float)(plot.Bottom - (value - low) / (high - low) * plot.Height);
                    g.DrawLine(grid, plot.Left, y, plot.Right, y);
                    g.DrawString(yTicks.Label(value), Font, text,
                        new RectangleF(bounds.X, y - 10 * scale, 70 * scale, 20 * scale), right);
                }
                double window = Math.Max(.001, EndSeconds - StartSeconds);
                var xTicks = new PlotTicks(View.X, Math.Max(2, Math.Min(10, (int)(plot.Width / (90 * scale)))));
                foreach (double value in xTicks.Values)
                {
                    float x = (float)(plot.Left + (value - StartSeconds) / window * plot.Width);
                    g.DrawLine(grid, x, plot.Top, x, plot.Bottom);
                    string label = xTicks.Label(value);
                    float labelWidth = g.MeasureString(label, Font).Width;
                    float labelLeft = Math.Max(bounds.Left, Math.Min(bounds.Right - labelWidth, x - labelWidth / 2));
                    g.DrawString(label, Font, text,
                        new RectangleF(labelLeft, plot.Bottom + 2 * scale, labelWidth, 20 * scale), center);
                }
                g.DrawRectangle(border, plot.X, plot.Y, plot.Width, plot.Height);
                if (!latest.HasValue)
                { g.DrawString("等待有效反馈…", Font, text, plot, center); return; }

                var saved = g.Save(); g.SetClip(plot); g.SmoothingMode = SmoothingMode.AntiAlias;
                var line = new List<PlotPoint>(); double previous = double.NegativeInfinity;
                foreach (FeedbackSample s in Samples)
                {
                    if (s.Mode != FirmwareMode || s.Seconds < StartSeconds || s.Seconds > EndSeconds) continue;
                    // Missing data stays a gap instead of implying a measured transition.
                    if (s.Seconds - previous > .25) { DrawSegment(g, pen, color, line, plot); line.Clear(); }
                    line.Add(new PlotPoint(plot.Left + (s.Seconds - StartSeconds) / window * plot.Width,
                        plot.Bottom - ((double)s.Value(Channel) - low) / (high - low) * plot.Height));
                    previous = s.Seconds;
                }
                DrawSegment(g, pen, color, line, plot);
                using (var markerPen = new Pen(accent, 1.1f * scale))
                    foreach (PointF point in MarkerLocations(plot, scale))
                    {
                        float radius = 2.6f * scale;
                        DrawMarker(g, markerPen, point, radius);
                    }
                g.Restore(saved);
                DrawSelections(g, bounds, plot, scale, accent);
            }
        }
        static void DrawMarker(Graphics graphics, Pen pen, PointF point, float radius)
        {
            graphics.FillEllipse(Brushes.White, point.X - radius, point.Y - radius, radius * 2, radius * 2);
            graphics.DrawEllipse(pen, point.X - radius, point.Y - radius, radius * 2, radius * 2);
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
        struct PlotPoint
        {
            public readonly double X, Y;
            public PlotPoint(double x, double y) { X = x; Y = y; }
        }
        static void DrawSegment(Graphics graphics, Pen pen, Brush color, List<PlotPoint> line, RectangleF plot)
        {
            if (line.Count == 1)
            {
                PlotPoint point = line[0];
                if (point.Y >= plot.Top && point.Y <= plot.Bottom)
                    graphics.FillEllipse(color, (float)point.X - 2, (float)point.Y - 2, 4, 4);
                return;
            }
            // Clip in double precision before passing coordinates to GDI+. Deep manual
            // zoom can put off-screen values far beyond its safe drawing range.
            var visible = new List<PointF>();
            for (int i = 1; i < line.Count; i++)
            {
                PlotPoint first = line[i - 1], last = line[i];
                double start = 0, end = 1, dy = last.Y - first.Y;
                bool intersects = true;
                if (dy == 0) intersects = first.Y >= plot.Top && first.Y <= plot.Bottom;
                else
                {
                    double top = (plot.Top - first.Y) / dy, bottom = (plot.Bottom - first.Y) / dy;
                    start = Math.Max(0, Math.Min(top, bottom)); end = Math.Min(1, Math.Max(top, bottom));
                    intersects = start <= end;
                }
                if (intersects)
                {
                    var a = new PointF((float)(first.X + (last.X - first.X) * start),
                        (float)Math.Max(plot.Top, Math.Min(plot.Bottom, first.Y + dy * start)));
                    var b = new PointF((float)(first.X + (last.X - first.X) * end),
                        (float)Math.Max(plot.Top, Math.Min(plot.Bottom, first.Y + dy * end)));
                    if (visible.Count > 0 && visible[visible.Count - 1] != a)
                    { if (visible.Count > 1) graphics.DrawLines(pen, visible.ToArray()); visible.Clear(); }
                    if (visible.Count == 0) visible.Add(a);
                    visible.Add(b);
                }
                else if (visible.Count > 0)
                { if (visible.Count > 1) graphics.DrawLines(pen, visible.ToArray()); visible.Clear(); }
            }
            if (visible.Count > 1) graphics.DrawLines(pen, visible.ToArray());
        }
    }
}
