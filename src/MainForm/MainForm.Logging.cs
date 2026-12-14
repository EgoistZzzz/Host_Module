using System;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MotorHost
{
    public sealed partial class MainForm
    {
        readonly CheckBox canAutoLog = new CheckBox(), usartAutoLog = new CheckBox();
        readonly LoggingPreferences loggingPreferences;
        bool loggingSettingsBusy;
        void InitializeLoggingSwitches()
        {
            canAutoLog.Checked = loggingPreferences.Can; usartAutoLog.Checked = loggingPreferences.Usart;
            usart.Receiver.SetAutomaticLogging(loggingPreferences.Usart);
            canAutoLog.CheckedChanged += async delegate { await ChangeAutomaticLogging(); };
            usartAutoLog.CheckedChanged += async delegate { await ChangeAutomaticLogging(); };
            help.SetToolTip(canAutoLog, "CAN 通信日志自动保存到 logs；关闭只停止磁盘写入，界面日志和电机控制继续。");
            help.SetToolTip(usartAutoLog, "USART 诊断日志和最多 1 MiB 诊断 BIN 自动存盘；与手动开始录波独立。运行中可切换。");
            if (loggingPreferences.Error != null) AddLog(loggingPreferences.Error);
        }
        async Task ChangeAutomaticLogging()
        {
            if (loggingSettingsBusy || closing) return;
            loggingSettingsBusy = true; canAutoLog.Enabled = usartAutoLog.Enabled = false;
            try {
                worker.SetAutomaticLogging(canAutoLog.Checked);
                if (usart.Receiver.Stats().AutomaticLogging != usartAutoLog.Checked) await usart.SetAutomaticLoggingAsync(usartAutoLog.Checked);
                try { loggingPreferences.Save(canAutoLog.Checked, usartAutoLog.Checked); }
                catch (Exception ex) { AddLog("日志开关本次已生效，但未能保存下次启动设置：" + ex.Message); MessageBox.Show(this, "日志开关本次已生效，但设置保存失败：" + ex.Message, "日志设置"); }
            } catch (Exception ex) { AddLog("日志设置失败：" + ex.Message); }
            finally {
                canAutoLog.Checked = worker.AutomaticLogging; usartAutoLog.Checked = usart.Receiver.Stats().AutomaticLogging;
                loggingSettingsBusy = false; canAutoLog.Enabled = usartAutoLog.Enabled = !closing;
            }
        }
    }
}
