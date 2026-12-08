using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;

namespace MotorHost
{
    public sealed partial class MainForm
    {
        async Task VerifyProtocolChoicesForSmoke(string directory)
        {
            if (state != SessionState.Disconnected || canProtocols.Items.Count != 2)
                throw new Exception("通讯协议自检需要断开的两个协议选项。");
            var originalSession = new SessionSettings();
            CaptureSession(originalSession);
            string[] legacySpeeds = { "100", "150", "125", "61.1" };
            string[] legacyCurrents = { "150", "86", "25.4", "2.88" };
            for (int i = 0; i < legacySpeeds.Length; i++)
            {
                var legacy = new SessionSettings();
                legacy.Set("can.motor", i);
                RestoreSession(legacy);
                if (SelectedProtocol != (i == 3 ? MotorProfile.Can20B : MotorProfile.CiH408) ||
                    softwareSpeed.Text != legacySpeeds[i] || softwareCurrent.Text != legacyCurrents[i])
                    throw new Exception("旧型号配置未正确迁移到通讯协议和软件限额。");
            }
            RestoreSession(originalSession);
            Size original = ClientSize;
            jointId.Value = 1;
            foreach (MotorProfile profile in new[] { MotorProfile.CiH408, MotorProfile.Can20B, MotorProfile.Can20BPlanetary })
            {
                SelectForSmoke(canProtocols, profile.Fd ? 0 : 1);
                SelectForSmoke(classicFeedback, profile.PlanetaryFeedback ? 1 : 0);
                tabs.SelectedIndex = 2;
                if (ReadCanSettings().Profile != profile || ReadCanSettings().Brs ||
                    canData.Enabled != profile.Fd || classicFeedback.Enabled == profile.Fd)
                    throw new Exception("协议、反馈布局或连接参数未同步。");
                string name = profile.Fd ? "cih408" : profile.PlanetaryFeedback ? "can20b-planetary" : "can20b-harmonic";
                SaveScreenshot(Path.Combine(directory, name + "-settings.png"));
                tabs.SelectedIndex = 0;
                ClientSize = new Size(1100, 700);
                SelectForSmoke(modes, 3);
                CheckPreviewLayoutForSmoke(false);
                if (ReadCommand().Profile != profile || ReadCommand().Frame(0).Fd != profile.Fd)
                    throw new Exception("力位混合预览未使用当前协议。");
                SaveScreenshot(Path.Combine(directory, name + "-hybrid-preview.png"));
                ClientSize = original;
                SelectForSmoke(connectionType, 1);
                ConnectClick();
                await WaitFor(delegate { return state == SessionState.Idle; }, "协议模拟连接失败");
                if (canProtocols.Enabled || classicFeedback.Enabled || softwareCurrent.Enabled)
                    throw new Exception("连接后仍能修改协议、反馈布局或软件限流。");
                for (int mode = 0; mode < 4; mode++)
                {
                    SelectForSmoke(modes, mode);
                    target.Text = mode == 2 ? "0.1" : "1";
                    int before = StatusCount;
                    StartClick();
                    await WaitFor(delegate { return state == SessionState.Running && StatusCount >= before + 4; }, "协议控制启动失败");
                    if (lastFeedback == null || lastFeedback.Profile != profile || (!profile.Fd && lastFeedback.Mode != -1) ||
                        (profile.PlanetaryFeedback && !lastFeedback.HasTemperature))
                        throw new Exception("反馈未使用选择的协议布局。");
                    if (mode == 3)
                    {
                        hybridKp.Text = "10";
                        PressEnterForSmoke(hybridKp);
                        await WaitFor(delegate { return lastSentMotion != null && lastSentMotion.Kp == 10; }, "按回车未提交混合参考");
                    }
                    RequestStop();
                    await WaitFor(delegate { return state == SessionState.Idle; }, "协议停止失败");
                }
                tabs.SelectedIndex = 1;
                SelectForSmoke(settings, settings.Items.IndexOf("查询版本号"));
                ExecuteSettingClick();
                await WaitFor(delegate { return state == SessionState.Idle && settingResult.Text.Contains("固件版本"); }, "协议版本查询失败");
                SelectForSmoke(settings, settings.Items.IndexOf(profile.Fd ? "查询当前状态" : "查询当前位置"));
                ExecuteSettingClick();
                await WaitFor(delegate { return state == SessionState.Idle && settingResult.Text.Contains(profile.Fd ? "当前状态" : "当前位置"); }, "协议状态查询失败");
                ConnectClick();
                await WaitFor(delegate { return state == SessionState.Disconnected; }, "协议模拟断开失败");
                tabs.SelectedIndex = 0;
            }
            SelectForSmoke(classicFeedback, 0);
            SelectForSmoke(canProtocols, 0);
            SelectForSmoke(modes, 0);
            File.WriteAllText(Path.Combine(directory, "can-protocols-ui.txt"),
                "PASS: migration of four legacy model settings, two protocols, both E V1.2 feedback layouts, four modes, Enter on hybrid reference, software limit lock, read-only version/status queries, and narrow hybrid preview. No physical port opened.");
        }
    }
}
