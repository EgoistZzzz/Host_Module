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
            s.Set("form.width", WindowState == FormWindowState.Normal ? Width : RestoreBounds.Width);
            s.Set("form.height", WindowState == FormWindowState.Normal ? Height : RestoreBounds.Height);
            s.Set("form.left", WindowState == FormWindowState.Normal ? Left : RestoreBounds.Left);
            s.Set("form.top", WindowState == FormWindowState.Normal ? Top : RestoreBounds.Top);
            s.Set("form.maximized", WindowState == FormWindowState.Maximized);
            s.Set("form.panel", !workspace.Panel1Collapsed); s.Set("form.split", workspace.SplitterDistance);
            s.Set("form.preview", previewExpanded); s.Set("form.logFollow", followLog.Checked);
            SaveChoice(s, "can.motor", motorProfiles); SaveChoice(s, "can.connection", connectionType); s.Set("can.port", ports.Text);
            s.Set("can.id", jointId.Text); s.Set("can.newId", newId.Text); SaveChoice(s, "can.mode", modes);
            s.Set("can.target", target.Text); s.Set("can.speed", speedLimit.Text); s.Set("can.current", currentLimit.Text); s.Set("can.duration", duration.Text);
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
            usart.SaveSettings(s);
        }
        static PlotAxisRange LoadCanRange(SessionSettings s, string p, PlotAxisRange fallback)
        {
            double min = s.Number(p + "0", fallback.Minimum, -1e100, 1e100), max = s.Number(p + "1", fallback.Maximum, -1e100, 1e100);
            return max > min ? new PlotAxisRange(min, max) : fallback;
        }
        internal void RestoreSession(SessionSettings s)
        {
            Width = s.Int("form.width", Width, MinimumSize.Width, 10000); Height = s.Int("form.height", Height, MinimumSize.Height, 10000);
            int left = s.Int("form.left", Left, -32000, 32000), top = s.Int("form.top", Top, -32000, 32000);
            var titlePoint = new Point(left + Math.Min(Width / 2, 200), top + 20);
            if (s.Has("form.left") && s.Has("form.top"))
                foreach (var screen in Screen.AllScreens) if (screen.WorkingArea.Contains(titlePoint)) { StartPosition = FormStartPosition.Manual; Location = new Point(left, top); break; }
            LoadChoice(s, "can.motor", motorProfiles); LoadChoice(s, "can.connection", connectionType);
            string port = s.Text("can.port", ports.Text);
            if (port.Length > 0 && port.Length <= 32 && !ports.Items.Contains(port)) ports.Items.Add(port);
            ports.Text = port;
            jointId.Text = s.Text("can.id", jointId.Text); newId.Text = s.Text("can.newId", newId.Text);
            LoadChoice(s, "can.mode", modes); target.Text = s.Text("can.target", target.Text);
            speedLimit.Text = s.Text("can.speed", speedLimit.Text); currentLimit.Text = s.Text("can.current", currentLimit.Text);
            duration.Text = s.Text("can.duration", duration.Text); LoadChoice(s, "can.frequency", frequencies); LoadChoice(s, "can.setting", settings);
            LoadChoice(s, "can.nominal", canNominal); LoadChoice(s, "can.data", canData); LoadChoice(s, "can.serial", canSerial); LoadChoice(s, "can.brs", canBrs);
            SetPreviewExpanded(s.Bool("form.preview", previewExpanded));
            int split = s.Int("form.split", workspace.SplitterDistance, workspace.Panel1MinSize, 10000);
            if (split <= workspace.Width - workspace.Panel2MinSize - workspace.SplitterWidth) { workspace.SplitterDistance = split; leftWidthInitialized = true; }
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
            usart.LoadSettings(s); UpdatePreview(); UpdateControls();
            if (s.Bool("form.maximized", false)) WindowState = FormWindowState.Maximized;
        }
    }
}
