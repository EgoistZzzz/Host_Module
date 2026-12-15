using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using MotorHost.Usart;

namespace MotorHost
{
    public sealed partial class MainForm
    {
        internal async Task VerifyWaveAndMeterUi(string output)
        {
            tabs.SelectedIndex = 0;
            SelectMenuItem(modes, (int)MotionMode.Speed);
            ModuleCheck(waveChoice.Items.Count == 4 && waveChoice.Items[3].ToString() == "梯形波", "速度波形菜单不完整");
            waveChoice.SelectedIndex = 3;
            ModuleCheck(waveRise.Visible && waveHold.Visible && waveFall.Visible && !waveFrequency.Visible &&
                preview.Text.Contains("梯形波 · 首点示例"), "梯形波输入或发送预览缺失");
            SelectMenuItem(modes, (int)MotionMode.Position);
            ModuleCheck(waveChoice.Items.Count == 3 && waveChoice.SelectedIndex == 0, "位置模式仍保留梯形波");
            waveChoice.SelectedIndex = 1;
            ModuleCheck(waveFrequency.Visible && !waveRise.Visible &&
                ReadCommand().Waveform.Kind == MotionWaveKind.Sine && preview.Text.Contains("正弦波 · 首点示例"), "位置波形设置未进入命令");
            waveChoice.SelectedIndex = 0;

            var size = ClientSize;
            ClientSize = new Size(DisplayLayout.Pixels(1100, LayoutDpi), DisplayLayout.Pixels(720, LayoutDpi));
            tabs.SelectedIndex = 3;
            await Task.Delay(100);
            var originalMeter = new SessionSettings();
            SaveMeterSettings(originalMeter);
            meterMode.SelectedIndex = 0;
            torquePlaces.SelectedIndex = 0; speedPlaces.SelectedIndex = 3; powerPlaces.SelectedIndex = 2;
            meterBaud.Text = "57600";
            meterMode.SelectedIndex = 2;
            ModuleCheck(!powerPlaces.Visible && !speedPlaces.Visible, "ASCII 不应显示转速和功率");
            meterMode.SelectedIndex = 3;
            var allModes = new SessionSettings();
            SaveMeterSettings(allModes);
            LoadMeterSettings(allModes);
            meterMode.SelectedIndex = 0;
            ModuleCheck(torquePlaces.SelectedIndex == 0 && speedPlaces.SelectedIndex == 3 &&
                powerPlaces.SelectedIndex == 2 && meterBaud.Text == "57600", "分模式参数恢复失败");
            torquePlaces.SelectedIndex = 1; powerPlaces.SelectedIndex = 3; meterBaud.Text = "115200";
            UpdateMeterState(MeterState.Receiving);
            meterValues.Text = "0.8 N·m   0.998 rpm   0.000 kW";
            meterQuality.Text = new MeterQuality().Summary();
            meterMeasured.Text = "实测  950.0 Hz";
            leftLayoutKey = null; ResizeLeftPanels();
            await Task.Delay(100);
            SaveScreenshot(Path.Combine(output, "meter-mode0.png"));
            foreach (int mode in new[] { 0, 1, 2, 3 }) {
                meterMode.SelectedIndex = mode;
                meterRecord.Enabled = true;
                meterRecord.PerformClick();
                var csvPath = meterCsv.PathName;
                double now = HostTime.Now;
                AcceptMeterSample(new TorqueReading(now, .8, .998, .00008361));
                AcceptMeterSample(new TorqueReading(now + .01, .7, .999, .00007323));
                meterRecord.PerformClick();
                var capture = new System.Collections.Generic.List<SignalSample>(StagedUsartCapture.ReadSnapshot(csvPath));
                ModuleCheck(capture.Count == 2 && capture[0].Channels == (mode == 2 ? 1 : 3) &&
                    Math.Abs(capture[0].Value(0) - .8) < .0001 && (mode == 2 || capture[0].Value(2) > 0),
                    "仪表录波回读错误 " + mode);
                StagedUsartCapture.Delete(Path.GetDirectoryName(csvPath), csvPath);
            }
            meterRecord.Enabled = false;
            meterHistory.Clear();
            meterMode.SelectedIndex = 1;
            ModuleCheck(meterPort.Parent.Visible && meterBaud.Visible, "仪表串口设置布局异常");
            var editor = ScopeControl<TextBox>(this, "MeterFrequencyEditor");
            editor.Text = "17";
            PressEnterForSmoke(editor);
            ModuleCheck(serialRate.Hz == 17 && meterFrequency.Text == "17 Hz",
                "回车未应用串口频率");
            var savedMeter = new SessionSettings();
            SaveMeterSettings(savedMeter);
            meterFrequency.Text = "最快"; meterApply.PerformClick();
            ModuleCheck(serialRate.Hz == 0, "未切换至最快模式");
            LoadMeterSettings(savedMeter);
            ModuleCheck(serialRate.Hz == 17 && meterFrequency.Text == "17 Hz",
                "目标频率恢复异常");
            ModuleCheck(meterFind.Height == meterPort.Parent.Height && meterApply.Height == meterFrequency.Parent.Height &&
                meterBaud.Parent.Height == meterPort.Parent.Height && meterConnect.Height >= meterFind.Height,
                "扭矩仪按钮和输入框未对齐");
            SaveScreenshot(Path.Combine(output, "torque-meter-serial-settings.png"));
            int normalHeight = meterStatus.Height;
            SetMeterStatus("连接失败：由于线程退出或应用程序请求，已中止 I/O 操作。请检查连接后重试。", error: true);
            await Task.Delay(60);
            ModuleCheck(!meterMeasured.Visible && !meterStatus.AutoEllipsis &&
                meterStatus.Width >= meterStatus.Parent.DisplayRectangle.Width - 2 &&
                meterStatus.Height >= meterStatus.GetPreferredSize(new Size(meterStatus.Width, 0)).Height,
                "扭矩仪连接错误未完整显示");
            SaveScreenshot(Path.Combine(output, "torque-meter-error.png"));
            UpdateMeterState(MeterState.Receiving);
            await Task.Delay(60);
            ModuleCheck(meterMeasured.Visible && meterStatus.Height == normalHeight, "恢复接收后状态栏尺寸不正确");
            SetMeterStatus("未连接");
            LoadMeterSettings(originalMeter);
            meterMode.SelectedIndex = 3;
            var view = usart.Curves;
            monitorTabs.SelectedIndex = 2;
            usart.ShowCurveTab();
            view.AddPage("仪表拖放");
            view.Browser.EnableMeter(true);
            var source = ScopeControl<TreeView>(this, "TorqueMeterSignals");
            ModuleCheck(source.Nodes.Count == 1, "ASCII 通道应只有扭矩");
            await Task.Delay(80);
            DropSignalForSmoke((ScopeChannel)source.Nodes[0].Tag, view.Canvas, new Point(20, 20));
            view.Browser.EnableMeter(false);
            ModuleCheck(source.Nodes.Count == 3 && view.Windows.Count == 1, "恢复仪表通道失败");
            DropSignalForSmoke((ScopeChannel)source.Nodes[1].Tag, view.Windows[0].Chart, new Point(30, 30));
            ModuleCheck(view.Windows[0].Chart.Series.Count == 2, "转速未叠加到扭矩曲线");
            view.AddPage("仪表自检");
            var plot = ScopeControl<Button>(this, "ShowMeterCurves");
            plot.PerformClick(); plot.PerformClick();
            ModuleCheck(view.Windows.Count == 1 && view.Windows[0].Chart.LaneCount == 3, "仪表曲线未分成三条或重复创建");

            double t = HostTime.Now;
            meterHistory.Add(new TorqueReading(t, -12.34, 456, 7.89));
            meterHistory.Add(new TorqueReading(t + .2, -23.45, 567, 8.9));
            view.RefreshData(true);
            for (int i = 0; i < 3; i++)
            {
                var line = view.Windows[0].Chart.Series[i];
                ModuleCheck(line.Signal.Equals(ScopeChannel.Meter(i)) && line.Samples.Length == 2 &&
                    Math.Abs(line.Samples[0].Value(i) - (new[] { -12.34, 456, 7.89 })[i]) < .001,
                    "仪表单位或样本未显示 " + i);
            }
            view.SetPaused(true);
            meterHistory.Add(new TorqueReading(t + .3, 99, 99, 99));
            view.RefreshData(true);
            ModuleCheck(view.Windows[0].Chart.Series[0].Samples.Length == 2, "暂停未冻结仪表曲线");
            view.SetPaused(false); view.RefreshData(true);
            var chart = view.Windows[0].Chart;
            var third = Rectangle.Ceiling(chart.LaneBounds(2));
            var plotViewport = view.Canvas.Parent;
            ModuleCheck(plotViewport.RectangleToScreen(plotViewport.ClientRectangle).Contains(chart.RectangleToScreen(third)),
                "1100 逻辑像素宽度下功率曲线未完整显示");
            SaveScreenshot(Path.Combine(output, "torque-meter-curves.png"));
            File.WriteAllText(Path.Combine(output, "wave-meter-ui-smoke.txt"),
                "PASS: xSight waveform choices, first-point preview, serial meter fields, three scope lanes and frozen meter samples.");
            ClientSize = size;
        }
    }
}
