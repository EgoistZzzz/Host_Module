using System;

namespace MotorHost
{
    public enum PlotZoomRegion { None, XAxis, YAxis, PlotArea }

    public struct PlotAxisRange
    {
        public readonly double Minimum, Maximum;
        public double Span { get { return Maximum - Minimum; } }
        public PlotAxisRange(double minimum, double maximum)
        {
            if (double.IsNaN(minimum) || double.IsInfinity(minimum) || double.IsNaN(maximum) ||
                double.IsInfinity(maximum) || maximum <= minimum || double.IsInfinity(maximum - minimum))
                throw new ArgumentException("无效坐标范围。");
            Minimum = minimum; Maximum = maximum;
        }
        public PlotAxisRange Zoom(double factor, double fraction, double minimumSpan, double maximumSpan, bool nonnegative)
        {
            fraction = Math.Max(0, Math.Min(1, fraction));
            double floor = Math.Max(minimumSpan, Math.Max(Math.Abs(Minimum), Math.Abs(Maximum)) * 1e-12);
            double span = Math.Max(floor, Math.Min(maximumSpan, Span * factor));
            double low = Minimum + Span * fraction - span * fraction;
            if (nonnegative) low = Math.Max(0, low);
            return new PlotAxisRange(low, low + span);
        }
        public PlotAxisRange Shift(double amount, bool nonnegative)
        {
            if (double.IsNaN(amount) || double.IsInfinity(amount)) throw new ArgumentException("无效平移量。");
            double low = Minimum + amount;
            if (nonnegative) low = Math.Max(0, low);
            return new PlotAxisRange(low, low + Span);
        }
    }

    // Display-only ranges. No connection to motion commands or acquisition state.
    public sealed class PlotViewport
    {
        readonly double minTimeSpan, maxTimeSpan;

        public PlotViewport(double minTimeSpan = .01, double maxTimeSpan = FeedbackHistory.RetentionSeconds)
        {
            this.minTimeSpan = minTimeSpan;
            this.maxTimeSpan = maxTimeSpan;
        }

        public bool AutoX = true, AutoY = true;
        public PlotAxisRange X = new PlotAxisRange(0, 30);
        public PlotAxisRange Y = new PlotAxisRange(-1.24, 1.24);
        public bool Zoom(PlotZoomRegion region, int wheelDelta, double xFraction, double yFraction)
        {
            if (region == PlotZoomRegion.None || wheelDelta == 0) return false;
            double factor = Math.Pow(.8, Math.Max(-20, Math.Min(20, wheelDelta / 120.0)));
            if (region == PlotZoomRegion.XAxis || region == PlotZoomRegion.PlotArea)
            { X = X.Zoom(factor, xFraction, minTimeSpan, maxTimeSpan, true); AutoX = false; }
            if (region == PlotZoomRegion.YAxis || region == PlotZoomRegion.PlotArea)
            { Y = Y.Zoom(factor, yFraction, .000001, 1e40, false); AutoY = false; }
            return true;
        }
        public bool Pan(PlotZoomRegion region, double xFraction, double yFraction)
        {
            if (region == PlotZoomRegion.None) return false;
            if (region == PlotZoomRegion.XAxis || region == PlotZoomRegion.PlotArea) { X = X.Shift(-xFraction * X.Span, true); AutoX = false; }
            if (region == PlotZoomRegion.YAxis || region == PlotZoomRegion.PlotArea) { Y = Y.Shift(yFraction * Y.Span, false); AutoY = false; }
            return true;
        }
        public void RestoreAutomatic(PlotZoomRegion region)
        {
            if (region == PlotZoomRegion.XAxis || region == PlotZoomRegion.PlotArea) AutoX = true;
            if (region == PlotZoomRegion.YAxis || region == PlotZoomRegion.PlotArea) AutoY = true;
        }
    }
}
