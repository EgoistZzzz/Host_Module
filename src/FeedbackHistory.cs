using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace MotorHost
{
    public struct FeedbackSample
    {
        public readonly double Seconds;
        public readonly int Mode;
        public readonly float Position, Speed, Iq;
        public FeedbackSample(double seconds, Feedback value)
        { Seconds = seconds; Mode = value.Mode; Position = value.Position; Speed = value.Speed; Iq = value.Iq; }
        public float Value(int channel) { return channel == 0 ? Position : channel == 1 ? Speed : Iq; }
    }

    // UI-owned bounded ring. Time is stamped at reception by the worker, not at repaint.
    public sealed class FeedbackHistory
    {
        public const int Capacity = 24000;
        public const double RetentionSeconds = 120;
        readonly FeedbackSample[] samples = new FeedbackSample[Capacity];
        int first, count;
        double origin, lastReceived;
        public int Count { get { return count; } }
        public double LatestSeconds { get { return count == 0 ? 0 : At(count - 1).Seconds; } }
        public FeedbackSample At(int index)
        {
            if (index < 0 || index >= count) throw new ArgumentOutOfRangeException("index");
            return samples[(first + index) % Capacity];
        }
        public void Clear() { first = count = 0; origin = lastReceived = 0; }
        public bool Add(double receivedSeconds, Feedback value)
        {
            if (value == null || !value.Finite || (value.Profile.Fd ? value.Mode < 3 || value.Mode > 5 : value.Mode != -1) ||
                double.IsNaN(receivedSeconds) || double.IsInfinity(receivedSeconds) || receivedSeconds < 0 ||
                (count > 0 && receivedSeconds < lastReceived)) return false;
            if (count == 0) origin = receivedSeconds;
            lastReceived = receivedSeconds;
            double elapsed = receivedSeconds - origin;
            while (count > 0 && (count == Capacity || elapsed - At(0).Seconds > RetentionSeconds))
            { first = (first + 1) % Capacity; count--; }
            samples[(first + count) % Capacity] = new FeedbackSample(elapsed, value); count++;
            return true;
        }
        public FeedbackSample[] Snapshot(double start, double end)
        {
            var result = new List<FeedbackSample>();
            for (int i = 0; i < count; i++)
            { FeedbackSample sample = At(i); if (sample.Seconds >= start && sample.Seconds <= end) result.Add(sample); }
            return result.ToArray();
        }
        public void WriteCsv(TextWriter writer)
        {
            writer.WriteLine("elapsed_s,firmware_mode,output_angle_deg,output_speed_rpm,iq_A");
            for (int i = 0; i < count; i++)
            {
                FeedbackSample s = At(i);
                writer.WriteLine(s.Seconds.ToString("F6", CultureInfo.InvariantCulture) + "," + s.Mode + "," +
                    s.Position.ToString("R", CultureInfo.InvariantCulture) + "," + s.Speed.ToString("R", CultureInfo.InvariantCulture) + "," + s.Iq.ToString("R", CultureInfo.InvariantCulture));
            }
        }
    }
}
