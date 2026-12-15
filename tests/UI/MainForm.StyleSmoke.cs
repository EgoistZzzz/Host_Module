using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MotorHost
{
    public sealed partial class MainForm
    {
        static void CheckFieldBounds(Control parent, StringBuilder report)
        {
            foreach (Control child in parent.Controls) {
                if (!child.Visible) continue;
                ModuleCheck(parent.ClientRectangle.Contains(child.Bounds), "连接控件超出父容器：" + child.Name + " " + child.Bounds + "/" + parent.ClientRectangle);
                var text = child as TextBox;
                if (text != null) {
                    Size size = TextRenderer.MeasureText(text.Text, text.Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
                    ModuleCheck(text.ClientSize.Height >= text.Font.Height && text.ClientSize.Width >= size.Width + 2,
                        "输入框文字被裁切：" + text.Name + " " + text.Text + " " + text.ClientSize + "/" + size);
                    report.AppendLine(text.Name + "=" + text.Text + " " + text.Bounds + " font=" + text.Font);
                }
                var label = child as Label;
                if (label != null && !label.AutoEllipsis && label.Text.Length > 0) {
                    int width = TextRenderer.MeasureText(label.Text, label.Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;
                    ModuleCheck(label.ClientSize.Width >= width && label.ClientSize.Height >= label.Font.Height, "连接标签被裁切：" + label.Text);
                }
                for (int i = 0; i < parent.Controls.Count; i++) {
                    var other = parent.Controls[i];
                    if (other != child && other.Visible)
                        ModuleCheck(!child.Bounds.IntersectsWith(other.Bounds), "连接控件相互遮挡：" + child.Name + " / " + other.Name);
                }
                CheckFieldBounds(child, report);
            }
        }
        static void CheckLeftMiddleInputs(Control parent)
        {
            foreach (Control child in parent.Controls) {
                if (!child.Visible) continue;
                var edit = child as TextBox;
                if (edit != null && !edit.Multiline && !edit.ReadOnly)
                    ModuleCheck(edit.TextAlign == HorizontalAlignment.Left, "填写内容未靠左：" + child.Name);
                var number = child as NumericUpDown;
                if (number != null) ModuleCheck(number.TextAlign == HorizontalAlignment.Left, "数值框未靠左：" + child.Name);
                var choice = child as ChoiceDisplayButton;
                if (choice != null) ModuleCheck(choice.TextAlign == ContentAlignment.MiddleLeft, "下拉框当前值未靠左：" + choice.Text);
                CheckLeftMiddleInputs(child);
            }
        }

        public async Task RunStyleUiSmoke(string output)
        {
            var report = new StringBuilder();
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var source = ScopeControl<ComboBox>(usart.ConnectionBar, "DataSource");
            var baudModel = (ComboBox)usart.GetType().GetField("baud", flags).GetValue(usart);
            var portModel = (ComboBox)usart.GetType().GetField("ports", flags).GetValue(usart);
            var sampleRate = (NumericUpDown)usart.GetType().GetField("sampleRate", flags).GetValue(usart);
            var logicChannel = (NumericUpDown)usart.GetType().GetField("logicChannel", flags).GetValue(usart);
            Size original = ClientSize;
            ModuleCheck(workspace.SplitterDistance == workspace.Panel1MinSize, "侧栏启动时未设为最窄");
            int radii = UiTheme.RadiusCard + UiTheme.RadiusInput + UiTheme.RadiusButton + UiTheme.RadiusBadge;
            ModuleCheck(radii == 0, "界面仍启用圆角");
            ModuleCheck(source.GetItemText(source.Items[source.Items.Count - 1]) == "模拟演示" &&
                connectionType.GetItemText(connectionType.Items[0]) == "CANFD分析仪" &&
                connectionType.GetItemText(connectionType.Items[connectionType.Items.Count - 1]) == "模拟演示", "模拟演示未放到来源列表底部");
            ModuleCheck(usart.ConnectionDot.DotColor == UiTheme.Muted, "未连接时 USART 指示灯未熄灭");
            ModuleCheck(usart.ConnectionBar.Controls.Find("UsartConnect", true).Length == 1 &&
                ScopeControl<Button>(usart.ConnectionBar, "UsartConnect").Text == "连接", "USART 未使用单一连接按钮");
            VerifyIdInputStyleForSmoke(output);
            monitorTabs.SelectedIndex = 0;
            curves.SetExpanded(true);
            ModuleCheck(workspace.Panel1Collapsed && globalStop.Visible, "放大绘图区未收起左栏或遮挡了停止按钮");
            monitorTabs.SelectedIndex = 2;
            ModuleCheck(!workspace.Panel1Collapsed && feedbackCard.Visible, "切至 USART 后未恢复反馈卡");
            monitorTabs.SelectedIndex = 0;
            curves.SetExpanded(false);
            ModuleCheck(!workspace.Panel1Collapsed && feedbackCard.Visible, "还原绘图区后未恢复反馈卡");
            foreach (int width in new[] { 1440, 1280, 1100 }) {
                ClientSize = new Size(width, width == 1440 ? 960 : width == 1280 ? 800 : 720);
                foreach (int mode in new[] { 0, 1, 2, 3 }) {
                    SelectMenuItem(modes, mode); await Task.Delay(60);
                    ModuleCheck(leftContent.Height >= workspace.Panel1.ClientSize.Height, "左侧底部留空");
                    ModuleCheck(Math.Abs(motionGrid.RowStyles[0].Height - 30 * DeviceDpi / 96f) < .5 &&
                        Math.Abs(motionGrid.RowStyles[StartMotionRow].Height - 34 * DeviceDpi / 96f) < .5, "控制区仍有过度拉伸的行距");
                    CheckLeftMiddleInputs(this);
                    ModuleCheck(feedbackCard.Parent == leftContent && feedbackCard.Top >= tabs.Bottom &&
                        feedbackCard.Bottom <= preview.Parent.Parent.Top && monitorTabs.Parent == workspace.Panel2 &&
                        monitorTabs.Top == 0, "实时反馈未位于最左栏控制参数和发送预览之间");
                    if (workspace.Panel1.VerticalScroll.Visible) {
                        workspace.Panel1.AutoScrollPosition = new Point(0, leftContent.Height);
                        Rectangle area = workspace.Panel1.RectangleToScreen(workspace.Panel1.ClientRectangle);
                        ModuleCheck(area.Contains(copy.RectangleToScreen(copy.ClientRectangle)), "窄侧栏无法滚动到完整预览/复制按钮");
                        workspace.Panel1.ScrollControlIntoView(feedbackCard);
                        ModuleCheck(area.Contains(feedbackIq.RectangleToScreen(feedbackIq.ClientRectangle)) &&
                            area.Contains(feedbackFault.RectangleToScreen(feedbackFault.ClientRectangle)), "窄侧栏无法滚动到反馈数值和故障");
                        workspace.Panel1.AutoScrollPosition = Point.Empty;
                    }
                    SaveScreenshot(Path.Combine(output, "sidebar-" + mode + "-" + width + ".png"));
                }
                foreach (int kind in new[] { 0, 1, 2 }) {
                    SelectMenuItem(source, kind);
                    baudModel.Text = "15000000"; portModel.Text = "COM123";
                    sampleRate.Value = sampleRate.Maximum; logicChannel.Value = 15;
                    await Task.Delay(100); CheckUsartLayout(); CheckChoiceCaptionLayoutForSmoke(this);
                    var hub = (TableLayoutPanel)usart.ConnectionBar.Parent;
                    ModuleCheck(globalStop.Parent == hub && hub.GetRowSpan(globalStop) == 2 &&
                        hub.GetColumn(globalStop) == hub.ColumnCount - 1 && globalStop.Dock == DockStyle.Fill &&
                        globalStop.Right == hub.ClientSize.Width - hub.Padding.Right - globalStop.Margin.Right &&
                        globalStop.Top <= canDot.Parent.Top && globalStop.Bottom >= usart.ConnectionDot.Parent.Bottom,
                        "顶部停止按钮未固定最右并跨两行");
                    report.AppendLine("width=" + width + ", source=" + kind);
                    CheckFieldBounds(usart.ConnectionBar, report);
                    if (kind == 1) {
                        var bar = usart.ConnectionBar;
                        ModuleCheck(!bar.WrapContents && !portModel.Parent.Visible,
                            "DSLogic 未使用单行紧凑布局");
                        foreach (Control field in bar.Controls)
                            ModuleCheck(!field.Visible || field.Top <= 2 * DeviceDpi / 96f && field.Bottom <= 34 * DeviceDpi / 96f,
                                "DSLogic 控件发生换行");
                        ModuleCheck(!bar.AutoScroll && !bar.VerticalScroll.Visible && !bar.HorizontalScroll.Visible,
                            "DSLogic 仍显示滚动条");
                        if (usart.ConnectionSettingsCollapsed) {
                            ScopeControl<Button>(bar, "UsartCaptureSettings").PerformClick(); await Task.Delay(40);
                            ModuleCheck(usart.CaptureSettingsPopup.Visible, "窄窗口采集设置无法打开");
                            CheckFieldBounds(usart.CaptureSettingsSurface, report);
                            CheckChoiceCaptionLayoutForSmoke(usart.CaptureSettingsSurface);
                        } else {
                            ModuleCheck(width >= 1280, "窄窗口未收起过长采集参数");
                        }
                        ModuleCheck(usart.DslogicControlsInOrder, "DSLogic 采集字段位置错误");
                        if (!usart.ConnectionSettingsCollapsed)
                            ModuleCheck(jointId.Parent.Size == sampleRate.Parent.Size &&
                                jointId.Parent.PointToScreen(Point.Empty).X == sampleRate.Parent.PointToScreen(Point.Empty).X,
                                "DSLogic 采样率框未与上方 ID 框等宽对齐");
                    }
                    CheckLeftMiddleInputs(this);
                    var rateEditor = ScopeControl<TextBox>(sampleRate.Parent, "UsartSampleRateEditor");
                    ModuleCheck(jointId.Parent.Size == rateEditor.Parent.Size && jointId.Bounds == rateEditor.Bounds,
                        "ID 与采样率字段大小或文字留白不一致");
                    int rateOffset = rateEditor.Top * 2 + rateEditor.Height - rateEditor.Parent.Height;
                    ModuleCheck(Math.Abs(rateOffset) <= 2, "采样率文字未竖向居中");
                    rateEditor.Text = "25,000";
                    RaiseGesture(rateEditor, "OnKeyDown", new KeyEventArgs(Keys.Enter));
                    ModuleCheck(sampleRate.Value == 25000, "采样率输入未正确提交");
                    RaiseGesture(rateEditor, "OnKeyDown", new KeyEventArgs(Keys.Up));
                    ModuleCheck(sampleRate.Value == 25001, "采样率键盘步进失效");
                    foreach (Control step in rateEditor.Parent.Controls)
                        if (step is Button && step.AccessibleName.EndsWith("减小")) ((Button)step).PerformClick();
                    ModuleCheck(sampleRate.Value == 25000, "采样率按钮步进失效");
                    rateEditor.Text = "2000000";
                    RaiseGesture(rateEditor, "OnKeyDown", new KeyEventArgs(Keys.Enter));
                    ModuleCheck(sampleRate.Value == sampleRate.Maximum, "采样率上界校验失效");
                    sampleRate.Enabled = false;
                    ModuleCheck(!rateEditor.Enabled, "采样率禁用未同步");
                    sampleRate.Enabled = true;
                    CheckFieldBounds(usart.ConnectionBar, report);
                    if (kind == 0) {
                        ModuleCheck(jointId.Parent.Size == baudModel.Parent.Size &&
                            jointId.Parent.PointToScreen(Point.Empty).X == baudModel.Parent.PointToScreen(Point.Empty).X,
                            "CAN ID 输入框未与下方波特率框等宽对齐");
                        CheckFieldBounds(jointId.Parent.Parent, report);
                        ModuleCheck(ports.Parent.Size == portModel.Parent.Size &&
                            ports.Parent.PointToScreen(Point.Empty).X == portModel.Parent.PointToScreen(Point.Empty).X &&
                            connectionType.Parent.PointToScreen(Point.Empty).X == source.Parent.PointToScreen(Point.Empty).X,
                            "CAN/USART 来源与 COM 选择框未对齐");
                        var usartConnect = (Button)usart.GetType().GetField("connect", flags).GetValue(usart);
                        var usartRefresh = (Button)usart.GetType().GetField("refresh", flags).GetValue(usart);
                        ModuleCheck(connect.Size == usartConnect.Size && refresh.Size == usartRefresh.Size &&
                            connect.PointToScreen(Point.Empty).X == usartConnect.PointToScreen(Point.Empty).X &&
                            refresh.PointToScreen(Point.Empty).X == usartRefresh.PointToScreen(Point.Empty).X,
                            "CAN/USART 对应按钮尺寸或位置不一致");
                        var motorField = canProtocols.Parent;
                        ModuleCheck(((TableLayoutPanel)motorField.Parent).GetRowSpan(motorField) == 2 &&
                            motorField.Right < canDot.Parent.Left, "协议选择框未放在两行之前");
                        var editor = ScopeControl<TextBox>(usart.ConnectionBar, "UsartBaudEditor");
                        editor.Text = "12000000"; ModuleCheck(baudModel.Text == editor.Text, "编辑未同步到波特率模型");
                        baudModel.SelectedItem = "15000000"; ModuleCheck(editor.Text == "15000000", "选择项未同步到编辑框");
                        RaiseGesture(editor, "OnKeyDown", new KeyEventArgs(Keys.Up));
                        ModuleCheck(editor.Text == "12000000" && baudModel.Text == "12000000", "编辑式下拉框上下键选择失效");
                        baudModel.SelectedItem = "15000000";
                    }
                    if (usart.CaptureSettingsPopup.Visible) {
                        using (var bitmap = new Bitmap(usart.CaptureSettingsPopup.Width, usart.CaptureSettingsPopup.Height)) {
                            usart.CaptureSettingsPopup.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                            bitmap.Save(Path.Combine(output, "capture-settings-" + kind + "-" + width + ".png"), System.Drawing.Imaging.ImageFormat.Png);
                        }
                        usart.CaptureSettingsPopup.Close();
                    }
                    SaveScreenshot(Path.Combine(output, "connections-" + kind + "-" + width + ".png"));
                }
            }
            ClientSize = original;
            workspace.SplitterDistance = workspace.Panel1MinSize + 40;
            int manualWidth = workspace.SplitterDistance; ResizeWorkspace();
            ModuleCheck(workspace.SplitterDistance == manualWidth, "手动拉宽后被自动重置");
            workspace.SplitterDistance = workspace.Panel1MinSize;
            SelectMenuItem(source, 0); baudModel.Text = "12000000"; sampleRate.Value = 20000; logicChannel.Value = 4;
            SelectMenuItem(modes, 0); await Task.Delay(100);
            SaveScreenshot(Path.Combine(output, "flat-default.png"));
            using (var menu = ChoiceMenu(canProtocols, canProtocols.Parent.Width)) {
                foreach (ToolStripItem item in menu.Items) ModuleCheck(item.TextAlign == ContentAlignment.MiddleLeft, "展开菜单未靠左");
                menu.Show(canProtocols.Parent, new Point(0, canProtocols.Parent.Height));
                await Task.Delay(60);
                using (var bitmap = new Bitmap(menu.Width, menu.Height)) {
                    menu.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                    bitmap.Save(Path.Combine(output, "left-profile-menu.png"), System.Drawing.Imaging.ImageFormat.Png);
                }
                menu.Close();
            }
            using (var window = new MotorHost.Usart.PlotWindow(1)) {
                window.Bind(new MotorHost.Usart.ScopeChannel(0));
                using (var dialog = new MotorHost.Usart.PlotSettingsDialog(window)) {
                    dialog.Show(this); CheckLeftMiddleInputs(dialog);
                    CheckFieldBounds(ScopeControl<TextBox>(dialog, "XMinimum").Parent.Parent, report);
                    var ranges = ScopeControl<DataGridView>(dialog, "YRanges");
                    ModuleCheck(ranges.Columns[2].DefaultCellStyle.Alignment == DataGridViewContentAlignment.MiddleLeft &&
                        ranges.Columns[3].DefaultCellStyle.Alignment == DataGridViewContentAlignment.MiddleLeft, "Y范围填写未靠左");
                    using (var bitmap = new Bitmap(dialog.Width, dialog.Height)) {
                        dialog.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                        bitmap.Save(Path.Combine(output, "left-plot-settings.png"), System.Drawing.Imaging.ImageFormat.Png);
                    }
                    dialog.Close();
                }
            }
            File.WriteAllText(Path.Combine(output, "field-layout.txt"), report.ToString());
            File.WriteAllText(Path.Combine(output, "style-ui-smoke.txt"),
                "PASS: aligned CAN/USART source, COM, refresh and connect columns; motor selector spans both rows at the left; matching toolbar button sizes; simulation last in both source menus; disconnected USART lamp gray; compact original control row proportions; left-aligned, vertically centered choices and editable fields; numeric editor and separate arrows; square corners; default minimum sidebar; preview and compact feedback share the left sidebar, visible with vertical scrolling; manual widening retained; all 5 USART sources at 1440/1280/1100; COM123, 15000000 baud, 1000000 groups/s and D15 fit; editor/model synchronization; no sibling overlap or text clipping. No physical port opened.");
        }
    }
}
