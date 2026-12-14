using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace MotorHost.Usart
{
    internal enum ScopeSource { Usart, CanReference, CanFeedback, Meter }

    internal struct ScopeChannel : IEquatable<ScopeChannel>
    {
        public readonly int Index;
        internal readonly ScopeSource Source;
        internal bool IsReference { get { return Source == ScopeSource.CanReference; } }
        internal bool IsHostSignal { get { return Source != ScopeSource.Usart; } }
        public ScopeChannel(int index) : this(ScopeSource.Usart, index) { }
        internal ScopeChannel(ScopeSource source, int index) { Index = index; Source = source; }
        internal static ScopeChannel Reference(int index) { return new ScopeChannel(ScopeSource.CanReference, index); }
        internal static ScopeChannel Feedback(int index) { return new ScopeChannel(ScopeSource.CanFeedback, index); }
        internal static ScopeChannel Meter(int index) { return new ScopeChannel(ScopeSource.Meter, index); }
        internal static string[] HostNames(ScopeSource source)
        {
            switch (source)
            {
                case ScopeSource.CanReference: return MotorHost.ReferenceHistory.Names;
                case ScopeSource.CanFeedback: return MotorHost.CanFeedbackHistory.Names;
                case ScopeSource.Meter: return MotorHost.TorqueMeterHistory.Names;
                default: throw new ArgumentException("无效的主机信号来源");
            }
        }
        public bool Equals(ScopeChannel other) { return Index == other.Index && Source == other.Source; }
        public override bool Equals(object value) { return value is ScopeChannel && Equals((ScopeChannel)value); }
        public override int GetHashCode() { return ((int)Source << 10) + Index; }
        public override string ToString() { return IsHostSignal ? HostNames(Source)[Index] : "CH" + Index; }
    }

    internal sealed class ScopeSeries
    {
        public readonly ScopeChannel Signal;
        public Color Color;
        public SignalSample[] Samples = new SignalSample[0];
        public bool Available = true, AutoY = true;
        public int Lane;
        public PlotAxisRange Y = new PlotAxisRange(-1, 1);
        public ScopeSeries(ScopeChannel signal, Color color) { Signal = signal; Color = color; }
    }

    public sealed partial class SignalPlot : Control
    {
        internal readonly List<ScopeSeries> Series = new List<ScopeSeries>();
        internal Func<ScopeSeries, SignalSample, bool> IsSampleRetained;
        internal bool FollowTime = true;
        bool stacked, fitValues = true;
        internal bool Stacked
        {
            get { return stacked; }
            set { if (stacked != value) { EndPan(); stacked = value; UpdateYRanges(); Invalidate(); } }
        }
        internal bool FitValues
        {
            get { return Stacked ? Series.TrueForAll(delegate(ScopeSeries s) { return s.AutoY; }) : fitValues; }
            set { fitValues = value; foreach (var s in Series) s.AutoY = value; }
        }
        internal void SetSamples(ScopeSeries series, SignalSample[] values)
        { series.Samples = values; PruneAnnotations(); }
        internal void RemoveSeries(ScopeSeries series)
        {
            EndPan();
            int lane = series.Lane;
            if (!Series.Remove(series)) return;
            if (LaneSeries(lane) == null) foreach (var remaining in Series) if (remaining.Lane > lane) remaining.Lane--;
            PruneAnnotations(); UpdateYRanges(); Invalidate();
        }

        const double MinTimeSpan = .0002;
        public readonly PlotViewport View = new PlotViewport(MinTimeSpan, SignalHistory.MaximumRetentionSeconds);
        public bool IsPanning { get; private set; }
        PlotZoomRegion panRegion;
        ScopeSeries panSeries;
        Point panOrigin;
        PlotAxisRange panX, panY;
        bool panMoved, clickCandidate;
        Point clickOrigin;
        public event Action<SignalPlot, PlotZoomRegion> ViewChanged;
        public event Action<SignalPlot, PlotZoomRegion> AutoScaleRequested;
        public double StartSeconds { get { return View.X.Minimum; } }
        public double EndSeconds { get { return View.X.Maximum; } }
        internal int GroupCount
        {
            get { int count = 0; foreach (var series in Series) count = Math.Max(count, series.Lane + 1); return count; }
        }
        internal int LaneCount { get { return Stacked ? Math.Max(1, GroupCount) : 1; } }
        internal ScopeSeries LaneSeries(int lane) { return Series.Find(delegate(ScopeSeries s) { return s.Lane == lane; }); }
        internal string LaneTitle(int lane)
        {
            var names = new List<string>();
            foreach (var series in Series) if (series.Lane == lane) names.Add(series.Signal.ToString());
            return string.Join(" / ", names.ToArray());
        }

        public SignalPlot()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.StandardDoubleClick, true);
            SetStyle(ControlStyles.Selectable, false); TabStop = false;
            BackColor = Color.White; Margin = Padding.Empty;
        }
        protected override void OnPaint(PaintEventArgs e) { base.OnPaint(e); Render(e.Graphics, ClientRectangle); }

        int gutterKey;
        float cachedGutter;
        float AxisGutter(float scale)
        {
            int key = Font.GetHashCode() ^ MotorHost.DisplayLayout.DpiFor(this) ^ LaneCount;
            unchecked {
                for (int lane = 0; lane < LaneCount; lane++) {
                    var range = RangeFor(Stacked ? LaneSeries(lane) : null);
                    key = key * 31 + range.Minimum.GetHashCode();
                    key = key * 31 + range.Maximum.GetHashCode();
                }
            }
            if (cachedGutter > 0 && gutterKey == key) return cachedGutter;
            float gutter = 62 * scale;
            for (int lane = 0; lane < LaneCount; lane++) {
                var ticks = new PlotTicks(RangeFor(Stacked ? LaneSeries(lane) : null), 8);
                foreach (double tick in ticks.Values) {
                    float width = TextRenderer.MeasureText(ticks.Label(tick), Font, Size.Empty, TextFormatFlags.NoPadding).Width + 12 * scale;
                    gutter = Math.Max(gutter, Math.Min(160 * scale, width));
                }
            }
            gutterKey = key; return cachedGutter = gutter;
        }

        RectangleF PlotBounds(Rectangle bounds, float scale, int lane)
        {
            float gutter = AxisGutter(scale);
            float left = bounds.X + gutter, available = bounds.Width - gutter - 16 * scale;
            if (!Stacked) return new RectangleF(left, bounds.Y + 11 * scale, available, bounds.Height - 38 * scale);
            float row = (bounds.Height - 27 * scale) / LaneCount;
            return new RectangleF(left, bounds.Y + lane * row + 19 * scale, available, row - 26 * scale);
        }
        int LaneOf(ScopeSeries series) { return Stacked && series != null ? series.Lane : 0; }
        RectangleF PlotBounds(ScopeSeries series)
        { return PlotBounds(ClientRectangle, MotorHost.DisplayLayout.DpiFor(this) / 96f, LaneOf(series)); }
        internal RectangleF LaneBounds(int lane)
        { return PlotBounds(ClientRectangle, MotorHost.DisplayLayout.DpiFor(this) / 96f, lane); }

        ScopeSeries SeriesAt(Point point)
        {
            if (Series.Count == 0) return null;
            if (!Stacked) return Series[0];
            for (int i = 0; i < GroupCount; i++) {
                RectangleF plot = PlotBounds(ClientRectangle, MotorHost.DisplayLayout.DpiFor(this) / 96f, i);
                if (point.Y <= plot.Bottom + 7 * MotorHost.DisplayLayout.DpiFor(this) / 96f) return LaneSeries(i);
            }
            return LaneSeries(GroupCount - 1);
        }
        internal PlotAxisRange RangeFor(ScopeSeries series)
        { return Stacked && series != null ? series.Y : View.Y; }
        internal void SetYRange(ScopeSeries series, PlotAxisRange range, bool automatic)
        {
            if (Stacked && series != null) {
                foreach (var member in Series) if (member.Lane == series.Lane) { member.Y = range; member.AutoY = automatic; }
            }
            else { View.Y = range; fitValues = automatic; }
        }

        PlotPoint DataPoint(SignalSample sample, ScopeSeries series, RectangleF plot)
        {
            return PlotDrawing.ToPixel(plot, View.X, RangeFor(series), sample.Seconds, sample.Value(series.Signal.Index));
        }
        PointF SampleLocation(SignalSample sample, ScopeSeries series, RectangleF plot)
        {
            PlotPoint position = DataPoint(sample, series, plot);
            return new PointF((float)position.X, (float)position.Y);
        }
        bool SampleVisible(SignalSample sample, ScopeSeries series)
        {
            double value = sample.Value(series.Signal.Index);
            PlotAxisRange range = RangeFor(series);
            return sample.Seconds >= StartSeconds && sample.Seconds <= EndSeconds &&
                value >= range.Minimum && value <= range.Maximum;
        }
        internal bool TryGetSampleLocation(ScopeSeries series, SignalSample sample, out Point point)
        {
            RectangleF plot = PlotBounds(series); point = Point.Empty;
            if (plot.Width <= 0 || plot.Height <= 0 || !SampleVisible(sample, series)) return false;
            point = Point.Round(SampleLocation(sample, series, plot)); return true;
        }

        public PlotZoomRegion HitTest(Point point)
        {
            if (!ClientRectangle.Contains(point)) return PlotZoomRegion.None;
            float scale = MotorHost.DisplayLayout.DpiFor(this) / 96f;
            for (int i = 0; i < LaneCount; i++) {
                RectangleF plot = PlotBounds(ClientRectangle, scale, i);
                var region = PlotDrawing.HitTest(plot, point, i == LaneCount - 1);
                if (region != PlotZoomRegion.None) return region;
            }
            return PlotZoomRegion.None;
        }
        public bool ZoomAt(Point point, int wheelDelta)
        {
            EndPan();
            PlotZoomRegion region = HitTest(point);
            ScopeSeries series = SeriesAt(point);
            RectangleF plot = PlotBounds(series);
            if (region == PlotZoomRegion.None || plot.Width <= 0 || plot.Height <= 0) return false;
            var ranges = new PlotViewport(MinTimeSpan, SignalHistory.MaximumRetentionSeconds) { X = View.X, Y = RangeFor(series) };
            if (!ranges.Zoom(region, wheelDelta, (point.X - plot.Left) / plot.Width, (plot.Bottom - point.Y) / plot.Height)) return false;
            View.X = ranges.X;
            if (region != PlotZoomRegion.XAxis) SetYRange(series, ranges.Y, false);
            if (ViewChanged != null) ViewChanged(this, region);
            Invalidate(); return true;
        }
        public bool AutoScaleAt(Point point)
        {
            PlotZoomRegion region = HitTest(point);
            if (region == PlotZoomRegion.None || AutoScaleRequested == null) return false;
            EndPan();
            if (region == PlotZoomRegion.PlotArea) FitValues = true;
            else if (region == PlotZoomRegion.YAxis) {
                var series = SeriesAt(point);
                SetYRange(series, RangeFor(series), true);
            }
            UpdateYRanges();
            AutoScaleRequested(this, region); Invalidate(); return true;
        }
        protected override void OnMouseDoubleClick(MouseEventArgs e)
        { if (e.Button == MouseButtons.Left) AutoScaleAt(e.Location); base.OnMouseDoubleClick(e); }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (ZoomAt(e.Location, e.Delta)) {
                var handled = e as HandledMouseEventArgs; if (handled != null) handled.Handled = true;
            } else base.OnMouseWheel(e);
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (IsDraggingAnnotation) { DragAnnotationTo(e.Location); return; }
            if (clickCandidate && PlotDrawing.BeyondDragThreshold(e.Location, clickOrigin)) clickCandidate = false;
            if (IsPanning) { PanTo(e.Location); return; }
            PlotZoomRegion region = HitTest(e.Location);
            Cursor = AnnotationAt(e.Location) != null ? Cursors.Hand : region == PlotZoomRegion.XAxis ? Cursors.SizeWE :
                region == PlotZoomRegion.YAxis ? Cursors.SizeNS : region == PlotZoomRegion.PlotArea ? Cursors.Cross : Cursors.Default;
        }
        public bool BeginPan(Point point)
        {
            PlotZoomRegion region = HitTest(point);
            if (region == PlotZoomRegion.None) return false;
            panSeries = SeriesAt(point); panRegion = region; panOrigin = point; panX = View.X; panY = RangeFor(panSeries);
            panMoved = false; IsPanning = true; Capture = true;
            Cursor = region == PlotZoomRegion.XAxis ? Cursors.SizeWE : region == PlotZoomRegion.YAxis ? Cursors.SizeNS : Cursors.SizeAll;
            return true;
        }
        public bool PanTo(Point point)
        {
            if (!IsPanning) { EndPan(); return false; }
            if (!panMoved && !PlotDrawing.BeyondDragThreshold(point, panOrigin)) return true;
            panMoved = true; clickCandidate = false;
            RectangleF plot = PlotBounds(panSeries);
            if (plot.Width <= 0 || plot.Height <= 0) { EndPan(); return false; }
            var ranges = new PlotViewport(MinTimeSpan, SignalHistory.MaximumRetentionSeconds) { X = panX, Y = panY };
            ranges.Pan(panRegion, (point.X - panOrigin.X) / plot.Width, (point.Y - panOrigin.Y) / plot.Height);
            View.X = ranges.X;
            if (panRegion != PlotZoomRegion.XAxis) SetYRange(panSeries, ranges.Y, false);
            if (ViewChanged != null) ViewChanged(this, panRegion);
            Invalidate(); return true;
        }
        public void EndPan()
        {
            clickCandidate = false; IsPanning = false; draggedAnnotation = null;
            if (Capture) Capture = false; Cursor = Cursors.Default;
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (e.Clicks > 1) { RestoreBeforeDoubleClick(); EndPan(); return; }
            selectionBeforeClick = new List<ScopeAnnotation>(annotations);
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
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture) { IsPanning = false; draggedAnnotation = null; clickCandidate = false; Cursor = Cursors.Default; }
        }
        protected override void OnResize(EventArgs e) { EndPan(); base.OnResize(e); }

        internal PlotAxisRange AutomaticYRange(ScopeSeries only)
        {
            double low = double.PositiveInfinity, high = double.NegativeInfinity;
            foreach (var series in Series) {
                if (only != null && only.Lane != series.Lane) continue;
                foreach (var sample in series.Samples) {
                    if ((!series.Signal.IsReference && sample.Seconds < StartSeconds) || sample.Seconds > EndSeconds) continue;
                    float value = sample.Value(series.Signal.Index);
                    if (!WireProtocol.Finite(value)) continue;
                    low = Math.Min(low, value); high = Math.Max(high, value);
                }
            }
            if (double.IsInfinity(low)) return new PlotAxisRange(-1, 1);
            double padding = Math.Max((high - low) * .12, Math.Max(.001, Math.Max(Math.Abs(low), Math.Abs(high)) * 1e-6));
            return new PlotAxisRange(low - padding, high + padding);
        }
        public PlotAxisRange AutomaticYRange() { return AutomaticYRange(null); }
        internal void UpdateYRanges()
        {
            if (IsPanning) return;
            if (!Stacked) { if (fitValues) View.Y = AutomaticYRange(); }
            else for (int lane = 0; lane < GroupCount; lane++) {
                var series = LaneSeries(lane);
                if (series != null && series.AutoY) SetYRange(series, AutomaticYRange(series), true);
            }
        }

        public void Render(Graphics g, Rectangle bounds)
        {
            if (bounds.Width < 140 || bounds.Height < 70) return;
            float scale = MotorHost.DisplayLayout.DpiFor(this) / 96f;
            g.FillRectangle(Brushes.White, bounds);
            for (int lane = 0; lane < LaneCount; lane++) {
                ScopeSeries only = Stacked ? LaneSeries(lane) : null;
                RectangleF plot = PlotBounds(bounds, scale, lane);
                if (plot.Width < 20 || plot.Height < 10) continue;
                PlotDrawing.DrawAxes(g, Font, View.X, bounds, plot, RangeFor(only), scale, lane == LaneCount - 1);
                if (only != null) {
                    using (var ink = new SolidBrush(only.Color))
                        g.DrawString(LaneTitle(lane), Font, ink, plot.Left, plot.Top - 18 * scale);
                }
                var saved = g.Save(); g.SetClip(plot); g.SmoothingMode = SmoothingMode.AntiAlias;
                bool hasData = false;
                foreach (var series in Series)
                    if (only == null || only.Lane == series.Lane) hasData |= DrawTrace(g, series, plot, scale);
                g.Restore(saved);
                if (!hasData) {
                    using (var ink = new SolidBrush(Color.FromArgb(105, 119, 138)))
                    using (var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        g.DrawString("等待通道数据", Font, ink, plot, center);
                }
            }
            DrawSelections(g, bounds, scale);
        }
        bool DrawTrace(Graphics g, ScopeSeries series, RectangleF plot, float scale)
        {
            if (series.Signal.IsReference) return DrawReferenceTrace(g, series, plot, scale);
            bool hasData = false;
            g.SmoothingMode = series.Samples.Length > plot.Width * 2 ? SmoothingMode.None : SmoothingMode.AntiAlias;
            using (var pen = new Pen(series.Color, 1.6f * scale))
            using (var brush = new SolidBrush(series.Color)) {
                var line = new List<PlotPoint>();
                foreach (var sample in series.Samples) {
                    if (sample.Seconds < StartSeconds || sample.Seconds > EndSeconds) continue;
                    float value = sample.Value(series.Signal.Index);
                    if (sample.BreakBefore || !WireProtocol.Finite(value)) {
                        PlotDrawing.DrawSegment(g, pen, brush, line, plot); line.Clear();
                    }
                    if (!WireProtocol.Finite(value)) continue;
                    hasData = true; line.Add(DataPoint(sample, series, plot));
                }
                PlotDrawing.DrawSegment(g, pen, brush, line, plot);
                foreach (var point in MarkerLocations(series, plot, scale)) PlotDrawing.DrawMarker(g, pen, point, 2.6f * scale);
            }
            return hasData;
        }
        bool DrawReferenceTrace(Graphics g, ScopeSeries series, RectangleF plot, float scale)
        {
            bool hasData = false;
            var line = new List<PlotPoint>();
            SignalSample? previous = null;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(series.Color, 1.6f * scale) { DashStyle = DashStyle.Dash })
            using (var ink = new SolidBrush(series.Color)) {
                foreach (var sample in series.Samples) {
                    if (previous.HasValue && WireProtocol.Finite(previous.Value.Value(series.Signal.Index))) {
                        double start = Math.Max(StartSeconds, previous.Value.Seconds), end = Math.Min(EndSeconds, sample.Seconds);
                        if (start <= end) {
                            double y = DataPoint(previous.Value, series, plot).Y;
                            line.Add(new PlotPoint(plot.Left + (start - StartSeconds) / View.X.Span * plot.Width, y));
                            line.Add(new PlotPoint(plot.Left + (end - StartSeconds) / View.X.Span * plot.Width, y));
                            hasData = true;
                        }
                    }
                    if (sample.BreakBefore || !WireProtocol.Finite(sample.Value(series.Signal.Index))) {
                        PlotDrawing.DrawSegment(g, pen, ink, line, plot); line.Clear();
                    }
                    previous = sample;
                }
                if (previous.HasValue && WireProtocol.Finite(previous.Value.Value(series.Signal.Index)) && previous.Value.Seconds <= EndSeconds) {
                    double start = Math.Max(StartSeconds, previous.Value.Seconds), y = DataPoint(previous.Value, series, plot).Y;
                    line.Add(new PlotPoint(plot.Left + (start - StartSeconds) / View.X.Span * plot.Width, y));
                    line.Add(new PlotPoint(plot.Right, y)); hasData = true;
                }
                PlotDrawing.DrawSegment(g, pen, ink, line, plot);
            }
            using (var pen = new Pen(series.Color, 1.2f * scale))
                foreach (var point in MarkerLocations(series, plot, scale)) PlotDrawing.DrawMarker(g, pen, point, 2.4f * scale);
            return hasData;
        }
        PointF[] MarkerLocations(ScopeSeries series, RectangleF plot, float scale)
        {
            if (plot.Width <= 0 || plot.Height <= 0) return new PointF[0];
            var points = new List<PointF>();
            foreach (var sample in series.Samples) {
                if (!SampleVisible(sample, series)) continue;
                PointF point = SampleLocation(sample, series, plot);
                if (points.Count > 0) {
                    PointF previous = points[points.Count - 1];
                    double distance = Math.Pow(point.X - previous.X, 2) + Math.Pow(point.Y - previous.Y, 2);
                    if (distance < 1e-6) continue;
                    if (distance < 64 * scale * scale) return new PointF[0];
                }
                points.Add(point);
            }
            return points.ToArray();
        }

    }
}
