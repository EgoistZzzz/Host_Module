using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace MotorHost
{
    public sealed partial class MainForm
    {
        void VerifyIdInputStyleForSmoke(string directory)
        {
            decimal oldId = jointId.Value, oldNewId = newId.Value; int oldTab = tabs.SelectedIndex, oldSetting = settings.SelectedIndex;
            tabs.SelectedIndex = 1; SelectMenuItem(settings, 2); jointId.Value = 255; newId.Value = 255;
            var panel = (IdInputPanel)newId.Parent;
            if (newId.Controls.Count != 0 || jointId.Controls.Count != 0) throw new Exception("ID 输入仍残留原生上下按钮窗口");
            panel.Increase.PerformClick(); if (newId.Value != 255) throw new Exception("ID 上界失效");
            panel.Decrease.PerformClick(); if (newId.Value != 254) throw new Exception("ID 减小按钮失效");
            newId.Value = 1; panel.Decrease.PerformClick(); if (newId.Value != 1) throw new Exception("ID 下界失效");
            newId.Text = "12"; panel.Increase.PerformClick(); if (newId.Value != 13) throw new Exception("ID 输入校验或增大按钮失效");
            newId.Text = "999"; if (newId.Value != 255) throw new Exception("粘贴越界 ID 未限幅");
            newId.Text = "0"; if (newId.Value != 1) throw new Exception("粘贴零 ID 未限幅");
            newId.Text = "abc"; if (newId.Value != 1 || newId.Text != "1") throw new Exception("非法 ID 未恢复有效值");
            newId.Text = "13"; if (newId.Value != 13) throw new Exception("ID 直接输入未提交");
            SaveScreenshot(Path.Combine(directory, "id-input-enabled.png"));
            SelectMenuItem(settings, 0); decimal before = newId.Value; panel.Increase.PerformClick();
            if (newId.Value != before || panel.Increase.Enabled || panel.Decrease.Enabled || panel.BackColor != UiTheme.SurfaceDisabled)
                throw new Exception("禁用 ID 输入框仍可修改或配色不一致");
            SaveScreenshot(Path.Combine(directory, "id-input-disabled.png"));
            newId.Value = oldNewId; jointId.Value = oldId; SelectMenuItem(settings, oldSetting); tabs.SelectedIndex = oldTab;
        }
    }
}
