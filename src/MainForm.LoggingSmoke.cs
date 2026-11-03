using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MotorHost
{
    public sealed partial class MainForm
    {
        async Task VerifyAutomaticLoggingUi(string output)
        {
            ModuleCheck(state == SessionState.Running && usart.Receiver.Stats().Running, "日志测试缺少双路模拟");
            bool ownsRecording = !usart.Receiver.Stats().Recording;
            string manual = ownsRecording ? Path.Combine(output, "logging-toggle-manual.bin") : usart.Receiver.Stats().RecordingPath;
            if (ownsRecording) usart.Receiver.StartRecording(manual);
            canAutoLog.Checked = false;
            await WaitFor(delegate { return !loggingSettingsBusy && worker.LogPath == null; }, "CAN 自动日志未关闭");
            usartAutoLog.Checked = false;
            await WaitFor(delegate { return !loggingSettingsBusy && !usart.Receiver.Stats().AutomaticLogging; }, "USART 自动日志未关闭");
            long count = usart.Receiver.Stats().Samples; await Task.Delay(120);
            ModuleCheck(state == SessionState.Running && usart.Receiver.Stats().Samples > count && usart.Receiver.Stats().Recording,
                "关闭自动日志影响控制/采集/手动录波");
            monitorTabs.SelectedIndex = 1; var size = ClientSize; ClientSize = new Size(1100, 720); await Task.Delay(80);
            var actions = canAutoLog.Parent;
            foreach (Control option in actions.Controls) ModuleCheck(actions.ClientRectangle.Contains(option.Bounds), "日志开关被裁切");
            ModuleCheck(canAutoLog.GetPreferredSize(Size.Empty).Width <= canAutoLog.Width && usartAutoLog.GetPreferredSize(Size.Empty).Width <= usartAutoLog.Width, "日志开关文字被遮挡");
            SaveScreenshot(Path.Combine(output, "automatic-logging-switches.png"));
            ClientSize = size; monitorTabs.SelectedIndex = 2;
            canAutoLog.Checked = true;
            await WaitFor(delegate { return !loggingSettingsBusy && worker.LogPath != null; }, "CAN 自动日志未恢复");
            usartAutoLog.Checked = true;
            await WaitFor(delegate { return !loggingSettingsBusy && usart.Receiver.Stats().AutomaticLogging; }, "USART 自动日志未恢复");
            if (ownsRecording) await Task.Run(delegate { usart.Receiver.StopRecording(); });
            ModuleCheck(state == SessionState.Running && new FileInfo(manual).Length > 0 && usart.Receiver.Stats().RecordDropped == 0,
                "日志切换破坏录波或重启控制");
            File.WriteAllText(Path.Combine(output, "automatic-logging-ui.txt"), "PASS: independent live CAN/USART automatic disk logging switches; 1100px layout; reception/control/manual recording continue; restoring logs does not restart motion. Smoke preferences isolated from user config. No hardware opened.");
        }
    }
}
