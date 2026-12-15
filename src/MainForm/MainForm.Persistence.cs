using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace MotorHost
{
    public sealed partial class MainForm
    {
        string sessionSettingsPath;
        bool sessionSettingsReadable = true;
        static void SaveChoice(SessionSettings s, string key, ComboBox box) { s.Set(key, box.SelectedIndex); }
        static void LoadChoice(SessionSettings s, string key, ComboBox box)
        { if (box.Items.Count > 0) box.SelectedIndex = s.Int(key, box.SelectedIndex, 0, box.Items.Count - 1); }
        void InitializeSessionSettings()
        {
            sessionSettingsPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config", "session.ini");
            try { RestoreSession(SessionSettings.Load(sessionSettingsPath)); }
            catch (Exception ex) {
                sessionSettingsReadable = false;
                MessageBox.Show(this, "无法读取上次设置，本次使用默认设置且不会覆盖原文件：\n" + ex.Message, "设置恢复失败");
            }
        }
        void SaveSessionSettings()
        {
            if (sessionSettingsPath == null || !sessionSettingsReadable) return;
            try { var s = new SessionSettings(); CaptureSession(s); s.Save(sessionSettingsPath); }
            catch (Exception ex) { MessageBox.Show(this, "设置未能保存：\n" + ex.Message, "设置保存失败"); }
        }
        internal void CaptureSession(SessionSettings s)
        {
            s.Set("form.dpi", DeviceDpi);
            s.Set("form.scalePercent", ScalePercent);
            s.Set("form.width", WindowState == FormWindowState.Normal ? Width : RestoreBounds.Width);
            s.Set("form.height", WindowState == FormWindowState.Normal ? Height : RestoreBounds.Height);
            s.Set("form.left", WindowState == FormWindowState.Normal ? Left : RestoreBounds.Left);
            s.Set("form.top", WindowState == FormWindowState.Normal ? Top : RestoreBounds.Top);
            s.Set("form.maximized", WindowState == FormWindowState.Maximized);
            s.Set("form.panel", controlPanelVisible); s.Set("form.split", DisplayLayout.Pixels(preferredSidebarWidth, DeviceDpi));
            s.Set("form.preview", previewExpanded); s.Set("form.logFollow", followLog.Checked);
            SaveChoice(s, "can.protocol", canProtocols); SaveChoice(s, "can.classicFeedback", classicFeedback);
            s.Set("can.softwareSpeed", softwareSpeed.Text); s.Set("can.softwareCurrent", softwareCurrent.Text);
            // Keep persisted adapter IDs stable across menu reordering: serial=0, demo=1, USB FD=2.
            s.Set("can.connection", connectionType.SelectedIndex == CanFdAdapter ? 2 : connectionType.SelectedIndex == DemoAdapter ? 1 : 0); SaveChoice(s, "can.usb", usbChoice); s.Set("can.port", ports.Text);
            s.Set("can.id", jointId.Text); s.Set("can.newId", newId.Text); SaveChoice(s, "can.mode", modes);
            s.Set("can.speed", speedLimit.Text); s.Set("can.current", currentLimit.Text); s.Set("can.duration", duration.Text);
            SaveChoice(s, "can.frequency", frequencies); SaveChoice(s, "can.setting", settings);
            SaveChoice(s, "can.nominal", canNominal); SaveChoice(s, "can.data", canData); SaveChoice(s, "can.serial", canSerial); SaveChoice(s, "can.brs", canBrs);
            s.Set("form.leftTab", tabs.SelectedIndex); s.Set("form.monitorTab", monitorTabs.SelectedIndex);
            s.Set("canPlot.window", curves.WindowSeconds); s.Set("canPlot.sync", curves.SyncXAxes);
            s.Set("canPlot.paused", curves.Paused); s.Set("canPlot.expanded", canCurvesExpanded);
            for (int i = 0; i < 3; i++) {
                var view = curves.GetPlot(i).View; string p = "canPlot." + i + ".";
                s.Set(p + "autoX", view.AutoX); s.Set(p + "autoY", view.AutoY);
                s.Set(p + "x0", view.X.Minimum); s.Set(p + "x1", view.X.Maximum);
                s.Set(p + "y0", view.Y.Minimum); s.Set(p + "y1", view.Y.Maximum);
            }
            SaveWaveSettings(s); SaveMeterSettings(s);
            usart.SaveSettings(s);
        }
        static PlotAxisRange LoadCanRange(SessionSettings s, string p, PlotAxisRange fallback)
        {
            double min = s.Number(p + "0", fallback.Minimum, -1e100, 1e100), max = s.Number(p + "1", fallback.Maximum, -1e100, 1e100);
            return max > min ? new PlotAxisRange(min, max) : fallback;
        }
        internal void RestoreSession(SessionSettings s)
        {
            RestoreScale(s);
            RestoreWindowMonitor(s);
            if (watchingDisplays) RestoreWindowPlacement(s);
            else pendingWindowLayout = s;
            int legacy = s.Int("can.motor", -1, -1, 3);
            canProtocols.SelectedIndex = s.Int("can.protocol", legacy == 3 ? 1 : 0, 0, canProtocols.Items.Count - 1);
            LoadChoice(s, "can.classicFeedback", classicFeedback);
            string[] legacySpeeds = { "100", "150", "125", "61.1" };
            string[] legacyCurrents = { "150", "86", "25.4", "2.88" };
            softwareSpeed.Text = s.Text("can.softwareSpeed", legacy < 0 ? softwareSpeed.Text : legacySpeeds[legacy]);
            softwareCurrent.Text = s.Text("can.softwareCurrent", legacy < 0 ? softwareCurrent.Text : legacyCurrents[legacy]);
            int adapter = s.Int("can.connection", 2, 0, 2);
            connectionType.SelectedIndex = adapter == 2 ? CanFdAdapter : adapter == 1 ? DemoAdapter : SerialAdapter; LoadChoice(s, "can.usb", usbChoice);
            string port = s.Text("can.port", ports.Text);
            if (port.Length > 0 && port.Length <= 32 && !ports.Items.Contains(port)) ports.Items.Add(port);
            ports.Text = port;
            jointId.Text = s.Text("can.id", jointId.Text); newId.Text = s.Text("can.newId", newId.Text);
            LoadChoice(s, "can.mode", modes); ResetMotionReferences();
            speedLimit.Text = s.Text("can.speed", speedLimit.Text); currentLimit.Text = s.Text("can.current", currentLimit.Text);
            duration.Text = s.Text("can.duration", duration.Text); LoadChoice(s, "can.frequency", frequencies); LoadChoice(s, "can.setting", settings);
            LoadChoice(s, "can.nominal", canNominal); LoadChoice(s, "can.data", canData); LoadChoice(s, "can.serial", canSerial); LoadChoice(s, "can.brs", canBrs);
            if (!SelectedProtocol.Fd) { canNominal.SelectedIndex = Array.IndexOf(CanConnectionSettings.NominalRates, 1000000); canBrs.SelectedIndex = 0; frequencies.SelectedIndex = 4; }
            SetPreviewExpanded(s.Bool("form.preview", previewExpanded));
            SetControlPanelVisible(s.Bool("form.panel", true)); followLog.Checked = s.Bool("form.logFollow", followLog.Checked);
            tabs.SelectedIndex = s.Int("form.leftTab", tabs.SelectedIndex, 0, tabs.TabCount - 1);
            monitorTabs.SelectedIndex = s.Int("form.monitorTab", monitorTabs.SelectedIndex, 0, monitorTabs.TabCount - 1);
            int seconds = s.Int("canPlot.window", curves.WindowSeconds, 10, 60);
            if (seconds == 10 || seconds == 30 || seconds == 60) curves.WindowSeconds = seconds;
            curves.SyncXAxes = s.Bool("canPlot.sync", curves.SyncXAxes);
            for (int i = 0; i < 3; i++) {
                var view = curves.GetPlot(i).View; string p = "canPlot." + i + ".";
                view.X = LoadCanRange(s, p + "x", view.X); view.Y = LoadCanRange(s, p + "y", view.Y);
                view.AutoX = s.Bool(p + "autoX", view.AutoX); view.AutoY = s.Bool(p + "autoY", view.AutoY);
            }
            curves.SetExpanded(s.Bool("canPlot.expanded", false)); if (s.Bool("canPlot.paused", false)) curves.SetPaused(true);
            LoadWaveSettings(s); LoadMeterSettings(s);
            usart.LoadSettings(s); UpdatePreview(); UpdateControls();
        }
    }
}
