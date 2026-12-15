using System;
using System.Drawing;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MotorHost
{
    public sealed partial class MainForm
    {
        async Task VerifyFirmwareUpgradeForSmoke(string outputDirectory)
        {
            tabs.SelectedIndex = 1;
            if (firmwareUpgradeButton.Enabled) throw new Exception("断开时升级按钮仍可用");
            jointId.Value = 1;
            SelectMenuItem(connectionType, DemoAdapter);
            ConnectClick();
            await WaitFor(delegate { return state == SessionState.Idle && firmwareUpgradeButton.Enabled; }, "升级模拟连接失败");
            var bytes = new byte[] { 0x00, 0x20, 0x00, 0x20, 0x09, 0x00, 0x04, 0x08, 0x00, 0xBF, 0x70, 0x47 };
            BeginFirmwareUpgrade(1, new FirmwareImage(bytes), FirmwareImage.ParseVersion("7D.FE.0A.F2"));
            await WaitFor(delegate { return state == SessionState.UpgradingFirmware; }, "未进入升级状态");
            if (start.Enabled || executeSetting.Enabled || firmwareUpgradeButton.Enabled)
                throw new Exception("升级中仍可发送运动或设置指令");
            await WaitFor(delegate { return state == SessionState.Idle && settingResult.Text.Contains("固件升级完成"); }, "模拟升级未完成");
            if (!settingResult.Text.Contains("7D.FE.0A.F2")) throw new Exception("升级结果缺少目标版本");
            SaveScreenshot(Path.Combine(outputDirectory, "firmware-upgrade.png"));
            ConnectClick();
            await WaitFor(delegate { return state == SessionState.Disconnected; }, "升级模拟断开失败");
            tabs.SelectedIndex = 0;
        }
    }
}
