using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MotorHost
{
    public sealed partial class MainForm
    {
        void ChooseCustomCanSettingsForSmoke()
        {
            SelectMenuItem(canNominal, Array.IndexOf(CanConnectionSettings.NominalRates, 500000));
            SelectMenuItem(canData, Array.IndexOf(CanConnectionSettings.DataRates, 2000000));
            SelectMenuItem(canSerial, Array.IndexOf(CanConnectionSettings.SerialRates, 921600)); SelectMenuItem(canBrs, 1);
        }
        void VerifyCanSettingsOfflineForSmoke(string outputDirectory)
        {
            CanConnectionSettings options = ReadCanSettings();
            if (options.NominalBitRate != 1000000 || options.DataBitRate != 5000000 || options.SerialBaudRate != 1000000 || options.Brs)
                throw new Exception("CAN 初始设置与原程序不一致");
            if (!preview.Text.Contains("Byte2-5") || !preview.Text.Contains("Byte11-12") || !preview.Text.Contains("有效 10"))
                throw new Exception("发送预览缺少字节位置或补齐说明");
            tabs.SelectedIndex = 2; SaveScreenshot(Path.Combine(outputDirectory, "can-settings-default.png"));
            ChooseCustomCanSettingsForSmoke(); options = ReadCanSettings();
            if (options.NominalBitRate != 500000 || options.DataBitRate != 2000000 || options.SerialBaudRate != 921600 || !options.Brs ||
                !preview.Text.Contains("BRS 开启") || state != SessionState.Disconnected || lastSentMotion != null)
                throw new Exception("离线修改 CAN 设置产生发送或未更新预览");
            SaveScreenshot(Path.Combine(outputDirectory, "can-settings-custom.png")); canDefaults.PerformClick();
            options = ReadCanSettings();
            if (options.NominalBitRate != 1000000 || options.DataBitRate != 5000000 || options.SerialBaudRate != 1000000 || options.Brs)
                throw new Exception("恢复默认 CAN 设置失败");
            Size original = ClientSize; ClientSize = new Size(1100, 700); CheckLayout(false);
            SaveScreenshot(Path.Combine(outputDirectory, "can-settings-small.png")); ClientSize = original;
            tabs.SelectedIndex = 0;
        }
        async Task VerifyCustomConnectionForSmoke(string outputDirectory)
        {
            int originalId = (int)jointId.Value, originalMode = modes.SelectedIndex;
            jointId.Value = 1; ChooseCustomCanSettingsForSmoke(); tabs.SelectedIndex = 2;
            ConnectClick(); await WaitFor(delegate { return state == SessionState.Idle; }, "自定义 CAN 设置模拟连接失败");
            if (canNominal.Enabled || canBrs.Enabled || canDefaults.Enabled) throw new Exception("自定义连接后 CAN 参数未锁定");
            SelectMenuItem(modes, 0); target.Text = "1"; duration.Text = "0"; StartClick();
            await WaitFor(delegate { return state == SessionState.Running && StatusCount >= 3; }, "自定义 CAN 设置未发送运动帧");
            bool brsMotion = false, brsEnable = false;
            foreach (DataGridViewRow row in logGrid.Rows)
            {
                if (Convert.ToString(row.Cells[1].Value) != "TX" || !row.Cells[4].ToolTipText.StartsWith("FD+B |")) continue;
                string data = Convert.ToString(row.Cells[4].Value);
                if (data.StartsWith("0x13 ")) brsMotion = true;
                if (data == "0x10 0x01") brsEnable = true;
            }
            ResetCanSettings();
            if (!brsMotion || !brsEnable || !ReadCanSettings().Brs || state != SessionState.Running)
                throw new Exception("BRS 未作用于实际发送或运行中恢复默认改变了连接快照");
            SaveScreenshot(Path.Combine(outputDirectory, "can-settings-connected.png"));
            RequestStop(); await WaitFor(delegate { return state == SessionState.Idle; }, "自定义 CAN 模拟停止失败");
            if (canNominal.Enabled || canDefaults.Enabled) throw new Exception("已连接空闲状态允许修改连接参数");
            ConnectClick(); await WaitFor(delegate { return state == SessionState.Disconnected; }, "自定义 CAN 模拟断开失败");
            if (!canNominal.Enabled || !canData.Enabled || !canSerial.Enabled || !canBrs.Enabled || !canDefaults.Enabled)
                throw new Exception("断开后 CAN 设置未恢复可编辑");
            ResetCanSettings(); jointId.Value = originalId; SelectMenuItem(modes, originalMode); target.Text = "0"; tabs.SelectedIndex = 0;
            File.WriteAllText(Path.Combine(outputDirectory, "can-settings-wire-check.txt"),
                "PASS: simulation custom nominal 500000 / data 2000000 / serial 921600 / BRS on; traced motion and enable frames are FD+B; parameters locked until disconnect; reset during connection ignored; original defaults restored. No physical port opened.");
        }
    }
}
