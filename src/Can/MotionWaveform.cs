using System;
using System.Globalization;

namespace MotorHost
{
    public enum MotionWaveKind { None, Sine, Square, Trapezoid }

    // Target is the signed peak, in the existing output-shaft units.
    public struct MotionWaveform : IEquatable<MotionWaveform>
    {
        public readonly MotionWaveKind Kind;
        public readonly double Hertz, Rise, Hold, Fall;

        public MotionWaveform(MotionWaveKind kind, double hertz = 0, double rise = 0, double hold = 0, double fall = 0)
        {
            Kind = kind; Hertz = hertz; Rise = rise; Hold = hold; Fall = fall;
        }

        internal void Validate(MotionMode mode, int sendRate)
        {
            if (Kind == MotionWaveKind.None) return;
            if (mode != MotionMode.Speed && mode != MotionMode.Position)
                throw new ArgumentException("只有速度和位置模式支持波形。");
            if (Kind == MotionWaveKind.Trapezoid)
            {
                if (mode != MotionMode.Speed) throw new ArgumentException("梯形波仅支持速度模式。");
                double step = 1.0 / sendRate;
                if (!(Rise >= step && Fall >= step && Hold >= 0 && Rise + Hold + Fall <= 3600))
                    throw new ArgumentException("梯形波的上升、下降时间至少各一个发送周期，保持时间非负，总时长不超过 3600 秒。");
            }
            else if (Kind != MotionWaveKind.Sine && Kind != MotionWaveKind.Square)
                throw new ArgumentException("波形类型无效。");
            else if (!(Hertz > 0 && Hertz <= sendRate / 8.0))
                throw new ArgumentException("波形频率必须大于 0，每周期至少保留 8 个发送点，当前上限 " +
                    (sendRate / 8.0).ToString("G", CultureInfo.InvariantCulture) + " Hz。");
        }

        internal float ValueAt(float peak, double seconds)
        {
            switch (Kind)
            {
                case MotionWaveKind.Sine:
                    return (float)(peak * Math.Sin(2 * Math.PI * ((seconds * Hertz) % 1)));
                case MotionWaveKind.Square:
                    return (seconds * Hertz) % 1 < .5 ? peak : -peak;
                case MotionWaveKind.Trapezoid:
                    if (IsComplete(seconds)) return 0;
                    if (seconds < Rise) return (float)(peak * (seconds / Rise));
                    if (seconds < Rise + Hold) return peak;
                    return (float)(peak * Math.Max(0, 1 - (seconds - Rise - Hold) / Fall));
                default:
                    return peak;
            }
        }

        internal bool IsComplete(double seconds)
        { return Kind == MotionWaveKind.Trapezoid && seconds >= Rise + Hold + Fall; }

        public bool Equals(MotionWaveform other)
        {
            return Kind == other.Kind &&
                (Kind == MotionWaveKind.None ||
                 (Kind == MotionWaveKind.Trapezoid
                    ? Rise == other.Rise && Hold == other.Hold && Fall == other.Fall
                    : Hertz == other.Hertz));
        }
    }
}
