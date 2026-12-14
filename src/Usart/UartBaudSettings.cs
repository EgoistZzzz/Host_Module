using System;
using System.Globalization;

namespace MotorHost.Usart
{
    public enum UartBaudMode { Nominal, Gd32Divider, Manual }

    // Only sets the DSLogic software decoder's bit period. It does not configure the MCU or a COM port.
    public sealed class UartBaudSettings
    {
        public const double MaximumDecodeBaud = 50000000;
        public UartBaudMode Mode;
        public long ClockHz = 200000000;
        public int Oversampling = 16;
        public double ManualBaud = WireProtocol.DefaultBaudRate;

        public static UartBaudSettings DefaultProfile()
        { return new UartBaudSettings { Mode = UartBaudMode.Gd32Divider }; }
        public UartBaudSettings Copy() { return (UartBaudSettings)MemberwiseClone(); }

        public double Resolve(int requestedBaud)
        {
            if (requestedBaud < 1200 || requestedBaud > WireProtocol.MaximumBaudRate)
                throw new ArgumentException("请填写 1200..15000000 的固件目标波特率。");
            double actual;
            if (Mode == UartBaudMode.Nominal) actual = requestedBaud;
            else if (Mode == UartBaudMode.Manual) actual = ManualBaud;
            else if (Mode == UartBaudMode.Gd32Divider) {
                if (ClockHz < 1000000 || ClockHz > 600000000 || (Oversampling != 8 && Oversampling != 16))
                    throw new ArgumentException("GD32 分频修正需要 1..600 MHz 的 USART 时钟，以及 8 或 16 倍过采样。");
                // Match the compiled GD32H73x/75x library usart_baudrate_set(), including its integer rounding.
                long udiv = ((Oversampling == 8 ? 2 : 1) * ClockHz + requestedBaud / 2) / requestedBaud;
                long brr = (udiv & 0xfff0) | (Oversampling == 8 ? (udiv >> 1) & 7 : udiv & 15);
                if (udiv > 65535 || (brr >> 4) == 0)
                    throw new ArgumentException("此时钟/过采样组合超出正常分频范围；请核对板端配置，不能只修改目标波特率。");
                long ticksPerBit = (brr >> 4) * Oversampling + (brr & (Oversampling == 8 ? 7 : 15));
                actual = (double)ClockHz / ticksPerBit;
            } else throw new ArgumentException("未知的波特率校正方式。");
            if (double.IsNaN(actual) || double.IsInfinity(actual) || actual < 1200 || actual > MaximumDecodeBaud)
                throw new ArgumentException("实际解码波特率须为 1200..50000000。");
            return actual;
        }

        public string Description
        {
            get {
                if (Mode == UartBaudMode.Nominal) return "按填写值";
                if (Mode == UartBaudMode.Manual) return "手动实际速率";
                return "GD32 " + (ClockHz / 1000000.0).ToString("0.###", CultureInfo.InvariantCulture) + " MHz / " + Oversampling + "倍";
            }
        }
    }
}
