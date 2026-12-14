using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MotorHost
{
    public sealed partial class MainForm
    {
        [DllImport("user32.dll")]
        static extern IntPtr GetWindowDpiAwarenessContext(IntPtr window);
        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool AreDpiAwarenessContextsEqual(IntPtr left, IntPtr right);
        [DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

        void SimulateDpiTransition(int dpi, Rectangle suggested)
        {
            IntPtr rect = Marshal.AllocHGlobal(sizeof(int) * 4);
            try
            {
                Marshal.WriteInt32(rect, 0, suggested.Left);
                Marshal.WriteInt32(rect, 4, suggested.Top);
                Marshal.WriteInt32(rect, 8, suggested.Right);
                Marshal.WriteInt32(rect, 12, suggested.Bottom);
                SendMessage(Handle, 0x02E0, new IntPtr(dpi | (dpi << 16)), rect); // WM_DPICHANGED
            }
            finally { Marshal.FreeHGlobal(rect); }
        }

        async Task CheckWideDisplayText(string output, StringBuilder report)
        {
            tabs.SelectedIndex = 0;
            monitorTabs.SelectedIndex = 0;
            SelectForSmoke(modes, 0);
            ScopeControl<ComboBox>(usart.ConnectionBar, "UsartBaud").Text = "12000000";
            await Task.Delay(120);
            var toolbar = ScopeControl<FlowLayoutPanel>(curves, "CanCurveToolbar");
            var summary = ScopeControl<Label>(curves, "CanCurveSummary");
            var baudEditor = ScopeControl<TextBox>(usart.ConnectionBar, "UsartBaudEditor");
            // Reproduce controls retaining their original 96-DPI widths on startup.
            foreach (Control tool in toolbar.Controls)
                if (tool is UiButton) tool.Size = new Size(80, 30);
            controlPanelButton.Size = new Size(80, 30);
            baudEditor.Parent.Width = 124;
            motionGrid.ColumnStyles[0].Width = 136;
            ((TableLayoutPanel)summary.Parent).RowStyles[2].Height = 18;

            RefreshDisplayLayout();
            await Task.Delay(150);

            int dpi = DeviceDpi;
            foreach (Control tool in toolbar.Controls)
            {
                if (!(tool is UiButton)) continue;
                Size text = TextRenderer.MeasureText(tool.Text, tool.Font);
                ModuleCheck(tool.Width >= DisplayLayout.Pixels(80, dpi) && tool.Width > text.Width &&
                    tool.Height > text.Height, "曲线按钮文字被裁切 " + tool.Text + " " + tool.Size + "/" + text);
            }
            ModuleCheck(controlPanelButton.Width >= DisplayLayout.Pixels(80, dpi) &&
                controlPanelButton.Width > TextRenderer.MeasureText(controlPanelButton.Text, controlPanelButton.Font).Width,
                "顶部收起面板按钮文字被裁切");
            ModuleCheck(baudEditor.Text == "12000000" &&
                baudEditor.ClientSize.Width > TextRenderer.MeasureText(baudEditor.Text, baudEditor.Font).Width,
                "12000000 波特率未完整显示");
            foreach (Control field in motionGrid.Controls)
            {
                var label = field as Label;
                if (label == null || !label.Visible || motionGrid.GetColumnSpan(label) > 1 || motionGrid.GetColumn(label) != 0) continue;
                Size text = TextRenderer.MeasureText(label.Text, label.Font);
                ModuleCheck(label.Width >= text.Width && label.Height >= text.Height, "运动参数名称被裁切 " + label.Text + " " + label.Size + "/" + text);
            }
            ModuleCheck(summary.Height > summary.Font.Height && summary.Parent.ClientRectangle.Contains(summary.Bounds),
                "曲线底部状态行文字被裁切");
            SaveScreenshot(Path.Combine(output, "wide-150pct-can.png"));
            report.AppendLine("PASS CAN motion labels, toolbar buttons, baud and curve status at 150% after startup size mismatch");
        }

        async Task CheckUsartCurveActions(string output, StringBuilder report)
        {
            monitorTabs.SelectedIndex = 2;
            usart.ShowCurveTab();
            await Task.Delay(80);

            var pause = ScopeControl<Button>(usart.Curves, "UsartPause");
            var record = ScopeControl<Button>(usart.Curves, "UsartRecord");
            var toolbar = (FlowLayoutPanel)pause.Parent;
            // A cold start can leave the buttons at 96-DPI size with larger fonts.
            foreach (Control control in toolbar.Controls)
                if (control is Button) control.Size = new Size(80, 30);

            RefreshDisplayLayout();
            await Task.Delay(80);
            CheckUsartActionBounds(toolbar);
            usart.Curves.SetPaused(true);
            string idleRecordingText = record.Text;
            try
            {
                record.Text = "结束录波";
                ModuleCheck(pause.Text == "继续显示", "暂停后的按钮标题未更新");
                CheckUsartActionBounds(toolbar);
            }
            finally
            {
                record.Text = idleRecordingText;
                usart.Curves.SetPaused(false);
            }
            if (DeviceDpi == 144) SaveScreenshot(Path.Combine(output, "usart-actions-150pct.png"));
            report.AppendLine("PASS USART curve action captions and wrapping at " + DeviceDpi + " DPI");
            monitorTabs.SelectedIndex = 1;
        }

        void CheckUsartActionBounds(FlowLayoutPanel toolbar)
        {
            foreach (Control control in toolbar.Controls)
            {
                ModuleCheck(toolbar.ClientRectangle.Contains(control.Bounds),
                    "USART 曲线工具栏裁切了 " + control.Text + " " + control.Bounds + "/" + toolbar.ClientSize);
                var button = control as Button;
                if (button == null) continue;
                Size caption = TextRenderer.MeasureText(button.Text, button.Font, Size.Empty,
                    TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                ModuleCheck(button.Width >= DisplayLayout.Pixels(80, LayoutDpi) &&
                    button.Width > caption.Width && button.Height > caption.Height,
                    "USART 曲线按钮文字被裁切 " + button.Text + " " + button.Size + "/" + caption);
            }
        }

        async Task CheckScaleOptions(string output, StringBuilder report, Rectangle work)
        {
            ModuleCheck(ScalePercent == 0 && LayoutDpi == DeviceDpi, "默认应跟随 Windows");
            monitorTabs.SelectedIndex = 2;
            usart.ShowCurveTab();
            tabs.SelectedIndex = 0;
            Size = new Size(Math.Min(1920, work.Width), Math.Min(1040, work.Height));
            var pause = ScopeControl<Button>(usart.Curves, "UsartPause");
            var toolbar = (FlowLayoutPanel)pause.Parent;
            var saved = new SessionSettings();
            float normal = pause.Font.Size;
            for (int i = 1; i < ScaleOptions.Length; i++)
            {
                using (var menu = ChoiceMenu(displayScale, displayScale.Parent.Width))
                    menu.Items[i].PerformClick();
                await Task.Delay(100);
                int expected = ScaleOptions[i] * 96 / 100;
                ModuleCheck(LayoutDpi == expected && Math.Abs(pause.Font.Size / normal - expected / 96f) < .05,
                    "手动缩放字体与布局不一致 " + ScalePercent + " " + pause.Font.Size + "/" + normal);
                CheckUsartActionBounds(toolbar);
                var speedLabel = ((TableLayoutPanel)feedbackSpeed.Parent).GetControlFromPosition(0, 1);
                ModuleCheck(speedLabel.Width >= TextRenderer.MeasureText(speedLabel.Text, speedLabel.Font, Size.Empty,
                    TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width, "反馈转速单位被裁切");
                ModuleCheck(displayScale.Parent.Parent.ClientRectangle.Contains(displayScale.Parent.Bounds) &&
                    globalStop.Parent.ClientRectangle.Contains(globalStop.Bounds), "缩放选项或停止按钮超出范围");
                if (ScalePercent == 150)
                {
                    var view = usart.Curves;
                    var window = view.BindChannel(PhaseCurrentHost.ScopeChannel.Reference(0), null, new Point(16, 16));
                    var initial = window.Bounds;
                    CaptureSession(saved);
                    using (var reopened = new MainForm(true))
                    {
                        reopened.ShowInTaskbar = false;
                        reopened.Opacity = 0;
                        reopened.RestoreSession(saved);
                        reopened.Show();
                        await Task.Delay(150);
                        var actual = reopened.usart.Curves.Windows[0].Bounds;
                        ModuleCheck(reopened.ScalePercent == 150 && Math.Abs(initial.Width - actual.Width) <= 2 &&
                            Math.Abs(initial.Height - actual.Height) <= 2 && Math.Abs(initial.Left - actual.Left) <= 2 &&
                            Math.Abs(initial.Top - actual.Top) <= 2, "重开后图窗重复缩放 " + initial + " -> " + actual);
                        reopened.Close();
                        await WaitFor(delegate { return reopened.IsDisposed; }, "缩放验证窗口未关闭");
                    }
                    SaveScreenshot(Path.Combine(output, "manual-150.png"));
                }
            }
            RestoreScale(saved);
            ModuleCheck(ScalePercent == 150, "未恢复手动缩放");
            SimulateDpiTransition(120, Bounds);
            await Task.Delay(150);
            ModuleCheck(DeviceDpi == 120 && LayoutDpi == 144 && Math.Abs(pause.Font.Size / normal - 1.5) < .08,
                "跨屏后手动缩放被系统覆盖 " + pause.Font.Size);
            CheckUsartActionBounds(toolbar);
            displayScale.SelectedIndex = 1;
            await Task.Delay(100);
            ModuleCheck(LayoutDpi == 96 && Math.Abs(pause.Font.Size - normal) < .1, "系统 125% 时无法固定为 100%");
            CheckUsartActionBounds(toolbar);
            RestoreScale(new SessionSettings());
            await Task.Delay(100);
            ModuleCheck(LayoutDpi == 120 && scaleCaption.Text.Contains("125%"), "旧设置未恢复跟随 Windows");
            SimulateDpiTransition(96, Bounds);
            await Task.Delay(150);
            ModuleCheck(LayoutDpi == 96 && Math.Abs(pause.Font.Size - normal) < .1, "切回自动后字体未还原");
            CheckUsartActionBounds(toolbar);
            SaveScreenshot(Path.Combine(output, "auto-restored.png"));
            report.AppendLine("PASS manual 100/125/150/175/200%, saved choice and reopened plot bounds, fixed zoom across monitors and Windows auto restore");
        }

        internal async Task RunDisplayUiSmoke(string output)
        {
            var report = new StringBuilder();
            ModuleCheck(AreDpiAwarenessContextsEqual(GetWindowDpiAwarenessContext(Handle), new IntPtr(-4)), "Windows 未启用 PerMonitorV2");
            report.AppendLine("PASS PerMonitorV2 window context");
            var source = ScopeControl<ComboBox>(usart.ConnectionBar, "DataSource");
            var canBar = ScopeControl<Control>(this, "CanConnectionBar");
            var work = Screen.FromHandle(Handle).WorkingArea;
            Location = work.Location;
            foreach (Size size in new[] { new Size(1440, 930), new Size(1280, 680), new Size(1000, 590), new Size(800, 490) })
            {
                Size = size;
                for (int sourceIndex = 0; sourceIndex <= 2; sourceIndex++)
                {
                    SelectForSmoke(source, sourceIndex);
                    await Task.Delay(120);
                    ModuleCheck(ClientRectangle.Contains(RectangleToClient(globalStop.RectangleToScreen(globalStop.ClientRectangle))),
                        "停止按钮越过窗口边界 " + size);
                    CheckFieldBounds(canBar, report);
                    CheckFieldBounds(usart.ConnectionBar, report);
                }
                tabs.SelectedIndex = 1;
                monitorTabs.SelectedIndex = 1;
                await Task.Delay(80);
                CheckFieldBounds(canAutoLog.Parent, report);
                if (workspace.Panel1.VerticalScroll.Visible)
                {
                    workspace.Panel1.AutoScrollPosition = new Point(0, leftContent.Height);
                    ModuleCheck(workspace.Panel1.RectangleToScreen(workspace.Panel1.ClientRectangle).Contains(copy.RectangleToScreen(copy.ClientRectangle)),
                        "无法在窄窗滚动到预览复制按钮 " + size);
                    workspace.Panel1.AutoScrollPosition = Point.Empty;
                }
                SaveScreenshot(Path.Combine(output, "window-" + size.Width + "x" + size.Height + ".png"));
                report.AppendLine("PASS window " + size);
            }
            SelectForSmoke(source, 0);
            foreach (int dpi in new[] { 120, 144, 192, 96 })
            {
                Rectangle bounds = new Rectangle(work.Left, work.Top, Math.Min(work.Width, DisplayLayout.Pixels(1080, dpi)),
                    Math.Min(work.Height, DisplayLayout.Pixels(670, dpi)));
                SimulateDpiTransition(dpi, bounds);
                await Task.Delay(150);
                ModuleCheck(DeviceDpi == dpi, "模拟 DPI 切换未到达 WinForms " + dpi + "，当前 " + DeviceDpi);
                ModuleCheck(work.Contains(Bounds), "模拟 DPI 切换后窗口超出工作区 " + dpi);
                ModuleCheck(ClientRectangle.Contains(RectangleToClient(globalStop.RectangleToScreen(globalStop.ClientRectangle))),
                    "模拟 DPI 切换后停止按钮越过窗口边界 " + dpi);
                ModuleCheck(workspace.SplitterDistance >= workspace.Panel1MinSize &&
                    workspace.Width - workspace.SplitterWidth - workspace.SplitterDistance >= workspace.Panel2MinSize, "DPI 切换后分栏无效 " + dpi);
                if (dpi == 144 && work.Width >= 1550)
                {
                    await CheckWideDisplayText(output, report);
                    tabs.SelectedIndex = 1;
                    monitorTabs.SelectedIndex = 1;
                }
                await CheckUsartCurveActions(output, report);
                var smallerArea = new Rectangle(work.Location, new Size(Math.Min(work.Width, 1280), Math.Min(work.Height, 720)));
                FitToWorkingArea(smallerArea);
                await Task.Delay(100);
                ModuleCheck(smallerArea.Contains(Bounds), "缩小后的工作区无法完整容纳窗口 " + dpi);
                ModuleCheck(ClientRectangle.Contains(RectangleToClient(globalStop.RectangleToScreen(globalStop.ClientRectangle))),
                    "高 DPI 小工作区停止按钮超出窗口 " + dpi);
                CheckFieldBounds(canBar, report);
                CheckFieldBounds(usart.ConnectionBar, report);
                SelectForSmoke(source, 1);
                await Task.Delay(100);
                CheckFieldBounds(usart.ConnectionBar, report);
                ModuleCheck(workspace.Height > DisplayLayout.Pixels(90, dpi), "连接栏挤占了工作区 " + dpi);
                if (dpi == 192)
                {
                    ModuleCheck(ScopeControl<Button>(canAutoLog.Parent, "CompactLogOptions").Visible &&
                        logGrid.ClientSize.Height > logGrid.ColumnHeadersHeight, "紧凑日志页没有保留表格区域");
                    ModuleCheck(logGrid.Columns[1].Width >= DisplayLayout.Pixels(44, dpi) &&
                        logGrid.Columns[3].Width >= DisplayLayout.Pixels(40, dpi), "高 DPI 日志列未调整宽度");
                    SaveScreenshot(Path.Combine(output, "simulated-200pct-1280x720.png"));
                }
                SelectForSmoke(source, 0);
                report.AppendLine("PASS synthetic WM_DPICHANGED at " + dpi + " DPI in desktop " + smallerArea + " with window " + Bounds);
            }
            await CheckScaleOptions(output, report, work);
            File.WriteAllText(Path.Combine(output, "display-ui-smoke.txt"), report.ToString());
        }
    }
}
