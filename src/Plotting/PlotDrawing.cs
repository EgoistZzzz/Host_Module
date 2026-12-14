using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace MotorHost
{
    struct PlotPoint
    {
        public readonly double X, Y;
        public PlotPoint(double x, double y) { X = x; Y = y; }
    }

    internal static class PlotDrawing
    {
        internal static PlotPoint ToPixel(RectangleF plot, PlotAxisRange xRange, PlotAxisRange yRange, double time, double value)
        {
            return new PlotPoint(plot.Left + (time - xRange.Minimum) / xRange.Span * plot.Width,
                plot.Bottom - (value - yRange.Minimum) / yRange.Span * plot.Height);
        }

        static SizeF LabelSize(Graphics graphics, Font font, string text, float scale)
        {
            SizeF measured = graphics.MeasureString(text, font);
            return new SizeF((float)Math.Ceiling(measured.Width) + 14 * scale, (float)Math.Ceiling(measured.Height) + 8 * scale);
        }

        internal static RectangleF LabelBounds(Graphics graphics, Font font, Rectangle bounds, float scale,
            PointF anchor, PlotLabelQuadrant quadrant, ref string label)
        {
            SizeF size = LabelSize(graphics, font, label, scale);
            if (size.Height > Math.Max(anchor.Y - bounds.Top, bounds.Bottom - anchor.Y) - 2 * scale) {
                label = label.Replace("\n", "  ");
                size = LabelSize(graphics, font, label, scale);
            }
            RectangleF wanted = PlotAnnotation.Bounds(anchor, size, quadrant);
            RectangleF available = bounds;
            available.Inflate(-scale, -scale);
            if (available.Contains(wanted)) return wanted;
            foreach (PlotLabelQuadrant direction in Enum.GetValues(typeof(PlotLabelQuadrant))) {
                RectangleF alternate = PlotAnnotation.Bounds(anchor, size, direction);
                if (available.Contains(alternate)) return alternate;
            }
            return wanted;
        }

        internal static PlotZoomRegion HitTest(RectangleF plot, Point point, bool showTime)
        {
            if (plot.Width < 20 || plot.Height < 10) return PlotZoomRegion.None;
            if (point.Y >= plot.Top && point.Y <= plot.Bottom) {
                if (point.X < plot.Left) return PlotZoomRegion.YAxis;
                if (point.X <= plot.Right) return PlotZoomRegion.PlotArea;
            }
            if (showTime && point.X >= plot.Left && point.X <= plot.Right && point.Y >= plot.Bottom)
                return PlotZoomRegion.XAxis;
            return PlotZoomRegion.None;
        }

        internal static bool BeyondDragThreshold(Point point, Point origin)
        {
            return Math.Abs(point.X - origin.X) >= Math.Max(2, SystemInformation.DragSize.Width / 2) ||
                Math.Abs(point.Y - origin.Y) >= Math.Max(2, SystemInformation.DragSize.Height / 2);
        }

        internal static void DrawAxes(Graphics g, Font font, PlotAxisRange xRange, Rectangle bounds, RectangleF plot, PlotAxisRange yRange, float scale, bool showTime)
        {
            using (var border = new Pen(Color.FromArgb(218, 226, 236)))
            using (var grid = new Pen(Color.FromArgb(235, 240, 246)))
            using (var ink = new SolidBrush(Color.FromArgb(103, 119, 138)))
            using (var right = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
            using (var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center }) {
                var yt = new PlotTicks(yRange, Math.Max(2, Math.Min(8, (int)(plot.Height / (38 * scale)))));
                foreach (double value in yt.Values) {
                    float y = (float)(plot.Bottom - (value - yRange.Minimum) / yRange.Span * plot.Height);
                    g.DrawLine(grid, plot.Left, y, plot.Right, y);
                    g.DrawString(yt.Label(value), font, ink, new RectangleF(bounds.X, y - 10 * scale, plot.Left - bounds.X - 6 * scale, 20 * scale), right);
                }
                var xt = new PlotTicks(xRange, Math.Max(2, Math.Min(10, (int)(plot.Width / (90 * scale)))));
                foreach (double value in xt.Values) {
                    float x = (float)(plot.Left + (value - xRange.Minimum) / xRange.Span * plot.Width);
                    g.DrawLine(grid, x, plot.Top, x, plot.Bottom);
                    if (!showTime) continue;
                    string label = xt.Label(value); float width = g.MeasureString(label, font).Width;
                    float left = Math.Max(bounds.Left, Math.Min(bounds.Right - width, x - width / 2));
                    g.DrawString(label, font, ink, new RectangleF(left, plot.Bottom + 2 * scale, width, 20 * scale), center);
                }
                g.DrawRectangle(border, plot.X, plot.Y, plot.Width, plot.Height);
            }
        }

        internal static void DrawMarker(Graphics graphics, Pen pen, PointF point, float radius)
        {
            graphics.FillEllipse(Brushes.White, point.X - radius, point.Y - radius, radius * 2, radius * 2);
            graphics.DrawEllipse(pen, point.X - radius, point.Y - radius, radius * 2, radius * 2);
        }

        internal static void DrawSegment(Graphics graphics, Pen pen, Brush color, List<PlotPoint> line, RectangleF plot)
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
