using System;
using System.Drawing;
using System.Windows.Forms;

namespace MotorHost
{
    public sealed partial class MainForm
    {
        readonly SplitContainer workspace = new SplitContainer();
        readonly TableLayoutPanel leftContent = new TableLayoutPanel(), motionGrid = new TableLayoutPanel();
        bool resizingLeftPanels;
        bool leftWidthInitialized;
        bool previewExpanded = true;
        int lastModeRows = -1;
        string leftLayoutKey;
        readonly Button controlPanelButton = new MotorHost.UiButton(), previewToggle = new MotorHost.UiButton();
        readonly ToolTip help = new ToolTip { AutoPopDelay = 15000, InitialDelay = 350 };
        readonly CheckBox followLog = new CheckBox();
        // ink / muted are declared once in MainForm.cs via UiTheme aliases.

        // ─── Helpers ─────────────────────────────────────────────────────

        sealed class BufferedPanel : Panel
        {
            public BufferedPanel()
            { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                       ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); }
        }

        // ─── Round-rect card surface ──────────────────────────────────────

        sealed class CardPanel : Panel
        {
            public CardPanel()
            { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); }
            public string Title { get; set; }
            Font _titleFont;
            public Font TitleFont { get { return _titleFont; } set { _titleFont = value; Invalidate(); } }
            Color _titleColor;
            public Color TitleColor { get { return _titleColor; } set { _titleColor = value; Invalidate(); } }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                var bounds = new Rectangle(1, 1, Width - 3, Height - 3);
                using (var path = UiTheme.RoundedPath(bounds, UiTheme.RadiusCard))
                using (var pen = new Pen(UiTheme.Border)) g.DrawPath(pen, path);
                // Title
                if (!string.IsNullOrEmpty(Title))
                {
                    var font = _titleFont ?? Font;
                    var tc = _titleColor == Color.Empty ? UiTheme.Ink : _titleColor;
                    TextRenderer.DrawText(g, Title, font,
                        new Rectangle(Padding.Left, 8, Width - Padding.Horizontal, 20),
                        tc, TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                            TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                }
            }
        }

        // ─── Rounded input container ──────────────────────────────────────

        sealed class ChoiceDisplayButton : Button
        {
            bool _hovered;
            public ChoiceDisplayButton()
            {
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                         ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                Cursor = Cursors.Hand; FlatAppearance.BorderSize = 0;
            }
            protected override void OnMouseEnter(EventArgs e) { _hovered = true;  Invalidate(); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { _hovered = false; Invalidate(); base.OnMouseLeave(e); }
            public Rectangle CaptionBounds
            {
                get { return new Rectangle(Padding.Left + 1, Padding.Top + 1,
                    Math.Max(0, ClientSize.Width - Padding.Horizontal - 18),
                    Math.Max(0, ClientSize.Height - Padding.Vertical - 2)); }
            }
            public override Size GetPreferredSize(Size proposedSize)
            {
                Size size = base.GetPreferredSize(proposedSize);
                size.Height = Font.Height + Padding.Vertical + (int)Math.Ceiling(6 * DeviceDpi / 96f);
                return size;
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics; g.Clear(Parent == null ? UiTheme.Surface : Parent.BackColor);
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                var bounds = new Rectangle(0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
                Color bg = Enabled ? ((_hovered && !Focused) ? UiTheme.SurfaceHover : UiTheme.Surface) : UiTheme.SurfaceDisabled;
                using (var path = UiTheme.RoundedPath(bounds, UiTheme.RadiusInput))
                using (var brush = new System.Drawing.SolidBrush(bg))
                    g.FillPath(brush, path);
                Color border = Focused ? UiTheme.BorderFocus : _hovered ? UiTheme.BorderHover : UiTheme.Border;
                using (var path = UiTheme.RoundedPath(bounds, UiTheme.RadiusInput))
                using (var pen = new Pen(border, 1f))
                    g.DrawPath(pen, path);
                int arrowX = Width - 15, arrowY = Height / 2;
                using (var arrow = new SolidBrush(Enabled ? UiTheme.InkSecondary : UiTheme.Muted))
                    g.FillPolygon(arrow, new[] { new Point(arrowX - 3, arrowY - 1), new Point(arrowX + 3, arrowY - 1), new Point(arrowX, arrowY + 2) });
                TextRenderer.DrawText(g, Text, Font, CaptionBounds,
                    Enabled ? UiTheme.Ink : UiTheme.Muted,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                    TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding |
                    TextFormatFlags.PreserveGraphicsClipping);
            }
        }

        // ─── Status dot (连接状态指示灯) ──────────────────────────────────

        public sealed class StatusDot : Control
        {
            Color _color = UiTheme.Muted;
            bool _pulse;
            public Color DotColor { get { return _color; } set { if (_color != value) { _color = value; Invalidate(); } } }
            // Animate to signal activity when Pulse is true
            public bool Pulse { get { return _pulse; } set { if (_pulse != value) { _pulse = value; Invalidate(); } } }
            public StatusDot()
            {
                Size = new Size(10, 10);
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                         ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
                BackColor = Color.Transparent;
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                int m = 1;
                var bounds = new Rectangle(m, m, Width - m * 2, Height - m * 2);
                // Halo when active
                if (_pulse)
                {
                    var halo = Rectangle.Inflate(bounds, 2, 2);
                    using (var brush = new System.Drawing.SolidBrush(Color.FromArgb(60, _color)))
                        g.FillEllipse(brush, halo);
                }
                using (var brush = new System.Drawing.SolidBrush(_color))
                    g.FillEllipse(brush, bounds);
            }
        }

        // ─── Factory helpers ──────────────────────────────────────────────

        static Label LabelFor(string text)
        {
            return new Label { Text = text, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
                AutoSize = false, AutoEllipsis = true, Margin = new Padding(0),
                ForeColor = UiTheme.InkSecondary };
        }

        static void ButtonStyle(Button button, string text, Color background)
        {
            button.Text = text; button.BackColor = background; button.ForeColor = UiTheme.OnAccent;
            button.FlatStyle = FlatStyle.Flat; button.FlatAppearance.BorderSize = 0;
            button.Dock = DockStyle.Fill; button.Margin = new Padding(2); button.Cursor = Cursors.Hand;
        }

        Panel Card(string title)
        {
            var panel = new CardPanel { Dock = DockStyle.Fill, Title = title,
                Padding = new Padding(12, 30, 12, 8), Margin = new Padding(0, 0, 0, 8) };
            panel.TitleFont = new Font(Font, FontStyle.Bold);
            panel.TitleColor = UiTheme.Ink;
            panel.BackColor = UiTheme.Surface;
            return panel;
        }

        internal static Panel Edit(TextBox input, string text)
        {
            var container = new BufferedPanel { Dock = DockStyle.Fill, Margin = new Padding(2, 3, 2, 3),
                Padding = new Padding(8, 0, 8, 0), BackColor = UiTheme.Surface };
            input.Text = text; input.BorderStyle = BorderStyle.None; input.AutoSize = false; input.Margin = Padding.Empty; input.TextAlign = HorizontalAlignment.Left;
            input.ForeColor = UiTheme.Ink;
            container.Controls.Add(input);
            container.Layout += delegate
            {
                int textHeight = Math.Max(input.Font.Height, TextRenderer.MeasureText("Ag", input.Font, Size.Empty, TextFormatFlags.NoPadding).Height) + 2;
                input.SetBounds(container.Padding.Left,
                    Math.Max(0, (container.ClientSize.Height - textHeight) / 2),
                    Math.Max(1, container.ClientSize.Width - container.Padding.Horizontal),
                    textHeight);
            };
            input.FontChanged += delegate { container.PerformLayout(); };
            Action update = delegate
            {
                container.BackColor = input.BackColor = input.Enabled ? UiTheme.Surface : UiTheme.SurfaceDisabled;
                container.Invalidate();
            };
            input.EnabledChanged += delegate { update(); };
            input.Enter += delegate { container.Invalidate(); };
            input.Leave += delegate { container.Invalidate(); };
            container.MouseDown += delegate { if (input.Enabled) input.Focus(); };
            container.Paint += delegate(object sender, PaintEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                var bounds = new Rectangle(0, 0, container.Width - 1, container.Height - 1);
                Color border = input.Focused ? UiTheme.BorderFocus : UiTheme.Border;
                float w = input.Focused ? 1.5f : 1f;
                using (var path = UiTheme.RoundedPath(bounds, UiTheme.RadiusInput))
                using (var pen = new Pen(border, w))
                    g.DrawPath(pen, path);
            };
            update(); return container;
        }

        internal static Panel Choice(ComboBox box)
        {
            var container = new Panel { Dock = DockStyle.Fill, Margin = new Padding(2, 3, 2, 3) };
            var display = new ChoiceDisplayButton { Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat,
                TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(9, 0, 3, 0), Margin = new Padding(0) };
            display.FlatAppearance.BorderColor = UiTheme.Border;
            box.Visible = false; box.TabStop = false; container.Controls.Add(box); container.Controls.Add(display); box.SetBounds(0, 0, 0, 0);
            Action update = delegate
            {
                display.Text = box.GetItemText(box.SelectedItem);
                display.Enabled = box.Enabled;
                display.BackColor = box.Enabled ? UiTheme.Surface : UiTheme.SurfaceDisabled;
            };
            display.Click += delegate
            {
                var menu = ChoiceMenu(box, display.Width);
                menu.Closed += delegate { if (display.IsHandleCreated) display.BeginInvoke(new Action(delegate { menu.Dispose(); })); else menu.Dispose(); };
                menu.Show(display, new Point(0, display.Height));
            };
            box.SelectedIndexChanged += delegate { update(); };
            box.EnabledChanged += delegate { update(); };
            update(); return container;
        }

        static ContextMenuStrip ChoiceMenu(ComboBox box, int width)
        {
            int rowHeight = Math.Max(28, box.Font.Height + 12);
            var menu = new ContextMenuStrip { Font = box.Font, AutoSize = false,
                Size = new Size(width, rowHeight * box.Items.Count + 4),
                Padding = new Padding(3, 2, 3, 2), ShowImageMargin = false, ShowCheckMargin = false,
                BackColor = UiTheme.Surface, Renderer = new ChoiceMenuRenderer() };
            for (int i = 0; i < box.Items.Count; i++)
            {
                int index = i;
                var item = new ToolStripMenuItem(box.GetItemText(box.Items[i]))
                {
                    Checked = i == box.SelectedIndex,
                    AutoSize = false, Size = new Size(Math.Max(1, width - 6), rowHeight),
                    Margin = Padding.Empty, Padding = new Padding(9, 0, 6, 0),
                    TextAlign = ContentAlignment.MiddleLeft
                };
                item.Click += delegate { if (box.Enabled) box.SelectedIndex = index; };
                menu.Items.Add(item);
            }
            menu.Height = menu.GetPreferredSize(new Size(width, 0)).Height;
            menu.PerformLayout();
            menu.Opened += delegate { if (box.SelectedIndex >= 0 && box.SelectedIndex < menu.Items.Count) menu.Items[box.SelectedIndex].Select(); };
            return menu;
        }

        sealed class ChoiceMenuRenderer : ToolStripProfessionalRenderer
        {
            public ChoiceMenuRenderer() { RoundedEdges = false; }
            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                Color bg = e.Item.Selected && e.Item.Enabled ? UiTheme.Accent : UiTheme.Surface;
                using (var path = UiTheme.RoundedPath(new Rectangle(2, 1, e.Item.Size.Width - 4, e.Item.Size.Height - 2), UiTheme.RadiusButton))
                using (var brush = new System.Drawing.SolidBrush(bg))
                    g.FillPath(brush, path);
            }
            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                e.TextColor = !e.Item.Enabled ? UiTheme.Muted :
                              e.Item.Selected  ? UiTheme.OnAccent : UiTheme.Ink;
                TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont,
                    new Rectangle(11, 0, Math.Max(1, e.Item.Width - 17), e.Item.Height), e.TextColor,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            }
        }
        void BuildLayout()
        {
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(10, 6, 10, 6) };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 81));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 28)); Controls.Add(root);
            BuildConnection(root);

            workspace.Size = new Size(1300, 650); workspace.Dock = DockStyle.Fill; workspace.Margin = new Padding(0);
            workspace.SplitterWidth = 10; workspace.Panel1MinSize = 300; workspace.Panel2MinSize = 650;
            workspace.BackColor = UiTheme.AppBackground; workspace.Panel1.AutoScroll = true; root.Controls.Add(workspace, 0, 1);
            leftContent.ColumnCount = 1; leftContent.RowCount = 2; leftContent.Dock = DockStyle.Top;
            leftContent.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            leftContent.Margin = new Padding(0); leftContent.RowStyles.Add(new RowStyle(SizeType.Absolute, 500));
            leftContent.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); workspace.Panel1.Controls.Add(leftContent);
            workspace.SizeChanged += delegate { ResizeWorkspace(); };
            workspace.Panel1.SizeChanged += delegate { ResizeLeftPanels(); };
            tabs.Dock = DockStyle.Fill; tabs.Margin = new Padding(0, 0, 0, 4); tabs.Padding = new Point(16, 5);
            tabs.Appearance = TabAppearance.Normal;
            leftContent.Controls.Add(tabs, 0, 0); BuildMotionTab(); BuildSettingsTab(); BuildCanSettingsTab(); BuildPreview();
            tabs.SelectedIndexChanged += delegate { UpdatePreview(); };
            var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = new Padding(0) };
            right.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            right.RowStyles.Add(new RowStyle(SizeType.Absolute, 154)); right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            workspace.Panel2.Controls.Add(right); BuildFeedback(right); BuildMonitoring(right);
            curves.ExpandedChanged += delegate(bool expanded)
            {
                canCurvesExpanded = expanded;
                UpdateMonitorLayout(right, expanded);
            };
            monitorTabs.SelectedIndexChanged += delegate { UpdateMonitorLayout(right, canCurvesExpanded); };

            var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = new Padding(0) };
            footer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 80)); footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20));
            status.Text = "未连接 · 可以先编辑参数"; status.Dock = DockStyle.Fill; status.TextAlign = ContentAlignment.MiddleLeft;
            status.AutoEllipsis = true; status.ForeColor = UiTheme.InkSecondary; status.Padding = new Padding(2, 0, 0, 0);
            counts.Dock = DockStyle.Fill; counts.TextAlign = ContentAlignment.MiddleRight; counts.Text = "TX 0    RX 0";
            counts.ForeColor = UiTheme.Muted; counts.Padding = new Padding(0, 0, 2, 0);
            footer.Controls.Add(status, 0, 0); footer.Controls.Add(counts, 1, 0); root.Controls.Add(footer, 0, 2);
            ResizeWorkspace();
            motorProfiles.SelectedIndexChanged += delegate { ChangeMotorProfile(); };
        }
        void ResizeWorkspace()
        {
            if (workspace.Panel1Collapsed) return;
            if (workspace.Width < 920) return;   // narrower threshold for better small-window experience
            if (!leftWidthInitialized) {
                workspace.SplitterDistance = workspace.Panel1MinSize;
                leftWidthInitialized = true;
            }
            ResizeLeftPanels();
        }
        void ResizeLeftPanels()
        {
            if (resizingLeftPanels || workspace.Panel1Collapsed || leftContent.RowStyles.Count < 2 ||
                tabs.SelectedTab == null || preview.Parent == null || tabs.SelectedTab.Controls.Count == 0) return;
            Control card = tabs.SelectedTab.Controls[0]; TableLayoutPanel grid = null;
            foreach (Control child in card.Controls) if (child is TableLayoutPanel) { grid = (TableLayoutPanel)child; break; }
            if (grid == null) return;
            int scrollbar = SystemInformation.VerticalScrollBarWidth;
            int width = workspace.Panel1.ClientSize.Width + (workspace.Panel1.VerticalScroll.Visible ? scrollbar : 0);
            int height = workspace.Panel1.ClientSize.Height;
            string key = width + "|" + height + "|" + tabs.SelectedIndex + "|" + previewExpanded + "|" +
                DeviceDpi + "|" + inputHint.Text + "|" + preview.Text + "|" + preview.Font.Size + "|" + modes.SelectedIndex;
            if (key == leftLayoutKey || width < 120 || height < 1) return;
            resizingLeftPanels = true;
            try {
                float scale = DeviceDpi / 96f;
                Func<int, Size> measure = delegate(int available) {
                    float rows = 0;
                    if (grid == motionGrid) {
                        for (int row = 0; row < 10; row++) rows += MotionRowHeight(row);
                    } else foreach (RowStyle row in grid.RowStyles) if (row.SizeType == SizeType.Absolute) rows += row.Height;
                    int contentWidth = Math.Max(100, available - (tabs.Width - tabs.DisplayRectangle.Width) - card.Padding.Horizontal - grid.Margin.Horizontal);
                    int extra = tabs.SelectedIndex == 0 ? TextRenderer.MeasureText(inputHint.Text, inputHint.Font,
                        new Size(contentWidth - inputHint.Padding.Horizontal, int.MaxValue),
                        TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Height +
                        inputHint.Padding.Vertical + inputHint.Margin.Vertical : tabs.SelectedIndex == 1 ? (int)(80 * scale) : 0;
                    int top = (int)Math.Ceiling(rows) + extra + card.Padding.Vertical + grid.Margin.Vertical + grid.Padding.Vertical +
                        tabs.Height - tabs.DisplayRectangle.Height + tabs.Margin.Vertical;
                    if (!previewExpanded) return new Size(top, (int)(34 * scale));
                    var layout = (TableLayoutPanel)preview.Parent;
                    int textWidth = Math.Max(100, available - layout.Parent.Padding.Horizontal - layout.Padding.Horizontal -
                        preview.Margin.Horizontal - layout.Margin.Horizontal - 2);
                    int textHeight = TextRenderer.MeasureText(preview.Text, preview.Font, new Size(textWidth, int.MaxValue),
                        TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPadding).Height + (int)(6 * scale);
                    int previewHeight = textHeight + layout.Parent.Padding.Vertical + layout.Margin.Vertical + layout.Padding.Vertical +
                        preview.Margin.Vertical + copy.GetPreferredSize(new Size(textWidth, 0)).Height + copy.Margin.Vertical;
                    return new Size(top, previewHeight);
                };
                Size needed = measure(width);
                if (needed.Width + needed.Height > height) needed = measure(width - scrollbar);
                int spare = Math.Max(0, height - needed.Width - needed.Height);
                // Keep the original compact control rows. Extra height belongs
                // to the preview, rather than stretching parameter spacing.
                if (previewExpanded) needed.Height += spare;
                workspace.Panel1.SuspendLayout(); leftContent.SuspendLayout();
                try {
                    if (grid == motionGrid) {
                        for (int row = 0; row < 10; row++) motionGrid.RowStyles[row].Height = MotionRowHeight(row);
                    }
                    if (leftContent.RowStyles[0].Height != needed.Width) leftContent.RowStyles[0].Height = needed.Width;
                    leftContent.RowStyles[1].SizeType = SizeType.Absolute;
                    if (leftContent.RowStyles[1].Height != needed.Height) leftContent.RowStyles[1].Height = needed.Height;
                    if (leftContent.Height != needed.Width + needed.Height) leftContent.Height = needed.Width + needed.Height;
                } finally { leftContent.ResumeLayout(); workspace.Panel1.ResumeLayout(); }
                leftLayoutKey = key;
            } finally { resizingLeftPanels = false; }
        }
        float MotionRowHeight(int row)
        {
            float scale = DeviceDpi / 96f;
            if (row == 2) return modes.SelectedIndex == 1 ? 26 * scale : 0;
            if (row == 3) return modes.SelectedIndex == 1 ? 30 * scale : 0;
            return (row == 7 ? 24 : row == 8 ? 34 : row == 9 ? 32 : 30) * scale;
        }
        // status dot fields for CAN row — updated by UpdateCanDot()
        readonly StatusDot canDot = new StatusDot();

        internal void UpdateCanDot(Color color, bool pulse)
        {
            canDot.DotColor = color; canDot.Pulse = pulse;
        }

        void BuildConnection(TableLayoutPanel root)
        {
            var hub = new TableLayoutPanel { Name = "ConnectionHub", Dock = DockStyle.Fill,
                ColumnCount = 4, RowCount = 2, BackColor = UiTheme.Surface,
                Margin = new Padding(0, 0, 0, 6), Padding = new Padding(6, 3, 6, 3) };
            hub.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 148));
            hub.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 82));
            hub.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            hub.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 84));
            hub.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            hub.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            hub.Paint += delegate(object sender, PaintEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                var bounds = new Rectangle(1, 1, hub.Width - 2, hub.Height - 3);
                using (var path = UiTheme.RoundedPath(bounds, UiTheme.RadiusCard))
                using (var pen = new Pen(UiTheme.Border, 1f))
                    g.DrawPath(pen, path);
            };

            hub.Controls.Add(ConnectionLampBadge("CAN", canDot, UiTheme.CanBadgeFg, UiTheme.CanBadgeBg), 1, 0);
            hub.Controls.Add(ConnectionLampBadge("USART", usart.ConnectionDot, UiTheme.UsartBadgeFg, UiTheme.UsartBadgeBg), 1, 1);
            help.SetToolTip(usart.ConnectionDot, "USART：灰色未连接，橙色正在连接，绿色接收源运行中，红色连接或接收失败。");
            hub.Controls.Add(usart.ConnectionBar, 2, 1);
            root.Controls.Add(hub, 0, 0);
            Action<int, int> measure = delegate(int row, int rowsHeight) {
                hub.RowStyles[row].Height = Math.Max(34 * DeviceDpi / 96f, rowsHeight);
                float required = hub.RowStyles[0].Height + hub.RowStyles[1].Height + hub.Padding.Vertical + hub.Margin.Vertical;
                if (root.RowStyles[0].Height != required) {
                    root.RowStyles[0].Height = required;
                    root.PerformLayout();
                }
            };
            usart.ConnectionBar.RowsMeasured += delegate(int height) { measure(1, height); };
            var strip = new PhaseCurrentHost.UsartView.ConnectionStrip { Name = "CanConnectionBar", Dock = DockStyle.Fill,
                WrapContents = true, Margin = Padding.Empty, Padding = Padding.Empty, BackColor = UiTheme.Surface };
            strip.RowsMeasured += delegate(int height) { measure(0, height); };
            hub.Controls.Add(strip, 2, 0);
            motorProfiles.DropDownStyle = ComboBoxStyle.DropDownList;
            foreach (MotorProfile profile in MotorProfile.All) motorProfiles.Items.Add(profile);
            motorProfiles.SelectedIndex = 0;
            var motorChoice = Choice(motorProfiles); motorChoice.Name = "MotorChoice";
            motorChoice.Margin = new Padding(2, 2, 8, 2); hub.Controls.Add(motorChoice, 0, 0); hub.SetRowSpan(motorChoice, 2);
            help.SetToolTip(motorProfiles, "电机 / 协议配置；断开连接后切换，恢复该电机默认通信与参数。");
            connectionType.DropDownStyle = ports.DropDownStyle = ComboBoxStyle.DropDownList;
            connectionType.Items.AddRange(new object[] { "实际适配器", "模拟演示" }); connectionType.SelectedIndex = 0;
            help.SetToolTip(connectionType, "模拟演示不会打开串口或连接硬件。");
            connectionType.Width = 160; strip.Controls.Add(PhaseCurrentHost.UsartView.FlowChoice(connectionType));
            var serial = new FlowLayoutPanel { Size = new Size(206, 34), WrapContents = false, Margin = Padding.Empty };
            ports.Width = 112; serial.Controls.Add(PhaseCurrentHost.UsartView.FlowChoice(ports)); strip.Controls.Add(serial);
            refresh.Text = "刷新"; UiButton.ToolbarSize(refresh); refresh.Click += delegate { RefreshPorts(); }; serial.Controls.Add(refresh);
            jointId.Minimum = 1; jointId.Maximum = 255; jointId.Value = 1;
            var detail = new TableLayoutPanel { Size = new Size(usart.CommonOptionsWidth, 34), ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
            detail.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            detail.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 86)); detail.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 86));
            detail.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); strip.Controls.Add(detail);
            var idField = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            var idCaption = LabelFor("ID"); idCaption.Dock = DockStyle.None;
            var idInput = new IdInputPanel(jointId) { Dock = DockStyle.None, Margin = Padding.Empty, Padding = new Padding(8, 0, 0, 0) };
            idField.Controls.Add(idCaption); idField.Controls.Add(idInput);
            Action alignId = delegate {
                Rectangle bounds = usart.CanIdInputBounds;
                idInput.Bounds = bounds;
                idCaption.SetBounds(6, 0, Math.Max(1, bounds.Left - 12), idField.ClientSize.Height);
            };
            idField.Layout += delegate { alignId(); };
            help.SetToolTip(jointId, "目标关节 ID（十进制，1～255）"); detail.Controls.Add(idField, 0, 0);
            ButtonStyle(connect, "连接", UiTheme.Accent); UiButton.ToolbarSize(connect); connect.Click += delegate { ConnectClick(); }; strip.Controls.Add(connect);
            query.Text = "查询 ID"; UiButton.ToolbarSize(query); query.Click += delegate { tabs.SelectedIndex = 1; settings.SelectedIndex = 0; ExecuteSettingClick(); }; detail.Controls.Add(query, 1, 0);
            controlPanelButton.Text = "收起面板"; UiButton.ToolbarSize(controlPanelButton);
            controlPanelButton.Click += delegate { SetControlPanelVisible(workspace.Panel1Collapsed); };
            detail.Controls.Add(controlPanelButton, 2, 0);
            ButtonStyle(globalStop, "停止并禁能\r\nEsc", UiTheme.Danger);
            globalStop.Click += delegate { RequestStop(); };
            hub.Controls.Add(globalStop, 3, 0); hub.SetRowSpan(globalStop, 2);
            usart.ConnectionBar.Layout += delegate {
                int width = Math.Max(usart.CommonOptionsWidth, usart.BaudInputBounds.Right + 172);
                if (width > 172 && detail.Width != width) detail.Width = width;
                alignId();
            };
            connectionType.SelectedIndexChanged += delegate { ports.Enabled = connectionType.SelectedIndex == 0 && state == SessionState.Disconnected; };
            jointId.ValueChanged += delegate { ClearFeedback(); UpdatePreview(); UpdateControls(); };
        }
        Panel ConnectionLampBadge(string caption, StatusDot dot, Color foreground, Color background)
        {
            var badge = new BufferedPanel { Dock = DockStyle.Fill, BackColor = background,
                Font = new Font(Font, FontStyle.Bold), Margin = new Padding(0, 2, 6, 2) };
            badge.Controls.Add(dot);
            badge.Layout += delegate { dot.SetBounds(6, (badge.Height - dot.Height) / 2, dot.Width, dot.Height); };
            badge.Paint += delegate(object sender, PaintEventArgs e) {
                TextRenderer.DrawText(e.Graphics, caption, badge.Font, new Rectangle(19, 0, badge.Width - 20, badge.Height), foreground,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            };
            return badge;
        }
        void BuildMotionTab()
        {
            var tab = new TabPage("运动控制") { BackColor = UiTheme.AppBackground, Padding = new Padding(0) }; tabs.TabPages.Add(tab);
            var card = Card("控制参数"); card.Margin = new Padding(0); card.Padding = new Padding(12, 30, 12, 6); tab.Controls.Add(card);
            motionGrid.Dock = DockStyle.Fill; motionGrid.ColumnCount = 2; motionGrid.RowCount = 11;
            motionGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 136)); motionGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < 7; i++) motionGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, i == 2 ? 26 : 30));
            motionGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            motionGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 34)); motionGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            motionGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            modes.DropDownStyle = ComboBoxStyle.DropDownList; modes.Items.AddRange(new object[] { "速度模式", "位置模式", "电流模式" }); modes.SelectedIndex = 0;
            motionGrid.Controls.Add(LabelFor("控制模式"), 0, 0); motionGrid.Controls.Add(Choice(modes), 1, 0);
            targetLabel.Dock = DockStyle.Fill; targetLabel.Margin = Padding.Empty; targetLabel.TextAlign = ContentAlignment.MiddleLeft; targetLabel.AutoEllipsis = true;
            motionGrid.Controls.Add(targetLabel, 0, 1); motionGrid.Controls.Add(Edit(target, "1"), 1, 1);
            var copyRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = new Padding(0) };
            copyRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            copyRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); copyRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 140));
            var copyHint = LabelFor("只填值，不发送"); copyHint.ForeColor = UiTheme.Muted; copyRow.Controls.Add(copyHint, 0, 0);
            usePosition.Text = "填入当前角度"; usePosition.Dock = DockStyle.Fill; usePosition.Margin = new Padding(2, 0, 2, 2); usePosition.Click += delegate { CopyFeedbackAngle(); }; copyRow.Controls.Add(usePosition, 1, 0);
            help.SetToolTip(usePosition, "把 500 ms 内收到的输出轴角度填入输入框；只填值，不修改零点。运行中在输入框按 Enter 或点击应用新目标；空闲时点击开始发送。");
            motionGrid.Controls.Add(copyRow, 0, 2); motionGrid.SetColumnSpan(copyRow, 2);
            motionGrid.Controls.Add(LabelFor("轴速度上限 (rpm)"), 0, 3); motionGrid.Controls.Add(Edit(speedLimit, "1"), 1, 3);
            motionGrid.Controls.Add(LabelFor("Iq 参考限幅 (A)"), 0, 4); motionGrid.Controls.Add(Edit(currentLimit, "1"), 1, 4);
            motionGrid.Controls.Add(LabelFor("运行时长 (s)"), 0, 5); motionGrid.Controls.Add(Edit(duration, "0"), 1, 5); help.SetToolTip(duration, "0 表示持续运行，最大 3600 秒。");
            frequencies.DropDownStyle = ComboBoxStyle.DropDownList; frequencies.Items.AddRange(new object[] { "20 Hz", "25 Hz", "50 Hz", "100 Hz", "200 Hz" }); frequencies.SelectedIndex = 2;
            motionGrid.Controls.Add(LabelFor("发送频率"), 0, 6); motionGrid.Controls.Add(Choice(frequencies), 1, 6);
            var enterHint = LabelFor("运行中按 Enter 应用新目标"); enterHint.ForeColor = UiTheme.Accent;
            motionGrid.Controls.Add(enterHint, 0, 7); motionGrid.SetColumnSpan(enterHint, 2);
            foreach (TextBox input in new TextBox[] { target, speedLimit, currentLimit })
                help.SetToolTip(input, "运行中按 Enter 应用当前目标和限幅，也可点击应用新目标。编辑数值不会自动发送，空闲时需点击开始发送。");
            ButtonStyle(start, "开始发送 · 自动使能", UiTheme.Accent); start.Click += delegate { StartClick(); }; motionGrid.Controls.Add(start, 0, 8); motionGrid.SetColumnSpan(start, 2);
            var actions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = new Padding(0) };
            actions.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            ButtonStyle(apply, "应用新目标", UiTheme.NeutralDark); ButtonStyle(stop, "停止并禁能", UiTheme.Danger);
            apply.Click += delegate { ApplyClick(); }; stop.Click += delegate { RequestStop(); }; actions.Controls.Add(apply, 0, 0); actions.Controls.Add(stop, 1, 0);
            motionGrid.Controls.Add(actions, 0, 9); motionGrid.SetColumnSpan(actions, 2);
            inputHint.Dock = DockStyle.Fill; inputHint.ForeColor = UiTheme.Muted; inputHint.Margin = Padding.Empty; inputHint.Padding = new Padding(0, 4, 0, 0); motionGrid.Controls.Add(inputHint, 0, 10); motionGrid.SetColumnSpan(inputHint, 2); card.Controls.Add(motionGrid);
            foreach (TextBox box in new TextBox[] { target, speedLimit, currentLimit }) box.TextChanged += delegate { ReferenceEdited(); };
            foreach (ReferenceTextBox box in new ReferenceTextBox[] { target, speedLimit, currentLimit }) box.ApplyRequested += delegate { EnterReference(); };
            duration.TextChanged += delegate { UpdatePreview(); };
            frequencies.SelectedIndexChanged += delegate { UpdatePreview(); };
            modes.SelectedIndexChanged += delegate { curves.SetMode((MotionMode)modes.SelectedIndex); target.Text = modes.SelectedIndex == 0 ? "1" : modes.SelectedIndex == 2 ? "0.1" : "0"; UpdatePreview(); UpdateControls(); ShowSentReference(); };
            UpdateModeRows();
        }
        void UpdateModeRows()
        {
            if (motionGrid.RowStyles.Count < 10) return;
            if (lastModeRows == modes.SelectedIndex) return;
            lastModeRows = modes.SelectedIndex;
            int[] optional = { 2, 3, 4 };
            foreach (int row in optional)
            {
                bool visible = row == 4 ? modes.SelectedIndex != 2 : modes.SelectedIndex == 1;
                motionGrid.RowStyles[row].Height = visible ? (row == 2 ? 26 : 30) * DeviceDpi / 96f : 0;
                foreach (Control child in motionGrid.Controls) if (motionGrid.GetRow(child) == row) child.Visible = visible;
            }
        }
        void BuildSettingsTab()
        {
            var tab = new TabPage("查询与设置") { BackColor = UiTheme.AppBackground, Padding = new Padding(0) }; tabs.TabPages.Add(tab);
            var card = Card("关节设置"); card.Margin = new Padding(0); tab.Controls.Add(card);
            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 6 };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 108)); grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (int height in new int[] { 38, 38, 76, 40, 28 }) grid.RowStyles.Add(new RowStyle(SizeType.Absolute, height)); grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            settings.DropDownStyle = ComboBoxStyle.DropDownList; settings.Items.AddRange(new object[] { "查询关节 ID", "查询 MCUID", "修改关节 ID", "设置当前位置为零点" }); settings.SelectedIndex = 0;
            grid.Controls.Add(LabelFor("查询 / 设置"), 0, 0); grid.Controls.Add(Choice(settings), 1, 0);
            newId.Minimum = 1; newId.Maximum = 255; newId.Value = 2;
            grid.Controls.Add(LabelFor("新 ID (十进制)"), 0, 1); grid.Controls.Add(new IdInputPanel(newId), 1, 1);
            settingHint.Dock = DockStyle.Fill; settingHint.ForeColor = UiTheme.Muted; settingHint.Padding = new Padding(0, 6, 0, 0); grid.Controls.Add(settingHint, 0, 2); grid.SetColumnSpan(settingHint, 2);
            ButtonStyle(executeSetting, "发送查询 / 设置", UiTheme.Accent); executeSetting.Click += delegate { ExecuteSettingClick(); }; grid.Controls.Add(executeSetting, 0, 3); grid.SetColumnSpan(executeSetting, 2);
            var label = LabelFor("最近一次结果"); label.ForeColor = UiTheme.Muted; grid.Controls.Add(label, 0, 4); grid.SetColumnSpan(label, 2);
            settingResult.Multiline = true; settingResult.ReadOnly = true; settingResult.Dock = DockStyle.Fill; settingResult.ScrollBars = ScrollBars.Vertical;
            settingResult.BackColor = UiTheme.SurfaceHover; settingResult.BorderStyle = BorderStyle.None; settingResult.ForeColor = UiTheme.InkSecondary;
            settingResult.Text = "连接设备后选择查询或设置。"; grid.Controls.Add(settingResult, 0, 5); grid.SetColumnSpan(settingResult, 2); card.Controls.Add(grid);
            settings.SelectedIndexChanged += delegate { UpdatePreview(); UpdateControls(); }; newId.ValueChanged += delegate { UpdatePreview(); UpdateControls(); };
        }
        void BuildPreview()
        {
            var card = Card(""); card.Margin = new Padding(0); leftContent.Controls.Add(card, 0, 1);
            card.Padding = new Padding(12, 30, 12, 4);
            previewToggle.Text = "发送预览  ▾"; previewToggle.SetBounds(8, 3, 150, 25);
            previewToggle.FlatStyle = FlatStyle.Flat; previewToggle.FlatAppearance.BorderSize = 0; previewToggle.TextAlign = ContentAlignment.MiddleLeft;
            previewToggle.ForeColor = UiTheme.Ink; previewToggle.BackColor = UiTheme.Surface; previewToggle.Click += delegate { SetPreviewExpanded(!previewExpanded); };
            card.Controls.Add(previewToggle);
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = new Padding(0) };
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            preview.Multiline = true; preview.ReadOnly = true; preview.Dock = DockStyle.Fill; preview.ScrollBars = ScrollBars.None; preview.BorderStyle = BorderStyle.None;
            preview.BackColor = UiTheme.Surface; preview.ForeColor = UiTheme.Ink; preview.Font = new Font("Consolas", 9F); layout.Controls.Add(preview, 0, 0);
            copy.Text = "复制发送预览"; copy.Dock = DockStyle.Fill; copy.AutoSize = true; copy.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            copy.MinimumSize = new Size(0, (int)Math.Ceiling(30 * DeviceDpi / 96f)); copy.Padding = new Padding(8, 2, 8, 2);
            copy.TextAlign = ContentAlignment.MiddleCenter; copy.Margin = new Padding(0, 4, 0, 2);
            copy.Click += delegate { if (preview.Text.Length > 0) try { Clipboard.SetText(preview.Text); } catch (Exception ex) { AddLog(ex.Message); } }; layout.Controls.Add(copy, 0, 1); card.Controls.Add(layout); layout.Visible = previewExpanded;
            preview.SizeChanged += delegate { ResizeLeftPanels(); };
            preview.FontChanged += delegate { ResizeLeftPanels(); };
        }
        void SetPreviewExpanded(bool value)
        {
            previewExpanded = value; previewToggle.Text = "发送预览  " + (value ? "▾" : "▸");
            var layout = preview.Parent;
            layout.Visible = value; leftLayoutKey = null; ResizeWorkspace();
            // A hidden fill control may retain its collapsed zero-height bounds
            // when the sidebar was hidden too. Re-dock after sizing the card.
            if (value) { layout.Parent.PerformLayout(); layout.PerformLayout(); }
        }
        void SetControlPanelVisible(bool value)
        {
            if (workspace.Panel1Collapsed != !value) workspace.Panel1Collapsed = !value;
            controlPanelButton.Text = value ? "收起面板" : "控制面板";
            if (value) ResizeWorkspace();
        }
        void BuildFeedback(TableLayoutPanel right)
        {
            var card = Card("实时反馈"); right.Controls.Add(card, 0, 0);
            card.Padding = new Padding(12, 30, 12, 6); card.Margin = new Padding(0, 0, 0, 6);
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 4, Margin = new Padding(0) };
            for (int i = 0; i < 3; i++) layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 3));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 22)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
            Label[] big = { feedbackPosition, feedbackSpeed, feedbackIq };
            string[] names = { "输出轴角度  °", "输出轴转速  rpm", "反馈 Iq  A" };
            for (int i = 0; i < 3; i++)
            {
                var metric = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1, Margin = new Padding(0, 0, 12, 2) };
                metric.RowStyles.Add(new RowStyle(SizeType.Absolute, 18)); metric.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                var caption = LabelFor(names[i]); caption.ForeColor = UiTheme.Muted; metric.Controls.Add(caption, 0, 0);
                big[i].Text = "— / —"; big[i].Dock = DockStyle.Fill; big[i].AutoEllipsis = true;
                big[i].Font = new Font("Segoe UI", 17, FontStyle.Bold); big[i].ForeColor = UiTheme.Accent;
                metric.Controls.Add(big[i], 0, 1); layout.Controls.Add(metric, i, 0);
            }
            Label[] small = { feedbackMode, feedbackFault, feedbackTemperature, age, remaining, feedbackRate, recentReference, positionError, referenceStatus };
            string[] captions = { "模式", "故障", "电机 / MOS", "反馈", "剩余时间", "发送频率", "最近发送", "位置误差", "参考更新" };
            for (int i = 0; i < small.Length; i++)
            {
                var pair = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = new Padding(0, 0, 12, 0) };
                pair.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                pair.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, i % 3 == 2 ? 82 : 62)); pair.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                var caption = LabelFor(captions[i]); caption.ForeColor = UiTheme.Muted; pair.Controls.Add(caption, 0, 0);
                small[i].Text = "—"; small[i].Dock = DockStyle.Fill; small[i].AutoEllipsis = true;
                small[i].TextAlign = ContentAlignment.MiddleLeft; small[i].ForeColor = UiTheme.InkSecondary;
                pair.Controls.Add(small[i], 1, 0); layout.Controls.Add(pair, i % 3, i / 3 + 1);
            }
            card.Controls.Add(layout);
        }
        void BuildMonitoring(TableLayoutPanel right)
        {
            monitorTabs.Dock = DockStyle.Fill; monitorTabs.Margin = new Padding(0); monitorTabs.Padding = new Point(16, 7);
            var curvePage  = new TabPage("实时曲线")  { BackColor = UiTheme.Surface,       Padding = new Padding(0) };
            var logPage    = new TabPage("通信日志")  { BackColor = UiTheme.Surface,       Padding = new Padding(0) };
            var usartPage  = new TabPage("USART 数据") { BackColor = UiTheme.Surface,      Padding = new Padding(0) };
            monitorTabs.TabPages.Add(curvePage); monitorTabs.TabPages.Add(logPage); curvePage.Controls.Add(curves);
            monitorTabs.TabPages.Add(usartPage); usartPage.Controls.Add(usart);
            right.Controls.Add(monitorTabs, 0, 1); BuildLog(logPage);
            monitorTabs.SelectedIndexChanged += delegate { if (curves.Visible) curves.RefreshPlots(); };
        }
        void BuildLog(TabPage page)
        {
            var card = Card("通信日志"); card.Margin = new Padding(0); page.Controls.Add(card);
            var actions = new TableLayoutPanel { Size = new Size(448, 30), Anchor = AnchorStyles.Top | AnchorStyles.Right,
                ColumnCount = 4, RowCount = 1, Margin = Padding.Empty };
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120)); actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 142));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100)); actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            actions.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            followLog.Text = "跟随最新"; followLog.Checked = true; followLog.Dock = DockStyle.Fill; followLog.Margin = Padding.Empty;
            followLog.TextAlign = ContentAlignment.MiddleLeft; followLog.CheckAlign = ContentAlignment.MiddleLeft;
            var clear = new MotorHost.UiButton { Text = "清空", Dock = DockStyle.Fill, Margin = Padding.Empty,
                TextAlign = ContentAlignment.MiddleCenter, FlatStyle = FlatStyle.Flat };
            clear.FlatAppearance.BorderColor = UiTheme.Border; clear.ForeColor = UiTheme.InkSecondary;
            clear.Click += delegate { ClearLog(); };
            canAutoLog.Text = "CAN 自动存盘"; usartAutoLog.Text = "USART 自动存盘";
            foreach (var option in new[] { canAutoLog, usartAutoLog }) { option.Dock = DockStyle.Fill; option.Margin = Padding.Empty; option.TextAlign = ContentAlignment.MiddleLeft; }
            actions.Controls.Add(canAutoLog, 0, 0); actions.Controls.Add(usartAutoLog, 1, 0);
            actions.Controls.Add(followLog, 2, 0); actions.Controls.Add(clear, 3, 0); card.Controls.Add(actions);
            Action alignActions = delegate { actions.Location = new Point(card.ClientSize.Width - card.Padding.Right - actions.Width, 8); };
            card.SizeChanged += delegate { alignActions(); }; alignActions();
            logGrid.Dock = DockStyle.Fill; logGrid.BackgroundColor = UiTheme.Surface; logGrid.BorderStyle = BorderStyle.None;
            logGrid.AllowUserToAddRows = logGrid.AllowUserToDeleteRows = logGrid.AllowUserToResizeRows = false;
            logGrid.ReadOnly = true; logGrid.RowHeadersVisible = false; logGrid.AutoGenerateColumns = false;
            logGrid.SelectionMode = DataGridViewSelectionMode.FullRowSelect; logGrid.MultiSelect = true;
            logGrid.EnableHeadersVisualStyles = false; logGrid.ColumnHeadersHeight = 32; logGrid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            logGrid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle { BackColor = UiTheme.SurfaceHover, ForeColor = UiTheme.Muted,
                Font = new Font(Font, FontStyle.Bold), Padding = new Padding(3, 0, 0, 0) };
            logGrid.DefaultCellStyle = new DataGridViewCellStyle { Font = new Font("Consolas", 9F), ForeColor = UiTheme.Ink, BackColor = UiTheme.Surface,
                SelectionBackColor = UiTheme.AccentSoft, SelectionForeColor = UiTheme.Ink, Padding = new Padding(3, 0, 3, 0), WrapMode = DataGridViewTriState.False };
            logGrid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(250, 252, 255); logGrid.GridColor = UiTheme.Border;
            logGrid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal; logGrid.RowTemplate.Height = 27;
            string[] headers = { "时间", "收发", "ID", "长度", "数据 / 消息" }; int[] widths = { 100, 44, 60, 40, 580 };
            for (int i = 0; i < headers.Length; i++)
            {
                var column = new DataGridViewTextBoxColumn { Name = "c" + i, HeaderText = headers[i], Width = widths[i], SortMode = DataGridViewColumnSortMode.NotSortable };
                if (i == 4) { column.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill; column.MinimumWidth = TextRenderer.MeasureText(Protocol.Hex(new byte[16], true), logGrid.DefaultCellStyle.Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width + 18; }
                logGrid.Columns.Add(column);
            }
            ConfigureVirtualLog();
            card.Controls.Add(logGrid);
        }
    }
}
