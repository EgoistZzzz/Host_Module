using System;
using MotorHost;

namespace PhaseCurrentHost
{
    public sealed partial class UsartView
    {
        static void SaveBaud(SessionSettings s, string p, UartBaudSettings value)
        {
            s.Set(p + "mode", (int)value.Mode); s.Set(p + "clock", value.ClockHz);
            s.Set(p + "over", value.Oversampling); s.Set(p + "manual", value.ManualBaud);
        }
        static UartBaudSettings ReadBaud(SessionSettings s, string p, UartBaudSettings fallback, int requested)
        {
            var value = fallback.Copy();
            value.Mode = (UartBaudMode)s.Int(p + "mode", (int)value.Mode, 0, 2);
            value.ClockHz = s.Int(p + "clock", (int)value.ClockHz, 1000000, 600000000);
            value.Oversampling = s.Int(p + "over", value.Oversampling, 8, 16);
            value.ManualBaud = s.Number(p + "manual", value.ManualBaud, 1200, UartBaudSettings.MaximumDecodeBaud);
            try { value.Resolve(requested); return value; } catch (ArgumentException) { return fallback; }
        }
        internal void SaveSettings(SessionSettings s)
        {
            s.Set("usart.source", source.SelectedIndex); s.Set("usart.port", ports.Text); s.Set("usart.baud", baud.Text);
            s.Set("usart.sample", sampleRate.Value); s.Set("usart.logicChannel", logicChannel.Value);
            s.Set("usart.cacheSeconds", cacheSeconds.Value);
            s.Set("usart.logicRate", logicRate.SelectedIndex); s.Set("usart.invert", logicInvert.Checked);
            s.Set("usart.tab", tabs.SelectedIndex); s.Set("usart.frame", tableFrame.SelectedIndex); s.Set("usart.freeze", freezeTable.Checked);
            s.Set("timer.protocol", "JustFloat"); s.Set("timer.enabled", timeSettings.Enabled); s.Set("timer.channel", timeSettings.Channel); s.Set("timer.clock", timeSettings.ClockHz);
            s.Set("timer.max", timeSettings.MaxCount); s.Set("timer.down", timeSettings.CountDown);
            SaveBaud(s, "baud.live.", liveBaudSettings); SaveBaud(s, "baud.file.", fileBaudSettings);
            Curves.SaveLayout(s);
        }
        internal void LoadSettings(SessionSettings s)
        {
            source.SelectedIndex = s.Int("usart.source", source.SelectedIndex, 0, source.Items.Count - 1);
            ports.Text = s.Text("usart.port", ports.Text);
            int speed = s.Int("usart.baud", WireProtocol.DefaultBaudRate, 1200, WireProtocol.MaximumBaudRate); baud.Text = speed.ToString();
            sampleRate.Value = s.Int("usart.sample", (int)sampleRate.Value, (int)sampleRate.Minimum, (int)sampleRate.Maximum);
            cacheSeconds.Value = s.Int("usart.cacheSeconds", CurrentHistory.DefaultRetentionSeconds, (int)cacheSeconds.Minimum, (int)cacheSeconds.Maximum);
            logicChannel.Value = s.Int("usart.logicChannel", (int)logicChannel.Value, 0, 15);
            logicRate.SelectedIndex = s.Int("usart.logicRate", logicRate.SelectedIndex, 0, logicRate.Items.Count - 1);
            logicInvert.Checked = s.Bool("usart.invert", logicInvert.Checked);
            var timing = timeSettings.Copy(); timing.Enabled = s.Text("timer.protocol", "") == "JustFloat" && s.Bool("timer.enabled", false);
            timing.Channel = s.Int("timer.channel", timing.Channel, 0, 63);
            timing.ClockHz = s.Number("timer.clock", timing.ClockHz, 1, 2000000000);
            timing.MaxCount = s.Int("timer.max", timing.MaxCount, 1, 16777215); timing.CountDown = s.Bool("timer.down", timing.CountDown);
            try { timing.Validate((double)sampleRate.Value); timeSettings = timing; } catch (ArgumentException) { }
            liveBaudSettings = ReadBaud(s, "baud.live.", liveBaudSettings, speed);
            fileBaudSettings = ReadBaud(s, "baud.file.", fileBaudSettings, speed);
            tableFrame.SelectedIndex = s.Int("usart.frame", tableFrame.SelectedIndex, 0, tableFrame.Items.Count - 1);
            freezeTable.Checked = s.Bool("usart.freeze", freezeTable.Checked);
            tabs.SelectedIndex = s.Int("usart.tab", tabs.SelectedIndex, 0, tabs.TabCount - 1);
            UpdateTimeSettingsNote(); UpdateBaudSettingsNote(); Curves.LoadLayout(s); TickUi();
        }
    }
}
