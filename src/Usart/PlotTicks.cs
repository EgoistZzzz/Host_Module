using System;
using System.Collections.Generic;
using System.Globalization;

namespace PhaseCurrentHost
{
    // Tick positions are multiples of a readable step, independent of the viewport edges.
    public sealed class PlotTicks
    {
        public readonly double Step;
        public readonly double[] Values;
        public PlotTicks(PlotAxisRange range, int intervals)
        {
            intervals = Math.Max(2, Math.Min(20, intervals));
            Step = ReadableStep(range.Span / intervals);
            var values = new List<double>();
            for (int attempt = 0; attempt < 2; attempt++)
            {
                values.Clear();
                double first = Math.Ceiling(range.Minimum / Step - 1e-10);
                for (int i = 0; i <= intervals * 3 + 2; i++)
                {
                    double value = (first + i) * Step;
                    if (value > range.Maximum + Step * 1e-9) break;
                    if (value < range.Minimum - Step * 1e-9) continue;
                    if (Math.Abs(value) < Step * 1e-9) value = 0;
                    if (values.Count == 0 || value > values[values.Count - 1]) values.Add(value);
                }
                if (values.Count >= 2 || attempt == 1) break;
                Step = ReadableStep(Step * .4);
            }
            Values = values.ToArray();
        }
        static double ReadableStep(double raw)
        {
            double magnitude = Math.Pow(10, Math.Floor(Math.Log10(raw)));
            double fraction = raw / magnitude;
            return (fraction <= 1 ? 1 : fraction <= 2 ? 2 : fraction <= 5 ? 5 : 10) * magnitude;
        }
        public string Label(double value)
        {
            if (value == 0) return "0";
            int decimals = Math.Max(0, -(int)Math.Floor(Math.Log10(Step)));
            if (Math.Abs(value) >= 1e7 || Step < 1e-6)
            {
                int digits = Math.Max(0, Math.Min(14, (int)Math.Floor(Math.Log10(Math.Abs(value))) - (int)Math.Floor(Math.Log10(Step))));
                return value.ToString((digits == 0 ? "0" : "0." + new string('#', digits)) + "E+0", CultureInfo.InvariantCulture);
            }
            return value.ToString("F" + Math.Min(12, decimals), CultureInfo.InvariantCulture);
        }
    }
}
