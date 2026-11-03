using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;

namespace MotorHost
{
    public sealed partial class MainForm
    {
        async Task VerifyMotorProfilesForSmoke(string directory)
        {
            if (state != SessionState.Disconnected) throw new Exception("电机配置自检开始前必须断开模拟器");
            Size original = ClientSize; jointId.Value = 1;
            for (int profileIndex = 1; profileIndex < motorProfiles.Items.Count; profileIndex++)
            {
                SelectForSmoke(motorProfiles, profileIndex); MotorProfile profile = SelectedMotor;
                if (ReadCanSettings().Profile != profile || ReadCanSettings().Brs != profile.DefaultBrs ||
                    (profile.Fd ? settings.Items.Count != 4 : settings.Items.Count != 3)) throw new Exception("电机默认配置未同步");
                if (profile == MotorProfile.P60 && (ReadCanSettings().Brs || canBrs.SelectedIndex != 0 || !preview.Text.Contains("BRS 关闭")))
                    throw new Exception("60P 默认BRS未关闭或预览不一致");
                tabs.SelectedIndex = 2; UpdateControls();
                if (!profile.Fd && (canBrs.Enabled || canData.Enabled || !canFrameFormat.Text.Contains("经典"))) throw new Exception("40H 允许使用 FD 选项");
                SaveScreenshot(Path.Combine(directory, profile.Name + "-can-settings.png")); tabs.SelectedIndex = 0;
                foreach (Size size in new Size[] { original, new Size(1280, 800), new Size(1100, 700) })
                {
                    ClientSize = size;
                    foreach (int mode in new int[] { 0, 1, 2 })
                    {
                        SelectForSmoke(modes, mode); CheckPreviewLayoutForSmoke(false);
                        if (ReadCommand().Profile != profile || ReadCommand().Frame(0).Fd != profile.Fd) throw new Exception("预览与模式配置不匹配");
                        SaveScreenshot(Path.Combine(directory, profile.Name + "-preview-" + mode + "-" + size.Width + "x" + size.Height + ".png"));
                    }
                }
                ClientSize = original; SelectForSmoke(modes, 0); SelectForSmoke(connectionType, 1);
                PressEnterForSmoke(target); await Task.Delay(100);
                if (state != SessionState.Disconnected || lastSentMotion != null) throw new Exception("切换电机后离线回车触发发送");
                ConnectClick(); await WaitFor(delegate { return state == SessionState.Idle; }, profile.Name + " 模拟连接失败");
                if (motorProfiles.Enabled) throw new Exception("连接后可切换电机配置");
                for (int mode = 0; mode < 3; mode++)
                {
                    SelectForSmoke(modes, mode); target.Text = mode == 2 ? "0.1" : "1"; duration.Text = "0"; int before = StatusCount;
                    StartClick(); await WaitFor(delegate { return state == SessionState.Running && StatusCount >= before + 4; }, profile.Name + " 启动失败");
                    if (lastFeedback == null || lastFeedback.Profile != profile || curves.History.Count < 2 ||
                        !curves.AllPlotsVisible || (!profile.Fd && lastFeedback.Mode != -1)) throw new Exception("反馈/曲线配置错误");
                    target.Text = mode == 2 ? "-0.1" : "2"; await Task.Delay(100);
                    if (lastSentMotion.Target != (mode == 2 ? .1f : 1f)) throw new Exception("编辑自动改变参考");
                    PressEnterForSmoke(target);
                    float next = mode == 2 ? -.1f : 2f;
                    await WaitFor(delegate { return lastSentMotion != null && lastSentMotion.Target == next; }, profile.Name + " Enter 未更新参考");
                    if (!profile.Fd && lastFeedback.ModeName.Contains("模式")) throw new Exception("40H 伪造模式回读");
                    SaveScreenshot(Path.Combine(directory, profile.Name + "-running-" + mode + ".png"));
                    curves.SaveImage(Path.Combine(directory, profile.Name + "-curves-" + mode + ".png"));
                    using (var writer = new StreamWriter(Path.Combine(directory, profile.Name + "-feedback-" + mode + ".csv"))) curves.History.WriteCsv(writer);
                    RequestStop(); await WaitFor(delegate { return state == SessionState.Idle; }, profile.Name + " 停止失败");
                    if (!profile.Fd && (!status.Text.Contains("状态未知") || stop.Text != "停止发送")) throw new Exception("40H 伪造禁能确认");
                    PressEnterForSmoke(target); await Task.Delay(100);
                    if (state != SessionState.Idle) throw new Exception("停止后回车重新启动");
                }
                tabs.SelectedIndex = 1;
                if (profile == MotorProfile.P100)
                {
                    SelectForSmoke(settings, 1); ExecuteSettingClick();
                    await WaitFor(delegate { return state == SessionState.Idle && settingResult.Text.Contains("0x0C"); }, "100P MCUID 查询失败");
                    SaveScreenshot(Path.Combine(directory, "100P-mcuid.png"));
                }
                SelectForSmoke(settings, 0); ExecuteSettingClick();
                await WaitFor(delegate { return state == SessionState.Idle && settingResult.Text.Contains("ID 查询完成"); }, profile.Name + " ID 查询失败");
                ConnectClick(); await WaitFor(delegate { return state == SessionState.Disconnected; }, profile.Name + " 断开失败");
                tabs.SelectedIndex = 0;
            }
            SelectForSmoke(motorProfiles, 0); ClientSize = original;
            if (ReadCanSettings().Brs || ReadCommand().Profile != MotorProfile.P125 || settings.Items.Count != 4)
                throw new Exception("切回 125P 未恢复原配置");
            File.WriteAllText(Path.Combine(directory, "motor-profiles-ui.txt"),
                "PASS: 100P, 60P and 40H defaults, frame formats, locked profile, 3 modes x 3 window sizes, complete previews, actual simulator feedback/curves, Enter snapshots, edits-only no send, stopped Enter no start, ID discovery, 100P MCUID, 40H unknown mode/disable state, return to original 125P. No physical port opened.");
        }
    }
}
