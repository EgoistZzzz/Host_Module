using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Ports;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MotorHost
{
    public sealed partial class MainForm
    {
        public void SaveScreenshot(string filename)
        {
            using (var bitmap = new Bitmap(Width, Height))
            { DrawToBitmap(bitmap, new Rectangle(0, 0, Width, Height)); bitmap.Save(filename, System.Drawing.Imaging.ImageFormat.Png); }
        }
        static void PressEnterForSmoke(TextBox input)
        {
            Message message = Message.Create(input.Handle, 0x0100, (IntPtr)Keys.Enter, IntPtr.Zero);
            if (!input.PreProcessMessage(ref message)) throw new Exception("输入框的回车消息未被处理：" +
                input.GetType().Name + " / enabled=" + input.Enabled + " / visible=" + input.Visible + " / modifiers=" + Control.ModifierKeys);
        }
        void WheelForSmoke(FeedbackPlot plot, PlotZoomRegion region, int delta)
        {
            float scale = plot.DeviceDpi / 96f;
            Point local = region == PlotZoomRegion.XAxis ? new Point(plot.Width / 2, plot.Height - (int)(10 * scale)) :
                region == PlotZoomRegion.YAxis ? new Point((int)(35 * scale), plot.Height / 2) : new Point(plot.Width / 2, plot.Height / 2);
            Point screen = plot.PointToScreen(local);
            target.Focus();
            bool hadFocus = target.Focused; Control activeBefore = ActiveControl;
            Message message = Message.Create(target.Handle, 0x020A, (IntPtr)(delta << 16),
                (IntPtr)unchecked((int)(((uint)(ushort)screen.Y << 16) | (ushort)screen.X)));
            if (!curves.PreFilterMessage(ref message)) throw new Exception("鼠标所在轴的滚轮消息未被处理：" + region +
                "; hit=" + plot.HitTest(local) + "; formFocus=" + ContainsFocus + "; inputFocus=" + target.Focused +
                "; visible=" + plot.Visible + "; size=" + plot.Size + "; point=" + screen + "; curve=" + curves.RectangleToScreen(curves.ClientRectangle));
            if (target.Focused != hadFocus || ActiveControl != activeBefore) throw new Exception("缩放曲线改变了参考输入框焦点");
        }
        static void DragForSmoke(FeedbackPlot plot, PlotZoomRegion region, int dx, int dy)
        {
            float scale = plot.DeviceDpi / 96f;
            Point start = region == PlotZoomRegion.XAxis ? new Point(plot.Width / 2, plot.Height - (int)(10 * scale)) :
                region == PlotZoomRegion.YAxis ? new Point((int)(35 * scale), plot.Height / 2) : new Point(plot.Width / 2, plot.Height / 2);
            if (plot.HitTest(start) != region || !plot.BeginPan(start)) throw new Exception("左键拖动未命中指定坐标区");
            if (!plot.PanTo(new Point(start.X + dx, start.Y + dy))) throw new Exception("拖动未更新坐标范围");
            plot.EndPan();
            if (plot.IsPanning || plot.Capture) throw new Exception("松开左键后仍在捕获拖动");
        }
        static void ClickPointForSmoke(FeedbackPlot plot, Point point, int dragX)
        {
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            typeof(FeedbackPlot).GetMethod("OnMouseDown", flags).Invoke(plot, new object[] { new MouseEventArgs(MouseButtons.Left, 1, point.X, point.Y, 0) });
            if (dragX != 0)
                typeof(FeedbackPlot).GetMethod("OnMouseMove", flags).Invoke(plot, new object[] { new MouseEventArgs(MouseButtons.Left, 0, point.X + dragX, point.Y, 0) });
            typeof(FeedbackPlot).GetMethod("OnMouseUp", flags).Invoke(plot, new object[] { new MouseEventArgs(MouseButtons.Left, 1, point.X + dragX, point.Y, 0) });
            if (plot.Capture || plot.IsPanning) throw new Exception("数据点操作未释放鼠标捕获");
        }
        void DoubleClickAxisForSmoke(FeedbackPlot plot, PlotZoomRegion region)
        {
            float scale = plot.DeviceDpi / 96f;
            Point point = region == PlotZoomRegion.XAxis ? new Point(plot.Width / 2, plot.Height - (int)(10 * scale)) :
                region == PlotZoomRegion.YAxis ? new Point((int)(35 * scale), plot.Height / 2) : new Point(plot.Width / 2, plot.Height / 2);
            if (plot.HitTest(point) != region) throw new Exception("双击未命中指定坐标区");
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            bool hadFocus = target.Focused; Control activeBefore = ActiveControl;
            ClickPointForSmoke(plot, point, 0);
            var args = new object[] { new MouseEventArgs(MouseButtons.Left, 2, point.X, point.Y, 0) };
            typeof(FeedbackPlot).GetMethod("OnMouseDown", flags).Invoke(plot, args);
            typeof(FeedbackPlot).GetMethod("OnMouseDoubleClick", flags).Invoke(plot, args);
            typeof(FeedbackPlot).GetMethod("OnMouseUp", flags).Invoke(plot, args);
            if (plot.Capture || plot.IsPanning || target.Focused != hadFocus || ActiveControl != activeBefore)
                throw new Exception("双击轴后捕获未释放或改变了输入焦点");
        }
        void VerifyPlotDetailsForSmoke(string outputDirectory)
        {
            FeedbackPlot angle = curves.GetPlot(0), speed = curves.GetPlot(1), iq = curves.GetPlot(2);
            curves.SetPaused(true);
            if (angle.VisibleMarkerCount != 0) throw new Exception("稠密总览显示了重叠采样点");
            for (int i = 0; i < 24; i++) WheelForSmoke(angle, PlotZoomRegion.XAxis, 120);
            int visible = 0;
            foreach (FeedbackSample sample in angle.Samples)
                if (sample.Seconds >= angle.StartSeconds && sample.Seconds <= angle.EndSeconds) visible++;
            if (visible < 2 || angle.VisibleMarkerCount != visible || speed.VisibleMarkerCount != 0)
                throw new Exception("细节放大后未显示全部实际采样点或错误地影响了其他图");
            curves.SyncXAxes = true;
            foreach (FeedbackPlot plot in new FeedbackPlot[] { angle, speed, iq })
            {
                plot.View.Y = plot.AutomaticYRange();
                if (plot.VisibleMarkerCount < 2) throw new Exception("分图细节采样点不可见");
            }
            curves.SaveImage(Path.Combine(outputDirectory, "detail-sample-markers.png"));
            SaveScreenshot(Path.Combine(outputDirectory, "detail-sample-markers-expanded.png"));
            Size detailSize = ClientSize; ClientSize = new Size(1100, 700); CheckLayout(false);
            SaveScreenshot(Path.Combine(outputDirectory, "detail-sample-markers-small.png")); ClientSize = detailSize;
            PlotAxisRange x = angle.View.X, otherY = speed.View.Y;
            PlotAxisRange expectedY = angle.AutomaticYRange(); angle.View.Y = new PlotAxisRange(-.001, .001);
            DoubleClickAxisForSmoke(angle, PlotZoomRegion.YAxis);
            if (angle.View.Y.Minimum != expectedY.Minimum || angle.View.Y.Maximum != expectedY.Maximum ||
                angle.View.X.Minimum != x.Minimum || angle.View.X.Maximum != x.Maximum || speed.View.Y.Minimum != otherY.Minimum ||
                speed.View.Y.Maximum != otherY.Maximum || !angle.View.AutoY || angle.View.AutoX)
                throw new Exception("双击 Y 轴未单独恢复自动缩放");
            curves.SyncXAxes = false;
            PlotAxisRange y = angle.View.Y, otherX = speed.View.X;
            DoubleClickAxisForSmoke(angle, PlotZoomRegion.XAxis);
            double latest = angle.Samples[angle.Samples.Length - 1].Seconds;
            if (angle.EndSeconds != latest || angle.View.X.Span != curves.WindowSeconds || !angle.View.AutoX || !angle.View.AutoY ||
                speed.StartSeconds != otherX.Minimum || speed.EndSeconds != otherX.Maximum)
                throw new Exception("双击 X 轴未独立恢复自动时间窗口");
            if (angle.VisibleMarkerCount != 0) throw new Exception("恢复总览后仍显示密集点标记");
            curves.SyncXAxes = true; WheelForSmoke(angle, PlotZoomRegion.XAxis, 120);
            DoubleClickAxisForSmoke(angle, PlotZoomRegion.XAxis);
            if (speed.StartSeconds != angle.StartSeconds || iq.EndSeconds != angle.EndSeconds || speed.View.Y.Minimum != otherY.Minimum)
                throw new Exception("双击 X 轴未遵循同步设置");
            DoubleClickAxisForSmoke(angle, PlotZoomRegion.PlotArea);
            if (curves.ManualScaling || !angle.View.AutoX || !angle.View.AutoY || !speed.View.AutoX || !speed.View.AutoY || !iq.View.AutoY)
                throw new Exception("双击绘图区未恢复全部坐标轴自动缩放");
            curves.SetManualScaling(true); curves.SyncXAxes = false; curves.FitAxes(); curves.SetPaused(false);
        }
        void CheckLayout(bool requireFullFrame)
        {
            monitorTabs.SelectedIndex = 1;
            if (Text != "电机调试上位机 · CAN / USART" || modes.Items.Count != 4 || settings.Items.Count != ProtocolSettings.Length || tabs.TabPages.Count != 4 || tabs.TabPages[3].Text != "扭矩仪" ||
                monitorTabs.TabPages.Count != 3 || monitorTabs.TabPages[2].Text != "USART 数据")
                throw new Exception("标题或可用功能列表错误");
            if (workspace.SplitterDistance > workspace.Width * .30) throw new Exception("左侧比例过大");
            foreach (Control control in new Control[] { logGrid, globalStop })
            {
                Point location = PointToClient(control.PointToScreen(Point.Empty));
                if (location.X < 0 || location.Y < 0 || location.X + control.Width > ClientSize.Width || location.Y + control.Height > ClientSize.Height)
                    throw new Exception("日志或停止按钮超出窗口范围");
            }
            if (requireFullFrame && logGrid.Columns.GetColumnsWidth(DataGridViewElementStates.Visible) > logGrid.ClientSize.Width - SystemInformation.VerticalScrollBarWidth)
                throw new Exception("16 字节返回帧不能完整显示在一行");
            foreach (DataGridViewColumn column in logGrid.Columns) if (column.DefaultCellStyle.WrapMode == DataGridViewTriState.True)
                throw new Exception("通信日志发生换行");
            monitorTabs.SelectedIndex = 0;
            if (!curves.AllPlotsVisible) throw new Exception("曲线未全部同屏显示或存在滚动条");
            CheckPreviewLayoutForSmoke(false);
        }
        void CheckPreviewLayoutForSmoke(bool requireReachable)
        {
            if (!previewExpanded) SetPreviewExpanded(true);
            ResizeLeftPanels();
            CanFrame previewFrame = ReadCanSettings().FormatFrame(tabs.SelectedIndex == 1 ? ReadSetting().Frame() : ReadCommand().Frame(0));
            if (!preview.Text.EndsWith(SendPreview.CompleteLine(previewFrame)) ||
                !preview.Text.EndsWith(Protocol.Hex(previewFrame.Data, true))) throw new Exception("预览底部完整报文缺少字节或帧信息");
            Point last = preview.GetPositionFromCharIndex(Math.Max(0, preview.TextLength - 1));
            if (preview.ScrollBars != ScrollBars.None || last.Y < 0 || last.Y + preview.Font.Height > preview.ClientSize.Height)
                throw new Exception("发送预览文本被截断：mode=" + modes.SelectedIndex + "; window=" + ClientSize +
                    "; last=" + last + "; box=" + preview.ClientSize + "; lines=" + preview.GetLineFromCharIndex(preview.TextLength));
            int buttonPreferredHeight = copy.GetPreferredSize(new Size(copy.Width, 0)).Height;
            if (copy.Height < buttonPreferredHeight || preview.Bounds.Bottom + preview.Margin.Bottom > copy.Bounds.Top - copy.Margin.Top)
                throw new Exception("复制按钮文字高度不足或与预览重叠：actual=" + copy.Height + "; preferred=" + buttonPreferredHeight);
            if (requireReachable)
            {
                var panel = workspace.Panel1;
                Point originalScroll = panel.AutoScrollPosition;
                Control card = preview.Parent.Parent;
                Rectangle area = panel.RectangleToScreen(panel.ClientRectangle);
                panel.ScrollControlIntoView(card);
                try
                {
                    if (!area.Contains(card.RectangleToScreen(card.ClientRectangle)))
                        throw new Exception("无法滚动到完整发送预览：mode=" + modes.SelectedIndex + "; window=" + ClientSize +
                            "; preview=" + card.Bounds + "; available=" + area);
                }
                finally { panel.AutoScrollPosition = new Point(-originalScroll.X, -originalScroll.Y); }
            }
            if (tabs.SelectedIndex == 0)
            {
                Control card = tabs.SelectedTab.Controls[0]; Rectangle area = card.RectangleToScreen(card.ClientRectangle);
                foreach (Control control in new Control[] { target, start, stop, inputHint })
                    if (!area.Contains(control.RectangleToScreen(control.ClientRectangle))) throw new Exception("参数区压缩后控件被截断");
            }
            CheckChoiceCaptionLayoutForSmoke(this);
            foreach (FlatIdNumber input in new FlatIdNumber[] { jointId, newId })
            {
                if (!input.Visible) continue;
                var panel = input.Parent as IdInputPanel;
                int textWidth = TextRenderer.MeasureText("255", input.Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width;
                if (panel == null || input.BorderStyle != BorderStyle.None || input.ClientSize.Height < input.Font.Height ||
                    input.ClientSize.Width < textWidth + 3 || input.Right > panel.Increase.Left)
                    throw new Exception("ID 输入框字形被裁切或箭头重叠：input=" + input.ClientSize + "; font=" + input.Font.Height +
                        "; text=" + textWidth + "; inputRight=" + input.Right + "; arrowLeft=" + (panel == null ? -1 : panel.Increase.Left));
            }
        }
        static void CheckChoiceCaptionLayoutForSmoke(Control parent)
        {
            foreach (Control control in parent.Controls)
            {
                var button = control as ChoiceDisplayButton;
                if (button != null && button.Visible)
                {
                    int glyphHeight = TextRenderer.MeasureText(button.Text, button.Font, Size.Empty,
                        TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Height;
                    if (button.CaptionBounds.Height < glyphHeight || button.Height < button.PreferredSize.Height)
                        throw new Exception("下拉框文字高度不足：" + button.Text + "; text=" + glyphHeight +
                            "; caption=" + button.CaptionBounds + "; size=" + button.Size + "; preferred=" + button.PreferredSize);
                }
                CheckChoiceCaptionLayoutForSmoke(control);
            }
        }
        void VerifyCompactPreviewForSmoke(string outputDirectory)
        {
            Size original = ClientSize; int originalMode = modes.SelectedIndex;
            var evidence = new System.Text.StringBuilder();
            foreach (Size size in new Size[] { original, new Size(1280, 800), new Size(1100, 700) })
            {
                ClientSize = size;
                foreach (int mode in new int[] { 0, 1, 2 })
                {
                    SelectMenuItem(modes, mode); workspace.Panel1.AutoScrollPosition = Point.Empty;
                    SaveScreenshot(Path.Combine(outputDirectory, "preview-" + mode + "-" + size.Width + "x" + size.Height + ".png"));
                    CheckPreviewLayoutForSmoke(size.Height >= 900);
                    evidence.Append(size).Append(" mode=").Append(mode).Append(" top=").Append(leftContent.RowStyles[0].Height)
                        .Append(" total=").Append(leftContent.Height).Append(" preview=").Append(preview.Size)
                        .Append(" copy=").Append(copy.Size).Append(" preferred=").Append(copy.PreferredSize).AppendLine(" PASS");
                    SaveScreenshot(Path.Combine(outputDirectory, "preview-" + mode + "-" + size.Width + "x" + size.Height + ".png"));
                }
            }
            ClientSize = original; SelectMenuItem(modes, originalMode); workspace.Panel1.AutoScrollPosition = Point.Empty;
            File.WriteAllText(Path.Combine(outputDirectory, "preview-layout-check.txt"), evidence.ToString());
        }
        public async Task RunUiSmoke(string outputDirectory)
        {
            await Task.Delay(120);
            VerifyIdInputStyleForSmoke(outputDirectory);
            VerifyCompactPreviewForSmoke(outputDirectory);
            VerifyCanSettingsOfflineForSmoke(outputDirectory);
            PressEnterForSmoke(target); await Task.Delay(100);
            if (state != SessionState.Disconnected) throw new Exception("断开时回车触发了连接");
            if (feedbackPosition.Text != "— / —" || feedbackSpeed.Text != "— / —" || feedbackIq.Text != "— / —")
                throw new Exception("未发送时的反馈/参考显示错误");
            SelectMenuItem(connectionType, DemoAdapter); ConnectClick(); await WaitFor(delegate { return state == SessionState.Idle; }, "模拟连接失败");
            if (canNominal.Enabled || canData.Enabled || canSerial.Enabled || canBrs.Enabled || canDefaults.Enabled)
                throw new Exception("连接后 CAN 设置未锁定");
            PressEnterForSmoke(target); await Task.Delay(100);
            if (state != SessionState.Idle || lastSentMotion != null) throw new Exception("空闲时回车启动了运动");
            curves.WindowSeconds = 10;
            duration.Text = "0"; StartClick(); await WaitFor(delegate { return state == SessionState.Running && StatusCount >= 3; }, "速度模式未运行");
            await Task.Delay(1200); CheckLayout(true);
            monitorTabs.SelectedIndex = 1; SaveScreenshot(Path.Combine(outputDirectory, "log-header-alignment.png")); monitorTabs.SelectedIndex = 0;
            if (curves.VisiblePlotCount != 2 || curves.History.Count < 20) throw new Exception("速度/电流曲线没有采集反馈");
            target.Text = "-1"; ApplyClick(); await Task.Delay(100);
            target.Text = "-0.5"; await Task.Delay(350);
            if (lastSentMotion.Target != -1) throw new Exception("编辑速度后自动发送了新值");
            if (!feedbackSpeed.Text.EndsWith(" / -1")) throw new Exception("未发送的编辑值提前显示为速度参考");
            PressEnterForSmoke(target);
            if (lastSubmitted.Target != -.5f) throw new Exception("速度回车未立即提交新参考");
            await WaitFor(delegate { return lastSentMotion != null && lastSentMotion.Target == -.5f; }, "速度回车参考未发送");
            if (!feedbackPosition.Text.EndsWith(" / —") || !feedbackSpeed.Text.EndsWith(" / -0.5") || !feedbackIq.Text.EndsWith(" / ±1"))
                throw new Exception("速度模式的反馈/参考或 Iq 限幅显示错误");
            curves.SetManualScaling(true); int beforeZoomSamples = curves.History.Count;
            WheelForSmoke(curves.GetPlot(1), PlotZoomRegion.XAxis, 120);
            DragForSmoke(curves.GetPlot(1), PlotZoomRegion.PlotArea, 12, 4);
            await Task.Delay(120);
            if (state != SessionState.Running || lastSentMotion.Target != -.5f || curves.History.Count <= beforeZoomSamples)
                throw new Exception("手动缩放影响了采集或控制发送");
            curves.SetManualScaling(false);
            curves.SetPaused(true); int frozenCount = curves.DisplayCount, collected = curves.History.Count;
            await Task.Delay(350);
            if (curves.DisplayCount != frozenCount || curves.History.Count <= collected || state != SessionState.Running)
                throw new Exception("暂停显示影响了采集或电机运行");
            curves.SaveImage(Path.Combine(outputDirectory, "speed-paused.png"));
            curves.SetPaused(false);
            if (curves.DisplayCount <= frozenCount) throw new Exception("继续显示没有恢复实时数据");
            SaveScreenshot(Path.Combine(outputDirectory, "speed-mode.png"));
            curves.SaveCsv(Path.Combine(outputDirectory, "speed-feedback.csv")); curves.SaveImage(Path.Combine(outputDirectory, "speed-feedback.png"));
            RequestStop(); await WaitFor(delegate { return state == SessionState.Idle; }, "速度停止失败");
            if (curves.History.Count < 20) throw new Exception("停止丢失了曲线记录");
            SelectMenuItem(modes, 1);
            if (!feedbackSpeed.Text.EndsWith(" / —")) throw new Exception("切换模式后仍显示旧模式发送参考");
            target.Text = "-18"; speedLimit.Text = "5"; duration.Text = "0"; StartClick();
            await WaitFor(delegate { return state == SessionState.Running; }, "位置模式未运行"); await Task.Delay(160);
            if (curves.VisiblePlotCount != 3 || curves.History.Count == 0 || curves.History.At(0).Mode != 3)
                throw new Exception("位置模式曲线未切换或混入旧速度数据");
            double beforePosition = lastFeedback.Position; target.Text = "30"; ApplyClick();
            await WaitFor(delegate { return lastSentMotion != null && lastSentMotion.Target == 30 && lastFeedback.Position > beforePosition + .01; }, "位置模式手动应用未更新或未跟随");
            target.Text = "3"; target.Text = "12"; target.Text = "15";
            await Task.Delay(350);
            if (lastSentMotion.Target != 30) throw new Exception("位置未按回车就自动应用");
            PressEnterForSmoke(target);
            if (lastSubmitted.Target != 15) throw new Exception("位置回车未立即提交新参考");
            await WaitFor(delegate { return lastSentMotion.Target == 15; }, "位置回车参考未发送");
            target.Text = "-"; PressEnterForSmoke(target); await Task.Delay(120);
            if (lastSentMotion.Target != 15 || state != SessionState.Running) throw new Exception("无效输入改变了参考或停止运行");
            target.Text = "361"; PressEnterForSmoke(target); await Task.Delay(120);
            if (lastSentMotion.Target != 15 || state != SessionState.Running) throw new Exception("超范围角度通过回车发送");
            target.Text = "20"; target.Text = "-"; await Task.Delay(350);
            if (lastSentMotion.Target != 15) throw new Exception("无效输入没有取消旧的待更新目标");
            target.Text = "90"; usePosition.PerformClick(); await Task.Delay(400);
            if (lastSentMotion.Target != 15) throw new Exception("填入反馈角度触发了自动发送");
            target.Text = "-5"; speedLimit.Text = "2"; currentLimit.Text = "0.5";
            PressEnterForSmoke(target);
            await WaitFor(delegate { return lastSentMotion.Target == -5 && lastSentMotion.SpeedLimit == 2 && lastSentMotion.CurrentLimit == .5f; }, "位置目标或限幅未同时更新");
            speedLimit.Text = "1.5"; PressEnterForSmoke(speedLimit);
            await WaitFor(delegate { return lastSentMotion.SpeedLimit == 1.5f; }, "速度上限回车未应用");
            speedLimit.Text = "2"; PressEnterForSmoke(currentLimit);
            await WaitFor(delegate { return lastSentMotion.SpeedLimit == 2; }, "限幅输入框回车未应用整组参数");
            if (!feedbackPosition.Text.EndsWith(" / -5") || !feedbackSpeed.Text.EndsWith(" / ±2") || !feedbackIq.Text.EndsWith(" / ±0.5"))
                throw new Exception("位置模式的反馈/目标及发送限幅显示错误");
            await Task.Delay(160);
            string expectedError = ((double)lastSentMotion.Target - lastFeedback.Position).ToString("0.###", CultureInfo.InvariantCulture) + " °";
            if (positionError.Text != expectedError) throw new Exception("位置误差未跟随最新反馈刷新");
            SaveScreenshot(Path.Combine(outputDirectory, "position-mode.png"));
            curves.SaveCsv(Path.Combine(outputDirectory, "position-feedback.csv")); curves.SaveImage(Path.Combine(outputDirectory, "position-feedback.png"));
            Size runningSize = ClientSize;
            ClientSize = new Size(1280, 800); await Task.Delay(160); CheckLayout(true); SaveScreenshot(Path.Combine(outputDirectory, "position-compact.png"));
            ClientSize = new Size(1100, 700); await Task.Delay(160); CheckLayout(false); SaveScreenshot(Path.Combine(outputDirectory, "position-small.png"));
            ClientSize = runningSize;
            target.Text = "40";
            RequestStop(); await WaitFor(delegate { return state == SessionState.Idle; }, "位置停止失败");
            if (!feedbackPosition.Text.EndsWith(" / -5")) throw new Exception("停止后丢失最近发送参考");
            await Task.Delay(200); if (lastSentMotion.Target == 40) throw new Exception("停止后发送了未提交的位置");
            PressEnterForSmoke(target); await Task.Delay(100);
            if (state != SessionState.Idle || lastSentMotion.Target == 40) throw new Exception("停止后回车重新启动了运动");
            target.Text = "90"; int rowsBeforeCopy = logGrid.RowCount; usePosition.PerformClick();
            if (Math.Abs(ReadFloat(target, "角度") - lastFeedback.Position) > .00001 || state != SessionState.Idle || logGrid.RowCount != rowsBeforeCopy)
                throw new Exception("反馈角度复制未生效或产生了发送");
            SelectMenuItem(modes, 2); target.Text = "-0.5"; SelectMenuItem(frequencies, 3); StartClick();
            await WaitFor(delegate { return state == SessionState.Running && lastFeedback != null && lastFeedback.Mode == 5; }, "电流模式未运行");
            if (!feedbackIq.Text.EndsWith(" / -0.5")) throw new Exception("电流模式丢失有符号发送目标");
            target.Text = "0.25";
            PressEnterForSmoke(target);
            await WaitFor(delegate { return lastSentMotion.Target == .25f && lastFeedback.Iq == .25f; }, "电流回车参考未更新");
            if (!feedbackPosition.Text.EndsWith(" / —") || !feedbackSpeed.Text.EndsWith(" / —") || feedbackIq.Text != "0.25 / 0.25")
                throw new Exception("电流模式的反馈/参考显示错误");
            if (curves.VisiblePlotCount != 1 || curves.History.Count == 0 || curves.History.At(0).Mode != 5)
                throw new Exception("电流曲线未切换或混入旧位置数据");
            curves.WindowSeconds = 60; curves.RefreshPlots(); if (curves.DisplayEnd != 60) throw new Exception("60 秒时间窗口未生效");
            curves.WindowSeconds = 10;
            await Task.Delay(160); SaveScreenshot(Path.Combine(outputDirectory, "current-mode.png"));
            RequestStop(); await WaitFor(delegate { return state == SessionState.Idle; }, "电流停止失败");
            int historyBeforeQuery = curves.History.Count;
            tabs.SelectedIndex = 1; SelectMenuItem(settings, 1); ExecuteSettingClick();
            await WaitFor(delegate { return settingResult.Text.Contains("0x0C") && state == SessionState.Idle; }, "MCUID 查询失败");
            if (curves.History.Count != historyBeforeQuery) throw new Exception("只读查询清除了曲线记录");
            SelectMenuItem(settings, settings.Items.IndexOf("查询版本号"));
            if (!preview.Text.Contains("0x401") || !preview.Text.Contains("Byte1") || !preview.Text.Contains("0x01") || !executeSetting.Enabled)
                throw new Exception("固件版本查询预览错误或按钮不可用");
            executeSetting.PerformClick();
            await WaitFor(delegate { return state == SessionState.Idle && settingResult.Text.Contains("7D.FE.0A.F1"); }, "模拟固件版本查询失败");
            SaveScreenshot(Path.Combine(outputDirectory, "firmware-version-query.png"));
            curves.Clear(); if (curves.History.Count != 0 || state != SessionState.Idle) throw new Exception("清空曲线影响了设备状态");
            SaveScreenshot(Path.Combine(outputDirectory, "joint-query.png"));
            SelectMenuItem(settings, 2); newId.Value = 2; ExecuteSettingClick();
            await WaitFor(delegate { return jointId.Value == 2 && state == SessionState.Idle; }, "ID 修改确认失败");
            if (feedbackPosition.Text != "— / —" || feedbackSpeed.Text != "— / —" || feedbackIq.Text != "— / —")
                throw new Exception("修改 ID 后仍显示旧目标的反馈/参考");
            SelectMenuItem(settings, 3); ExecuteSettingClick();
            await WaitFor(delegate { return settingResult.Text.Contains("零点设置成功") && state == SessionState.Idle; }, "零点设置失败");
            SelectMenuItem(settings, 0); ExecuteSettingClick();
            await WaitFor(delegate { return settingResult.Text.Contains("ID 查询完成") && state == SessionState.Idle; }, "ID 查询失败");
            SelectMenuItem(settings, 2);
            if (!preview.Text.Contains("新 ID 与当前 ID 相同") || executeSetting.Enabled) throw new Exception("相同 ID 检查失败");
            newId.Value = 3; SaveScreenshot(Path.Combine(outputDirectory, "joint-settings.png"));
            Size original = ClientSize; ClientSize = new Size(1280, 800); await Task.Delay(120); CheckLayout(true);
            tabs.SelectedIndex = 0; SelectMenuItem(modes, 1); SaveScreenshot(Path.Combine(outputDirectory, "compact-layout.png"));
            ClientSize = new Size(1100, 700); await Task.Delay(120); CheckLayout(false); SaveScreenshot(Path.Combine(outputDirectory, "small-layout.png"));
            monitorTabs.SelectedIndex = 1; SaveScreenshot(Path.Combine(outputDirectory, "log-header-small.png")); monitorTabs.SelectedIndex = 0;
            ClientSize = original;
            foreach (DataGridViewRow row in logGrid.Rows)
            {
                if (Convert.ToString(row.Cells[4].Value).Contains("d001") || Convert.ToString(row.Cells[4].Value).Contains("\\r")) throw new Exception("通信日志包含串口编码串");
            }
            ConnectClick(); await WaitFor(delegate { return state == SessionState.Disconnected; }, "模拟断开失败");
            await VerifyCustomConnectionForSmoke(outputDirectory);
            curves.SetMode(MotionMode.Position); curves.WindowSeconds = 60;
            var synthetic = new Feedback { Mode = 3, Profile = SelectedProtocol };
            for (int i = 0; i < 26000; i++)
            {
                synthetic.Position = (float)(Math.Sin(i * .003) * 20);
                synthetic.Speed = (float)(Math.Cos(i * .003) * 2);
                synthetic.Iq = i == 20000 ? -5 : (float)(Math.Sin(i * .01) * .5);
                curves.AddFeedback(i * .005, synthetic);
            }
            curves.RefreshPlots();
            if (curves.History.Count > FeedbackHistory.Capacity || curves.DisplayCount < 11990) throw new Exception("200 Hz 曲线缓存或窗口异常");
            curves.SaveImage(Path.Combine(outputDirectory, "dense-synthetic-feedback.png"));
            curves.SetExpanded(true); await Task.Delay(100);
            FeedbackPlot anglePlot = curves.GetPlot(0), speedPlot = curves.GetPlot(1), iqPlot = curves.GetPlot(2);
            curves.SetPaused(true);
            for (int channel = 0; channel < 3; channel++)
            {
                FeedbackPlot plot = curves.GetPlot(channel); Point point;
                FeedbackSample sample = plot.Samples[plot.Samples.Length - 1000];
                if (!plot.TryGetSampleLocation(sample, out point)) throw new Exception("有效数据点不在绘图区");
                ClickPointForSmoke(plot, point, 0);
                if (!plot.SelectedSample.HasValue || !plot.SelectedPointText.Contains(" s\n") ||
                    !plot.SelectedPointText.EndsWith(new string[] { "°", "rpm", "A" }[channel]))
                    throw new Exception("自动模式点击数据点未显示带单位坐标");
                double selectedTime = plot.SelectedSample.Value.Seconds;
                curves.RefreshPlots();
                if (plot.SelectedSample.Value.Seconds != selectedTime) throw new Exception("暂停时坐标标记发生变化");
            }
            curves.SaveImage(Path.Combine(outputDirectory, "point-coordinates-all-units.png"));
            SaveScreenshot(Path.Combine(outputDirectory, "point-coordinates-expanded.png"));
            Size pointLayoutSize = ClientSize;
            ClientSize = new Size(1100, 700); CheckLayout(false);
            SaveScreenshot(Path.Combine(outputDirectory, "point-coordinates-small.png"));
            ClientSize = pointLayoutSize;
            curves.SetPaused(false);
            curves.SetManualScaling(true); curves.SyncXAxes = false;
            VerifyPlotDetailsForSmoke(outputDirectory);
            anglePlot.ClearSelections();
            Point clickPoint;
            FeedbackSample clickSample = anglePlot.Samples[anglePlot.Samples.Length - 1000];
            if (!anglePlot.TryGetSampleLocation(clickSample, out clickPoint)) throw new Exception("手动点击样本不可见");
            double clickX = anglePlot.StartSeconds, clickY = anglePlot.View.Y.Minimum;
            ClickPointForSmoke(anglePlot, clickPoint, 0);
            if (!anglePlot.SelectedSample.HasValue || anglePlot.StartSeconds != clickX || anglePlot.View.Y.Minimum != clickY)
                throw new Exception("手动单击选点改变了坐标范围");
            FeedbackSample selection = anglePlot.SelectedSample.Value;
            ClickPointForSmoke(anglePlot, clickPoint, 20);
            if (!anglePlot.SelectedSample.Value.Equals(selection) || anglePlot.StartSeconds == clickX)
                throw new Exception("拖动被误判为数据点点击");
            curves.FitAxes();
            double originalX = anglePlot.View.X.Span, originalY = anglePlot.View.Y.Span, otherY = speedPlot.View.Y.Span;
            WheelForSmoke(anglePlot, PlotZoomRegion.XAxis, 120);
            if (anglePlot.View.X.Span >= originalX || speedPlot.View.X.Span != originalX || anglePlot.View.Y.Span != originalY)
                throw new Exception("X 轴未独立缩放或错误地改变了 Y 轴");
            WheelForSmoke(anglePlot, PlotZoomRegion.YAxis, 120);
            if (anglePlot.View.Y.Span >= originalY || speedPlot.View.Y.Span != otherY)
                throw new Exception("Y 轴缩放影响了其他曲线");
            double ratio = anglePlot.View.Y.Span / anglePlot.View.X.Span;
            WheelForSmoke(anglePlot, PlotZoomRegion.PlotArea, 120);
            if (Math.Abs(anglePlot.View.Y.Span / anglePlot.View.X.Span - ratio) > 1e-10)
                throw new Exception("绘图区滚轮没有同比缩放 XY 轴");
            double angleX = anglePlot.StartSeconds, angleY = anglePlot.View.Y.Minimum, xSpan = anglePlot.View.X.Span, ySpan = anglePlot.View.Y.Span;
            double speedX = speedPlot.StartSeconds;
            DragForSmoke(anglePlot, PlotZoomRegion.XAxis, 25, 15);
            if (anglePlot.StartSeconds == angleX || anglePlot.View.X.Span != xSpan || anglePlot.View.Y.Minimum != angleY || speedPlot.StartSeconds != speedX)
                throw new Exception("X 拖动未独立平移或改变了缩放范围");
            angleX = anglePlot.StartSeconds;
            DragForSmoke(anglePlot, PlotZoomRegion.YAxis, 25, 10);
            if (anglePlot.StartSeconds != angleX || anglePlot.View.Y.Minimum == angleY || Math.Abs(anglePlot.View.Y.Span - ySpan) > 1e-10 || speedPlot.View.Y.Span != otherY)
                throw new Exception("Y 拖动未独立平移");
            angleY = anglePlot.View.Y.Minimum;
            DragForSmoke(anglePlot, PlotZoomRegion.PlotArea, -20, -10);
            if (anglePlot.StartSeconds == angleX || anglePlot.View.Y.Minimum == angleY || Math.Abs(anglePlot.View.X.Span - xSpan) > 1e-10 || Math.Abs(anglePlot.View.Y.Span - ySpan) > 1e-10)
                throw new Exception("XY 拖动错误或改变了缩放比例");
            curves.AlignXAxes();
            if (speedPlot.StartSeconds != anglePlot.StartSeconds || iqPlot.EndSeconds != anglePlot.EndSeconds || speedPlot.View.Y.Span != otherY)
                throw new Exception("一键对齐 X 轴错误或改变了 Y 轴");
            curves.SyncXAxes = true; WheelForSmoke(anglePlot, PlotZoomRegion.XAxis, -120);
            if (speedPlot.StartSeconds != anglePlot.StartSeconds || iqPlot.EndSeconds != anglePlot.EndSeconds)
                throw new Exception("同步 X 轴未联动");
            DragForSmoke(anglePlot, PlotZoomRegion.XAxis, 15, 0);
            if (speedPlot.StartSeconds != anglePlot.StartSeconds || iqPlot.EndSeconds != anglePlot.EndSeconds)
                throw new Exception("X 轴拖动未同步");
            if (!curves.AllPlotsVisible) throw new Exception("放大后曲线仍有滚动条或裁切");
            curves.SaveImage(Path.Combine(outputDirectory, "manual-zoom-feedback.png"));
            SaveScreenshot(Path.Combine(outputDirectory, "manual-zoom-expanded.png"));
            for (int i = 0; i < 160; i++) anglePlot.ZoomAt(new Point(anglePlot.Width / 2, anglePlot.Height / 2), 120);
            curves.SaveImage(Path.Combine(outputDirectory, "extreme-zoom-feedback.png"));
            curves.SetPaused(true); int pausedCount = curves.DisplayCount; double pausedEnd = anglePlot.EndSeconds;
            curves.AddFeedback(131, synthetic); curves.RefreshPlots();
            if (curves.DisplayCount != pausedCount || anglePlot.EndSeconds != pausedEnd) throw new Exception("手动暂停画面发生变化");
            DoubleClickAxisForSmoke(anglePlot, PlotZoomRegion.XAxis);
            if (anglePlot.EndSeconds != 129.995) throw new Exception("暂停时双击 X 轴使用了冻结画面以外的数据");
            curves.SetManualScaling(false);
            if (!curves.Paused || anglePlot.EndSeconds != 129.995) throw new Exception("暂停时切回自动使用了尚未显示的数据");
            curves.SetPaused(false);
            if (anglePlot.EndSeconds != 131 || speedPlot.EndSeconds != 131 || iqPlot.EndSeconds != 131)
                throw new Exception("恢复自动模式未重新跟随最新反馈");
            if (!anglePlot.BeginPan(new Point(anglePlot.Width / 2, anglePlot.Height / 2)) || !anglePlot.View.AutoX || !anglePlot.View.AutoY)
                throw new Exception("自动状态无法直接开始拖动，或仅按下就改变了自动状态");
            anglePlot.EndPan();
            curves.SetManualScaling(true);
            if (!anglePlot.BeginPan(new Point(anglePlot.Width / 2, anglePlot.Height / 2))) throw new Exception("手动拖动未开始");
            curves.SetManualScaling(false);
            if (anglePlot.IsPanning || anglePlot.Capture) throw new Exception("切回自动没有结束拖动捕获");
            curves.SetExpanded(false); SaveScreenshot(Path.Combine(outputDirectory, "auto-zoom-restored.png"));
            curves.Clear();
            foreach (FeedbackPlot plot in new FeedbackPlot[] { anglePlot, speedPlot, iqPlot })
                if (plot.SelectedSample.HasValue || plot.SelectedPointText.Length != 0) throw new Exception("清空曲线后仍保留旧数据坐标");
            curves.SetManualScaling(true);
            synthetic.Position = 0; curves.AddFeedback(200, synthetic);
            synthetic.Position = 2; curves.AddFeedback(200.2, synthetic); curves.RefreshPlots();
            anglePlot.View.X = new PlotAxisRange(0, 1); anglePlot.View.Y = new PlotAxisRange(-1, 3);
            synthetic.Position = 1; Point interpolated;
            if (!anglePlot.TryGetSampleLocation(new FeedbackSample(.1, synthetic), out interpolated)) throw new Exception("选点空白位置不可见");
            ClickPointForSmoke(anglePlot, interpolated, 0);
            if (anglePlot.SelectedSample.HasValue) throw new Exception("将连线插值误当作实际采样点");
            Point actualPoint;
            if (!anglePlot.TryGetSampleLocation(anglePlot.Samples[1], out actualPoint)) throw new Exception("稀疏采样点不可见");
            ClickPointForSmoke(anglePlot, actualPoint, 0);
            if (!anglePlot.SelectedSample.HasValue || anglePlot.SelectedSample.Value.Position != 2) throw new Exception("实际采样坐标错误");
            Point axis = new Point((int)(35 * anglePlot.DeviceDpi / 96f), anglePlot.Height / 2);
            ClickPointForSmoke(anglePlot, axis, 0);
            if (!anglePlot.SelectedSample.HasValue) throw new Exception("点击轴刻度错误地清除了数据点");
            curves.AddFeedback(321, synthetic); curves.RefreshPlots();
            if (anglePlot.SelectedSample.HasValue) throw new Exception("缓存过期后保留了旧数据点坐标");
            curves.Clear(); curves.SetManualScaling(false);
            DoubleClickAxisForSmoke(anglePlot, PlotZoomRegion.XAxis); DoubleClickAxisForSmoke(anglePlot, PlotZoomRegion.YAxis);
            if (anglePlot.StartSeconds != 0 || anglePlot.EndSeconds != curves.WindowSeconds || anglePlot.VisibleMarkerCount != 0 || curves.ManualScaling)
                throw new Exception("空数据/自动模式双击轴异常");
            using (ContextMenuStrip menu = ChoiceMenu(frequencies, target.Parent.Width))
            using (var image = new Bitmap(menu.Width, menu.Height))
            {
                menu.PerformLayout(); menu.Items[frequencies.SelectedIndex].Select();
                menu.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
                image.Save(Path.Combine(outputDirectory, "frequency-menu.png"));
            }
            VerifyMultiPlotInteractionForSmoke(outputDirectory);
            await VerifyProtocolChoicesForSmoke(outputDirectory);
            await VerifyFirmwareUpgradeForSmoke(outputDirectory);
        }
    }
}
