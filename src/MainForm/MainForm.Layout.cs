using System;
using System.Drawing;
using System.Windows.Forms;

namespace MotorHost
{
    public sealed partial class MainForm
    {
        readonly SplitContainer workspace = new SplitContainer();
        readonly TableLayoutPanel leftContent = new TableLayoutPanel(), motionGrid = new TableLayoutPanel();
        bool resizingLeftPanels, controlPanelVisible = true;
        Panel feedbackCard;
        const int FeedbackRows = 7;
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
                        new Rectangle(Padding.Left, 0, Width - Padding.Horizontal, Padding.Top),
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
                get { return ChoiceTextBounds(this); }
            }
            public override Size GetPreferredSize(Size proposedSize)
            {
                Size size = base.GetPreferredSize(proposedSize);
                size.Height = Font.Height + Padding.Vertical + (int)Math.Ceiling(6 * DisplayLayout.DpiFor(this) / 96f);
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
                UiNumericStyle.DrawArrow(g, this, Width - 1 - (DisplayLayout.Pixels(22, DisplayLayout.DpiFor(this)) + 1) / 2, Height / 2, false);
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
            panel.TitleFont = LayoutFont(LayoutDpi, true);
            panel.FontChanged += delegate { panel.TitleFont = LayoutFont(LayoutDpi, true); };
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
            ChoiceDisplayButton caption;
            return Choice(box, out caption);
        }

        static Panel Choice(ComboBox box, out ChoiceDisplayButton caption)
        {
            var container = new Panel { Dock = DockStyle.Fill, Margin = new Padding(2, 3, 2, 3) };
            var display = new ChoiceDisplayButton { Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat,
                TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(9, 0, 3, 0), Margin = new Padding(0) };
            caption = display;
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
            int dpi = DisplayLayout.DpiFor(box);
            int rowHeight = Math.Max(DisplayLayout.Pixels(28, dpi), box.Font.Height + DisplayLayout.Pixels(12, dpi));
            int h = DisplayLayout.Pixels(3, dpi), v = DisplayLayout.Pixels(2, dpi);
            var labels = new string[box.Items.Count];
            var devices = box is SerialPortChoice ? SerialPortChoice.DeviceNames() : null;
            for (int i = 0; i < labels.Length; i++)
            {
                labels[i] = box.GetItemText(box.Items[i]);
                string name;
                if (devices == null || !devices.TryGetValue(labels[i], out name)) continue;
                labels[i] = SerialPortChoice.Label(labels[i], name);
                width = Math.Max(width, TextRenderer.MeasureText(labels[i], box.Font, Size.Empty,
                    TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width + 10 * h);
            }
            if (devices != null) width = Math.Min(width, Screen.FromControl(box.Parent ?? box).WorkingArea.Width);
            var menu = new ContextMenuStrip { Font = box.Font, AutoSize = false,
                Size = new Size(width, rowHeight * box.Items.Count + v * 2),
                Padding = new Padding(h, v, h, v), ShowImageMargin = false, ShowCheckMargin = false,
                BackColor = UiTheme.Surface, Renderer = new ChoiceMenuRenderer() };
            for (int i = 0; i < box.Items.Count; i++)
            {
                int index = i;
                var item = new ToolStripMenuItem(labels[i])
                {
                    Checked = i == box.SelectedIndex,
                    AutoSize = false, Size = new Size(Math.Max(1, width - h * 2), rowHeight),
                    Margin = Padding.Empty, Padding = new Padding(h * 3, 0, h * 2, 0),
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
                    new Rectangle(e.Item.Padding.Left + 2, 0, Math.Max(1, e.Item.Width - e.Item.Padding.Horizontal - 2), e.Item.Height), e.TextColor,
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

            workspace.FixedPanel = FixedPanel.Panel1; workspace.Size = new Size(1300, 650); workspace.Dock = DockStyle.Fill; workspace.Margin = new Padding(0);
            workspace.SplitterWidth = 10; workspace.Panel1MinSize = 0; workspace.Panel2MinSize = 0;
            workspace.BackColor = UiTheme.AppBackground; workspace.Panel1.AutoScroll = true; root.Controls.Add(workspace, 0, 1);
            leftContent.ColumnCount = 1; leftContent.RowCount = 4; leftContent.Dock = DockStyle.Top;
            leftContent.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            leftContent.Margin = new Padding(0); leftContent.RowStyles.Add(new RowStyle(SizeType.Absolute, 500));
            leftContent.RowStyles.Add(new RowStyle(SizeType.Absolute, 194));
            leftContent.RowStyles.Add(new RowStyle(SizeType.Absolute, 200));
            leftContent.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); workspace.Panel1.Controls.Add(leftContent);
            workspace.SizeChanged += delegate { ResizeWorkspace(); };
            workspace.SplitterMoved += delegate {
                if (!resizingWorkspace && !workspace.Panel1Collapsed)
                    preferredSidebarWidth = DisplayLayout.Scale(workspace.SplitterDistance, LayoutDpi, 96);
            };
            workspace.Panel1.SizeChanged += delegate { ResizeLeftPanels(); };
            tabs.Dock = DockStyle.Fill; tabs.Margin = new Padding(0, 0, 0, 4); tabs.Padding = new Point(8, 5);
            tabs.Appearance = TabAppearance.Normal;
            leftContent.Controls.Add(tabs, 0, 0); BuildMotionTab(); BuildSettingsTab(); BuildCanSettingsTab(); BuildMeterTab(); BuildFeedback(); BuildPreview();
            curves.SetProfile(SelectedProtocol);
            tabs.SelectedIndexChanged += delegate { UpdatePreview(); };
            BuildMonitoring();
            curves.ExpandedChanged += delegate(bool expanded) {
                canCurvesExpanded = expanded;
                UpdateControlPanelVisibility();
            };
            monitorTabs.SelectedIndexChanged += delegate { UpdateControlPanelVisibility(); };

            var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Margin = new Padding(0) };
            footer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 80)); footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 190));
            footer.Controls.Add(BuildScaleChoice(), 2, 0);
            status.Text = "未连接 · 可以先编辑参数"; status.Dock = DockStyle.Fill; status.TextAlign = ContentAlignment.MiddleLeft;
            status.AutoEllipsis = true; status.ForeColor = UiTheme.InkSecondary; status.Padding = new Padding(2, 0, 0, 0);
            counts.Dock = DockStyle.Fill; counts.TextAlign = ContentAlignment.MiddleRight; counts.Text = "TX 0    RX 0";
            counts.ForeColor = UiTheme.Muted; counts.Padding = new Padding(0, 0, 2, 0);
            footer.Controls.Add(status, 0, 0); footer.Controls.Add(counts, 1, 0); root.Controls.Add(footer, 0, 2);
            ResizeWorkspace();
            canProtocols.SelectedIndexChanged += delegate { ChangeCanProtocol(); };
        }
        bool resizingWorkspace;
        TableLayoutPanel connectionHub;

        void ResizeWorkspace()
        {
            if (resizingWorkspace || workspace.Width < 32) return;
            resizingWorkspace = true;
            try
            {
                if (connectionProfile != null) ResizeConnectionHub();
                if (!workspace.Panel1Collapsed)
                {
                    int gap = DisplayLayout.Pixels(10, LayoutDpi);
                    int space = Math.Max(0, workspace.Width - gap);
                    var limits = DisplayLayout.PaneMinimums(space, LayoutDpi);
                    int split = Math.Max(limits.Width, Math.Min(space - limits.Height,
                        DisplayLayout.Pixels(preferredSidebarWidth, LayoutDpi)));
                    if (workspace.Panel1MinSize != limits.Width || workspace.Panel2MinSize != limits.Height ||
                        workspace.SplitterWidth != gap || workspace.SplitterDistance != split)
                    {
                        workspace.SuspendLayout();
                        try
                        {
                            workspace.Panel1MinSize = workspace.Panel2MinSize = 0;
                            workspace.SplitterWidth = gap;
                            workspace.SplitterDistance = split;
                            workspace.Panel1MinSize = limits.Width;
                            workspace.Panel2MinSize = limits.Height;
                        } finally { workspace.ResumeLayout(); }
                    }
                    ResizeLeftPanels();
                }
            }
            finally { resizingWorkspace = false; }
        }

        TableLayoutPanel connectionRoot;
        Control connectionProfile, canBadge, usartBadge;
        ConnectionStrip canConnection;
        Action<int> resizeCanConnectionFields;
        bool tallConnectionHub;

        void ResizeConnectionFields(int dpi)
        {
            if (resizeCanConnectionFields != null) resizeCanConnectionFields(dpi);
            previewToggle.SetBounds(DisplayLayout.Pixels(8, dpi), DisplayLayout.Pixels(3, dpi),
                DisplayLayout.Pixels(150, dpi), DisplayLayout.Pixels(25, dpi));
            previewToggle.Parent.Padding = new Padding(DisplayLayout.Pixels(12, dpi), DisplayLayout.Pixels(30, dpi),
                DisplayLayout.Pixels(12, dpi), DisplayLayout.Pixels(4, dpi));
        }
        int canConnectionHeight, usartConnectionHeight;

        void ResizeConnectionHub()
        {
            bool tall = workspace.Width < DisplayLayout.Pixels(760, LayoutDpi);
            bool compact = workspace.Width < DisplayLayout.Pixels(940, LayoutDpi);
            connectionHub.SuspendLayout();
            try
            {
                if (tallConnectionHub != tall)
                {
                    tallConnectionHub = tall;
                    connectionHub.SetRowSpan(connectionProfile, tall ? 1 : 2);
                    connectionHub.SetColumnSpan(connectionProfile, tall ? 3 : 1);
                    connectionHub.SetCellPosition(canBadge, new TableLayoutPanelCellPosition(tall ? 0 : 1, tall ? 1 : 0));
                    connectionHub.SetCellPosition(usartBadge, new TableLayoutPanelCellPosition(tall ? 0 : 1, tall ? 2 : 1));
                    connectionHub.SetCellPosition(canConnection, new TableLayoutPanelCellPosition(tall ? 1 : 2, tall ? 1 : 0));
                    connectionHub.SetCellPosition(usart.ConnectionBar, new TableLayoutPanelCellPosition(tall ? 1 : 2, tall ? 2 : 1));
                    connectionHub.SetColumnSpan(canConnection, tall ? 4 : 1);
                    connectionHub.SetColumnSpan(usart.ConnectionBar, tall ? 4 : 1);
                    connectionHub.SetRowSpan(globalStop, tall ? 1 : 2);
                    connectionHub.SetRowSpan(controlPanelButton, tall ? 1 : 2);
                    canConnectionHeight = usartConnectionHeight = 0;
                }
                ResizeHubColumn(0, tall ? 76 : compact ? 96 : 98);
                ResizeHubColumn(1, tall ? 0 : compact ? 76 : 82);
                ResizeHubColumn(3, 86);
                ResizeHubColumn(4, 84);
                MeasureConnectionRows();
            }
            finally { connectionHub.ResumeLayout(); }
        }

        void ResizeHubColumn(int index, int logical)
        {
            int width = DisplayLayout.Pixels(logical, LayoutDpi);
            if (connectionHub.ColumnStyles[index].Width != width) connectionHub.ColumnStyles[index].Width = width;
        }

        void MeasureConnectionRows()
        {
            int normal = DisplayLayout.Pixels(34, LayoutDpi);
            int canHeight = Math.Max(normal, canConnectionHeight);
            int usartHeight = Math.Max(normal, usartConnectionHeight);
            int titleHeight = tallConnectionHub ? DisplayLayout.Pixels(46, LayoutDpi) : 0;
            float required = titleHeight + canHeight + usartHeight + connectionHub.Padding.Vertical + connectionHub.Margin.Vertical;
            float first = tallConnectionHub ? titleHeight : canHeight;
            float second = tallConnectionHub ? canHeight : usartHeight;
            float third = tallConnectionHub ? usartHeight : 0;
            if (connectionHub.RowStyles[0].Height != first) connectionHub.RowStyles[0].Height = first;
            if (connectionHub.RowStyles[1].Height != second) connectionHub.RowStyles[1].Height = second;
            if (connectionHub.RowStyles[2].Height != third) connectionHub.RowStyles[2].Height = third;
            if (connectionRoot.RowStyles[0].Height != required) connectionRoot.RowStyles[0].Height = required;
        }
        // Hidden tabs can miss WinForms scaling. Recompute from the current font and DPI
        // before sizing the scrollable left panel, including wrapped help and frame text.
        void FitSettingsGrid(TableLayoutPanel grid, int width)
        {
            bool can = grid == canSettingsGrid;
            if (!can && grid != settingHint.Parent) return;
            int dpi = LayoutDpi;
            int gap = DisplayLayout.Pixels(8, dpi);
            int column = 0;
            foreach (Control c in grid.Controls)
                if (c is Label && grid.GetColumn(c) == 0 && grid.GetColumnSpan(c) == 1)
                    column = Math.Max(column, TextRenderer.MeasureText(c.Text, c.Font).Width + gap);
            column = Math.Min(column, width / 2);
            grid.SuspendLayout();
            try
            {
                grid.ColumnStyles[0].Width = column;
                if (!can)
                {
                    bool changeId = SelectedSettingKind == SettingKind.ChangeId;
                    foreach (Control c in grid.Controls)
                        if (grid.GetRow(c) == 1) c.Visible = changeId;
                    executeSetting.Text = changeId ? "修改 ID" : SelectedSettingKind == SettingKind.SetZero ? "设置零点" : "发送查询";
                    var actions = (TableLayoutPanel)executeSetting.Parent;
                    actions.ColumnStyles[1].Width = SelectedProtocol.Fd ? 42 : 0;
                    actions.ColumnStyles[0].Width = SelectedProtocol.Fd ? 58 : 100;
                    settingResult.Parent.Padding = new Padding(gap);
                }
                Label hint = can ? canSettingsHint : settingHint;
                Func<Label, int, int> height = (label, available) =>
                    TextRenderer.MeasureText(label.Text, label.Font,
                        new Size(Math.Max(1, available - label.Margin.Horizontal - label.Padding.Horizontal - gap), int.MaxValue),
                        TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height +
                        label.Padding.Vertical + label.Margin.Vertical + gap;
                int row = Math.Max(DisplayLayout.Pixels(36, dpi), grid.Font.Height + gap * 2);
                for (int i = 0; i < grid.RowCount - 1; i++)
                {
                    int size = row;
                    if (!can && i == 1 && SelectedSettingKind != SettingKind.ChangeId) size = 0;
                    else if (!can && i == 4) size = grid.Font.Height + gap;
                    else if (i == grid.GetRow(hint)) size = height(hint, width);
                    else if (can && i == 0) size = Math.Max(row, height(canFrameFormat, width - column));
                    else if (can && grid.RowStyles[i].Height == 0) continue;
                    else if (can && i == 8) size += gap;
                    if (grid.RowStyles[i].Height != size) grid.RowStyles[i].Height = size;
                }
            }
            finally { grid.ResumeLayout(); }
        }

        void FitCardTitle(Control panel)
        {
            var card = panel as CardPanel;
            if (card == null || string.IsNullOrEmpty(card.Title)) return;
            int side = DisplayLayout.Pixels(12, LayoutDpi);
            int top = Math.Max(DisplayLayout.Pixels(38, LayoutDpi), card.TitleFont.Height + DisplayLayout.Pixels(16, LayoutDpi));
            card.Padding = new Padding(side, top, side, DisplayLayout.Pixels(9, LayoutDpi));
        }

        void ResizeLeftPanels()
        {
            if (resizingLeftPanels || workspace.Panel1Collapsed || feedbackCard == null ||
                tabs.SelectedTab == null || preview.Parent == null || tabs.SelectedTab.Controls.Count == 0) return;
            Control card = tabs.SelectedTab.Controls[0]; TableLayoutPanel grid = null;
            foreach (Control child in card.Controls) if (child is TableLayoutPanel) { grid = (TableLayoutPanel)child; break; }
            if (grid == null) return;
            int scrollbar = DisplayLayout.Pixels(17, LayoutDpi);
            int width = workspace.Panel1.ClientSize.Width + (workspace.Panel1.VerticalScroll.Visible ? scrollbar : 0);
            int height = workspace.Panel1.ClientSize.Height;
            string key = width + "|" + height + "|" + tabs.SelectedIndex + "|" + previewExpanded + "|" +
                LayoutDpi + "|" + inputHint.Text + "|" + preview.Text + "|" + preview.Font.Size + "|" + modes.SelectedIndex + "|" + waveChoice.SelectedIndex +
                "|" + settingHint.Text + "|" + canSettingsHint.Text + "|" + canFrameFormat.Text + "|" + connectionType.SelectedIndex + "|" + settings.SelectedIndex;
            if (key == leftLayoutKey || width < 120 || height < 1) return;
            resizingLeftPanels = true;
            try {
                FitCardTitle(card);
                FitCardTitle(feedbackCard);
                float scale = LayoutDpi / 96f;
                Func<int, Size> measure = delegate(int available) {
                    int contentWidth = Math.Max(100, available - (tabs.Width - tabs.DisplayRectangle.Width) - card.Padding.Horizontal - grid.Margin.Horizontal);
                    if (grid == meterGrid) FitMeterStatus(contentWidth);
                    FitSettingsGrid(grid, contentWidth);
                    float rows = 0;
                    if (grid == motionGrid) {
                        for (int row = 0; row < motionGrid.RowCount - 1; row++) rows += MotionRowHeight(row);
                    } else foreach (RowStyle row in grid.RowStyles) if (row.SizeType == SizeType.Absolute) rows += row.Height;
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
                int feedbackHeight = FeedbackRows * DisplayLayout.Pixels(22, LayoutDpi) +
                    feedbackCard.Padding.Vertical + feedbackCard.Margin.Vertical;
                Size needed = measure(width);
                if (needed.Width + needed.Height + feedbackHeight > height) needed = measure(width - scrollbar);
                int contentHeight = needed.Width + needed.Height + feedbackHeight;
                workspace.Panel1.SuspendLayout(); leftContent.SuspendLayout();
                try {
                    if (grid == motionGrid) {
                        int desired = DisplayLayout.Pixels(136, LayoutDpi);
                        foreach (Control field in motionGrid.Controls)
                        {
                            var caption = field as Label;
                            if (caption == null || motionGrid.GetColumnSpan(caption) != 1 ||
                                motionGrid.GetColumn(caption) != 0 || MotionRowHeight(motionGrid.GetRow(caption)) == 0) continue;
                            int captionWidth = TextRenderer.MeasureText(caption.Text, caption.Font, Size.Empty,
                                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width + DisplayLayout.Pixels(5, LayoutDpi);
                            desired = Math.Max(desired, captionWidth);
                        }
                        int gridWidth = Math.Min(motionGrid.ClientSize.Width, width - card.Padding.Horizontal - scrollbar);
                        int labelWidth = Math.Min(desired, Math.Max(1, gridWidth - DisplayLayout.Pixels(76, LayoutDpi)));
                        if (motionGrid.ColumnStyles[0].Width != labelWidth) motionGrid.ColumnStyles[0].Width = labelWidth;
                        for (int row = 0; row < motionGrid.RowCount - 1; row++) motionGrid.RowStyles[row].Height = MotionRowHeight(row);
                    }
                    if (leftContent.RowStyles[0].Height != needed.Width) leftContent.RowStyles[0].Height = needed.Width;
                    if (leftContent.RowStyles[1].Height != feedbackHeight) leftContent.RowStyles[1].Height = feedbackHeight;
                    if (leftContent.RowStyles[2].Height != needed.Height) leftContent.RowStyles[2].Height = needed.Height;
                    int leftHeight = System.Math.Max(height, contentHeight);
                    if (leftContent.Height != leftHeight) leftContent.Height = leftHeight;
                } finally { leftContent.ResumeLayout(); workspace.Panel1.ResumeLayout(); }
                leftLayoutKey = key;
            } finally { resizingLeftPanels = false; }
        }
        float MotionRowHeight(int row)
        {
            float scale = LayoutDpi / 96f;
            if (row == 2) return modes.SelectedIndex == 1 && SelectedWave == MotionWaveKind.None ? 26 * scale : 0;
            if (row == 3) return modes.SelectedIndex == 1 ? 30 * scale : 0;
            if (row == 4) return modes.SelectedIndex <= 1 ? 30 * scale : 0;
            if (row >= 5 && row <= 8) return modes.SelectedIndex == 3 ? 30 * scale : 0;
            if (row == WaveChoiceRow) return WaveSupported ? 30 * scale : 0;
            if (row == WaveFrequencyRow) return SelectedWave == MotionWaveKind.Sine || SelectedWave == MotionWaveKind.Square ? 30 * scale : 0;
            if (row >= WaveRiseRow && row <= WaveFallRow) return SelectedWave == MotionWaveKind.Trapezoid ? 30 * scale : 0;
            return (row == ReferenceStatusRow ? 24 : row == StartMotionRow ? 34 : row == MotionActionsRow ? 32 : 30) * scale;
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
                ColumnCount = 5, RowCount = 3, BackColor = UiTheme.Surface,
                Margin = new Padding(0, 0, 0, 6), Padding = new Padding(6, 3, 6, 3) };
            connectionHub = hub;
            connectionRoot = root;
            hub.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 98));
            hub.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 82));
            hub.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            hub.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 86));
            hub.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 84));
            hub.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            hub.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            hub.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));
            hub.Paint += delegate(object sender, PaintEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                var bounds = new Rectangle(1, 1, hub.Width - 2, hub.Height - 3);
                using (var path = UiTheme.RoundedPath(bounds, UiTheme.RadiusCard))
                using (var pen = new Pen(UiTheme.Border, 1f))
                    g.DrawPath(pen, path);
            };

            canBadge = ConnectionLampBadge("CAN", canDot, UiTheme.CanBadgeFg, UiTheme.CanBadgeBg);
            usartBadge = ConnectionLampBadge("USART", usart.ConnectionDot, UiTheme.UsartBadgeFg, UiTheme.UsartBadgeBg);
            hub.Controls.Add(canBadge, 1, 0);
            hub.Controls.Add(usartBadge, 1, 1);
            help.SetToolTip(usart.ConnectionDot, "USART：灰色未连接，橙色正在连接，绿色接收源运行中，红色连接或接收失败。");
            hub.Controls.Add(usart.ConnectionBar, 2, 1);
            usart.SetSamplingHelp(help);
            root.Controls.Add(hub, 0, 0);
            usart.ConnectionBar.RowsMeasured += delegate(int height) { usartConnectionHeight = height; MeasureConnectionRows(); };
            var strip = new ConnectionStrip { Name = "CanConnectionBar", Dock = DockStyle.Fill,
                WrapContents = true, Margin = Padding.Empty, Padding = Padding.Empty, BackColor = UiTheme.Surface };
            canConnection = strip;
            strip.RowsMeasured += delegate(int height) { canConnectionHeight = height; MeasureConnectionRows(); };
            hub.Controls.Add(strip, 2, 0);
            canProtocols.DropDownStyle = ComboBoxStyle.DropDownList;
            canProtocols.Items.AddRange(new object[] { "CANFD", "CAN2.0" });
            canProtocols.SelectedIndex = 0;
            var motorChoice = Choice(canProtocols); motorChoice.Name = "ProtocolChoice";
            motorChoice.Margin = new Padding(2, 2, 8, 2); hub.Controls.Add(motorChoice, 0, 0); hub.SetRowSpan(motorChoice, 2);
            connectionProfile = motorChoice;
            help.SetToolTip(canProtocols, "选择通信协议；断开 CAN 后可以切换。");
            connectionType.DropDownStyle = ports.DropDownStyle = ComboBoxStyle.DropDownList;
            connectionType.Items.AddRange(new object[] { "CANFD分析仪", "实际适配器", "模拟演示" }); connectionType.SelectedIndex = CanFdAdapter;
            help.SetToolTip(connectionType, "实际适配器使用 CANable 串口。CANFD分析仪使用 USB 驱动。模拟演示不连接硬件。");
            connectionType.Width = 160;
            var adapterChoice = ConnectionStrip.FlowChoice(connectionType);
            ButtonStyle(connect, "连接", UiTheme.Accent); UiButton.ToolbarSize(connect); connect.Click += delegate { ConnectClick(); };
            strip.Controls.Add(connect);
            strip.Controls.Add(adapterChoice);
            var serial = new FlowLayoutPanel { Size = new Size(206, 34), WrapContents = false, Margin = Padding.Empty };
            ports.Width = 112;
            var portChoice = ConnectionStrip.FlowChoice(ports);
            serial.Controls.Add(portChoice);
            usbChoice.Items.AddRange(new object[] { "CAN1", "CAN2" });
            usbChoice.SelectedIndex = 0;
            help.SetToolTip(usbChoice, "按接线选择 CAN1 或 CAN2，也可点击「检测」查找电机通道。");
            var usbField = ConnectionStrip.FlowChoice(usbChoice);
            portChoice.Visible = false; serial.Controls.Add(usbField); strip.Controls.Add(serial);
            refresh.Text = "检测"; UiButton.ToolbarSize(refresh);
            refresh.Click += delegate {
                if (connectionType.SelectedIndex == CanFdAdapter) { DetectCan(); return; }
                RefreshPorts();
                if (connectionType.SelectedIndex == SerialAdapter && SerialDiscovery.Show(this, ports, CanConnectionSettings.SerialRates[canSerial.SelectedIndex],
                    ProbeKind.Can, p => usart.UsesSerialPort(p) || MeterUsesPort(p))) DetectCan();
            }; serial.Controls.Add(refresh);
            jointId.Minimum = 1; jointId.Maximum = 255; jointId.Value = 1;
            var detail = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = false, Margin = Padding.Empty };
            strip.Controls.Add(detail);
            var idField = new Panel { Size = new Size(176, 34), Margin = Padding.Empty };
            var idCaption = LabelFor("ID"); idCaption.Dock = DockStyle.None;
            var idInput = new IdInputPanel(jointId) { Dock = DockStyle.None, Margin = Padding.Empty, Padding = new Padding(8, 0, 0, 0) };
            idField.Controls.Add(idCaption); idField.Controls.Add(idInput);
            Action alignId = delegate {
                Rectangle bounds = usart.CanIdInputBounds;
                int inset = DisplayLayout.Pixels(6, LayoutDpi);
                idInput.SetBounds(bounds.Left, DisplayLayout.Pixels(2, LayoutDpi), bounds.Width, bounds.Height);
                idCaption.SetBounds(inset, 0, Math.Max(1, bounds.Left - inset * 2), idField.ClientSize.Height);
            };
            idField.Layout += delegate { alignId(); };
            help.SetToolTip(jointId, "目标关节 ID（十进制，1～255）"); detail.Controls.Add(idField);
            query.Text = "查询 ID"; UiButton.ToolbarSize(query); query.Click += delegate { tabs.SelectedIndex = 1; settings.SelectedIndex = 0; ExecuteSettingClick(); }; detail.Controls.Add(query);
            controlPanelButton.Text = "收起面板"; UiButton.ToolbarSize(controlPanelButton);
            controlPanelButton.Click += delegate {
                bool show = workspace.Panel1Collapsed;
                if (show && canCurvesExpanded && monitorTabs.SelectedIndex == 0) curves.SetExpanded(false);
                SetControlPanelVisible(show);
            };
            controlPanelButton.Dock = DockStyle.Fill; controlPanelButton.Margin = new Padding(2);
            hub.Controls.Add(controlPanelButton, 3, 0); hub.SetRowSpan(controlPanelButton, 2);
            Action fitDetail = delegate
            {
                int available = strip.ClientSize.Width;
                if (available < 1) return;
                int preferred = idField.Width + query.Width + query.Margin.Horizontal;
                bool wrap = preferred > available;
                if (detail.WrapContents != wrap) detail.WrapContents = wrap;
                Size maximum = wrap ? new Size(available, 0) : Size.Empty;
                if (detail.MaximumSize != maximum) detail.MaximumSize = maximum;
            };
            strip.SizeChanged += delegate { fitDetail(); };
            resizeCanConnectionFields = delegate(int dpi)
            {
                strip.SuspendLayout(); serial.SuspendLayout(); detail.SuspendLayout();
                try
                {
                    ConnectionStrip.SizeField(adapterChoice, 160, dpi);
                    ConnectionStrip.SizeField(portChoice, 112, dpi);
                    ConnectionStrip.SizeField(usbField, 112, dpi);
                    foreach (Button button in new[] { refresh, query, connect })
                        UiButton.ResizeToolbar(button, dpi);
                    serial.Size = new Size(portChoice.Width + portChoice.Margin.Horizontal + refresh.Width + refresh.Margin.Horizontal,
                        DisplayLayout.Pixels(34, dpi));
                    fitDetail();
                }
                finally { detail.ResumeLayout(); serial.ResumeLayout(); strip.ResumeLayout(); }
            };
            ButtonStyle(globalStop, "停止并禁能\r\nEsc", UiTheme.Danger);
            globalStop.Click += delegate { RequestStop(); };
            hub.Controls.Add(globalStop, 4, 0); hub.SetRowSpan(globalStop, 2);
            usart.ConnectionBar.Layout += delegate {
                int width = usart.CanIdInputBounds.Right + portChoice.Margin.Right;
                if (width > 0)
                {
                    Size preferred = new Size(width, DisplayLayout.Pixels(34, LayoutDpi));
                    if (idField.Size != preferred) idField.Size = preferred;
                }
                fitDetail();
                alignId();
            };
            connectionType.SelectedIndexChanged += delegate {
                bool usb = connectionType.SelectedIndex == CanFdAdapter;
                portChoice.Visible = !usb; usbField.Visible = usb;
                refresh.Text = usb ? "检测" : "查找";
                refresh.Enabled = connectionType.SelectedIndex != DemoAdapter && state == SessionState.Disconnected && !detectingCan;
                ports.Enabled = connectionType.SelectedIndex == SerialAdapter && state == SessionState.Disconnected;
                if (canSettingsGrid != null) UpdateCanSettingsControls(state == SessionState.Disconnected);
                if (tabs.SelectedIndex == 2) ResizeLeftPanels();
            };
            jointId.ValueChanged += delegate { ClearFeedback(); UpdatePreview(); UpdateControls(); };
        }
        Panel ConnectionLampBadge(string caption, StatusDot dot, Color foreground, Color background)
        {
            var badge = new BufferedPanel { Dock = DockStyle.Fill, BackColor = background,
                Font = LayoutFont(LayoutDpi, true), Margin = new Padding(0, 2, 6, 2) };
            badge.Controls.Add(dot);
            badge.Layout += delegate { dot.SetBounds(DisplayLayout.Pixels(6, DisplayLayout.DpiFor(badge)), (badge.Height - dot.Height) / 2, dot.Width, dot.Height); };
            badge.Paint += delegate(object sender, PaintEventArgs e) {
                int left = dot.Right + DisplayLayout.Pixels(3, DisplayLayout.DpiFor(badge));
                TextRenderer.DrawText(e.Graphics, caption, badge.Font, new Rectangle(left, 0, Math.Max(1, badge.Width - left), badge.Height), foreground,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            };
            return badge;
        }
        void BuildMotionTab()
        {
            var tab = new TabPage("运动控制") { BackColor = UiTheme.AppBackground, Padding = new Padding(0) }; tabs.TabPages.Add(tab);
            var card = Card("控制参数"); card.Margin = new Padding(0); card.Padding = new Padding(12, 30, 12, 6); tab.Controls.Add(card);
            motionGrid.Dock = DockStyle.Fill; motionGrid.ColumnCount = 2; motionGrid.RowCount = MotionHintRow + 1;
            motionGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 136)); motionGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < MotionHintRow; i++) motionGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            motionGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            modes.DropDownStyle = ComboBoxStyle.DropDownList; modes.Items.AddRange(new object[] { "速度模式", "位置模式", "电流模式", "力位混合模式" }); modes.SelectedIndex = 0;
            motionGrid.Controls.Add(LabelFor("控制模式"), 0, 0); motionGrid.Controls.Add(Choice(modes), 1, 0);
            targetLabel.Dock = DockStyle.Fill; targetLabel.Margin = Padding.Empty; targetLabel.TextAlign = ContentAlignment.MiddleLeft; targetLabel.AutoEllipsis = true;
            motionGrid.Controls.Add(targetLabel, 0, 1); motionGrid.Controls.Add(Edit(target, "0"), 1, 1);
            var copyRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = new Padding(0) };
            copyRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            copyRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); copyRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 140));
            var copyHint = LabelFor("只填值，不发送"); copyHint.ForeColor = UiTheme.Muted; copyRow.Controls.Add(copyHint, 0, 0);
            usePosition.Text = "填入当前角度"; usePosition.Dock = DockStyle.Fill; usePosition.Margin = new Padding(2, 0, 2, 2); usePosition.Click += delegate { CopyFeedbackAngle(); }; copyRow.Controls.Add(usePosition, 1, 0);
            help.SetToolTip(usePosition, "把 500 ms 内收到的输出轴角度填入输入框；只填值，不修改零点。运行中在输入框按 Enter 或点击应用新目标；空闲时点击开始发送。");
            motionGrid.Controls.Add(copyRow, 0, 2); motionGrid.SetColumnSpan(copyRow, 2);
            motionGrid.Controls.Add(LabelFor("轴速度上限 (rpm)"), 0, 3); motionGrid.Controls.Add(Edit(speedLimit, "1"), 1, 3);
            motionGrid.Controls.Add(LabelFor("Iq 参考限幅 (A)"), 0, 4); motionGrid.Controls.Add(Edit(currentLimit, "1"), 1, 4);
            motionGrid.Controls.Add(LabelFor("KP"), 0, 5); motionGrid.Controls.Add(Edit(hybridKp, "0"), 1, 5);
            motionGrid.Controls.Add(LabelFor("KD"), 0, 6); motionGrid.Controls.Add(Edit(hybridKd, "0"), 1, 6);
            motionGrid.Controls.Add(LabelFor("速度参考 (rpm)"), 0, 7); motionGrid.Controls.Add(Edit(hybridSpeed, "0"), 1, 7);
            help.SetToolTip(hybridSpeed, "速度误差由 KD 加权，与 KP 加权的位置误差和前馈一起作用。");
            motionGrid.Controls.Add(LabelFor("前馈"), 0, 8); motionGrid.Controls.Add(Edit(hybridFeed, "0"), 1, 8);
            motionGrid.Controls.Add(LabelFor("运行时长 (s)"), 0, 9); motionGrid.Controls.Add(Edit(duration, "0"), 1, 9); help.SetToolTip(duration, "0 表示持续运行，最大 3600 秒。");
            frequencies.DropDownStyle = ComboBoxStyle.DropDownList; frequencies.Items.AddRange(new object[] { "20 Hz", "25 Hz", "50 Hz", "100 Hz", "200 Hz" }); frequencies.SelectedIndex = 2;
            motionGrid.Controls.Add(LabelFor("发送频率"), 0, 10); motionGrid.Controls.Add(Choice(frequencies), 1, 10);
            BuildWaveFields();
            referenceStatus.Text = "运行中按 Enter 应用新目标";
            referenceStatus.Dock = DockStyle.Fill; referenceStatus.TextAlign = ContentAlignment.MiddleLeft;
            referenceStatus.AutoEllipsis = true; referenceStatus.ForeColor = UiTheme.Accent;
            motionGrid.Controls.Add(referenceStatus, 0, ReferenceStatusRow); motionGrid.SetColumnSpan(referenceStatus, 2);
            foreach (TextBox input in new TextBox[] { target, speedLimit, currentLimit, hybridKp, hybridKd, hybridSpeed, hybridFeed })
                help.SetToolTip(input, "运行中按 Enter 应用当前目标和限幅，也可点击应用新目标。编辑数值不会自动发送，空闲时需点击开始发送。");
            ButtonStyle(start, "开始发送 · 自动使能", UiTheme.Accent); start.Click += delegate { StartClick(); }; motionGrid.Controls.Add(start, 0, StartMotionRow); motionGrid.SetColumnSpan(start, 2);
            var actions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = new Padding(0) };
            actions.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            ButtonStyle(apply, "应用新目标", UiTheme.NeutralDark); ButtonStyle(stop, "停止并禁能", UiTheme.Danger);
            apply.Click += delegate { ApplyClick(); }; stop.Click += delegate { RequestStop(); }; actions.Controls.Add(apply, 0, 0); actions.Controls.Add(stop, 1, 0);
            motionGrid.Controls.Add(actions, 0, MotionActionsRow); motionGrid.SetColumnSpan(actions, 2);
            inputHint.Dock = DockStyle.Fill; inputHint.ForeColor = UiTheme.Muted; inputHint.Margin = Padding.Empty; inputHint.Padding = new Padding(0, 4, 0, 0); motionGrid.Controls.Add(inputHint, 0, MotionHintRow); motionGrid.SetColumnSpan(inputHint, 2); card.Controls.Add(motionGrid);
            foreach (TextBox box in new TextBox[] { target, speedLimit, currentLimit, hybridKp, hybridKd, hybridSpeed, hybridFeed }) box.TextChanged += delegate { ReferenceEdited(); };
            foreach (ReferenceTextBox box in new ReferenceTextBox[] { target, speedLimit, currentLimit, hybridKp, hybridKd, hybridSpeed, hybridFeed }) box.ApplyRequested += delegate { EnterReference(); };
            duration.TextChanged += delegate { UpdatePreview(); };
            frequencies.SelectedIndexChanged += delegate { UpdatePreview(); };
            modes.SelectedIndexChanged += delegate {
                UpdateWaveChoices(); curves.SetMode((MotionMode)modes.SelectedIndex);
                ResetMotionReferences();
                UpdatePreview(); UpdateControls(); ShowSentReference();
            };
            UpdateModeRows();
        }
        void UpdateModeRows()
        {
            if (motionGrid.RowStyles.Count <= MotionHintRow) return;
            if (lastModeRows == modes.SelectedIndex && lastWaveRows == waveChoice.SelectedIndex) return;
            lastModeRows = modes.SelectedIndex; lastWaveRows = waveChoice.SelectedIndex;
            for (int row = 0; row < MotionHintRow; row++) motionGrid.RowStyles[row].Height = MotionRowHeight(row);
            foreach (Control child in motionGrid.Controls)
                child.Visible = motionGrid.RowStyles[motionGrid.GetRow(child)].Height > 0;
        }
        void BuildSettingsTab()
        {
            var tab = new TabPage("查询与设置") { BackColor = UiTheme.AppBackground, Padding = new Padding(0) }; tabs.TabPages.Add(tab);
            var card = Card("关节设置"); card.Margin = new Padding(0); tab.Controls.Add(card);
            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 6 };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 108)); grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (int height in new int[] { 38, 38, 76, 40, 28 }) grid.RowStyles.Add(new RowStyle(SizeType.Absolute, height)); grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            settings.DropDownStyle = ComboBoxStyle.DropDownList; PopulateSettingChoices();
            grid.Controls.Add(LabelFor("操作类型"), 0, 0); grid.Controls.Add(Choice(settings), 1, 0);
            newId.Minimum = 1; newId.Maximum = 255; newId.Value = 2;
            grid.Controls.Add(LabelFor("新 ID"), 0, 1); grid.Controls.Add(new IdInputPanel(newId), 1, 1);
            settingHint.Dock = DockStyle.Fill; settingHint.ForeColor = UiTheme.Muted; settingHint.Padding = new Padding(0, 6, 0, 0); grid.Controls.Add(settingHint, 0, 2); grid.SetColumnSpan(settingHint, 2);
            var actions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
            actions.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            ButtonStyle(executeSetting, "发送查询", UiTheme.Accent);
            executeSetting.Click += delegate { ExecuteSettingClick(); };
            ButtonStyle(firmwareUpgradeButton, "固件升级", UiTheme.Surface);
            firmwareUpgradeButton.ForeColor = UiTheme.Ink;
            firmwareUpgradeButton.Click += delegate { FirmwareUpgradeClick(); };
            actions.Controls.Add(executeSetting, 0, 0);
            actions.Controls.Add(firmwareUpgradeButton, 1, 0);
            grid.Controls.Add(actions, 0, 3); grid.SetColumnSpan(actions, 2);
            var label = LabelFor("操作结果"); label.ForeColor = UiTheme.Ink;
            grid.Controls.Add(label, 0, 4); grid.SetColumnSpan(label, 2);
            settingResult.Multiline = true; settingResult.ReadOnly = true; settingResult.Dock = DockStyle.Fill; settingResult.ScrollBars = ScrollBars.Vertical;
            settingResult.BackColor = UiTheme.SurfaceHover; settingResult.BorderStyle = BorderStyle.None; settingResult.ForeColor = UiTheme.InkSecondary;
            settingResult.Text = "连接后可查询关节信息。";
            var resultBox = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.SurfaceHover, Margin = new Padding(2) };
            resultBox.Controls.Add(settingResult);
            grid.Controls.Add(resultBox, 0, 5); grid.SetColumnSpan(resultBox, 2); card.Controls.Add(grid);
            settings.SelectedIndexChanged += delegate { UpdatePreview(); UpdateControls(); }; newId.ValueChanged += delegate { UpdatePreview(); UpdateControls(); };
        }
        void BuildPreview()
        {
            var card = Card(""); card.Margin = new Padding(0); leftContent.Controls.Add(card, 0, 2);
            card.Padding = new Padding(12, 30, 12, 4);
            previewToggle.Text = "发送预览  ▾"; previewToggle.SetBounds(8, 3, 150, 25);
            previewToggle.FlatStyle = FlatStyle.Flat; previewToggle.FlatAppearance.BorderSize = 0; previewToggle.TextAlign = ContentAlignment.MiddleLeft;
            previewToggle.ForeColor = UiTheme.Ink; previewToggle.BackColor = UiTheme.Surface; previewToggle.Click += delegate { SetPreviewExpanded(!previewExpanded); };
            card.Controls.Add(previewToggle);
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = new Padding(0) };
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            preview.Multiline = true; preview.ReadOnly = true; preview.Dock = DockStyle.Fill; preview.ScrollBars = ScrollBars.None; preview.BorderStyle = BorderStyle.None;
            preview.BackColor = UiTheme.Surface; preview.ForeColor = UiTheme.Ink; preview.Font = LayoutFont(LayoutDpi, false, true); layout.Controls.Add(preview, 0, 0);
            copy.Text = "复制发送预览"; copy.Dock = DockStyle.Fill; copy.AutoSize = true; copy.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            copy.MinimumSize = new Size(0, (int)Math.Ceiling(30 * LayoutDpi / 96f)); copy.Padding = new Padding(8, 2, 8, 2);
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
            controlPanelVisible = value;
            UpdateControlPanelVisibility();
        }
        void UpdateControlPanelVisibility()
        {
            bool visible = controlPanelVisible && !(canCurvesExpanded && monitorTabs.SelectedIndex == 0);
            if (workspace.Panel1Collapsed != !visible) workspace.Panel1Collapsed = !visible;
            controlPanelButton.Text = visible ? "收起面板" : "控制面板";
            if (visible) ResizeWorkspace();
        }
        void BuildFeedback()
        {
            feedbackCard = Card("实时反馈");
            feedbackCard.Name = "CanFeedbackCard";
            feedbackCard.Padding = new Padding(12, 26, 12, 6);
            feedbackCard.Margin = new Padding(0, 0, 0, 4);
            var layout = new TableLayoutPanel {
                Dock = DockStyle.Fill, ColumnCount = 2, RowCount = FeedbackRows, Margin = Padding.Empty
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Label[] values = { feedbackPosition, feedbackSpeed, feedbackIq, feedbackMode, feedbackFault, feedbackTemperature, positionError };
            string[] captions = { "输出轴角度 (°)", "输出轴转速 (rpm)", "Iq (A)", "模式", "故障", "电机 / MOS", "位置误差" };
            for (int row = 0; row < FeedbackRows; row++)
            {
                layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / FeedbackRows));
                var caption = LabelFor(captions[row]);
                caption.ForeColor = UiTheme.Muted;
                caption.AutoSize = true;
                caption.Margin = new Padding(0, 0, 6, 0);
                layout.Controls.Add(caption, 0, row);
                var value = values[row];
                value.Text = row < 3 ? "— / —" : "—";
                value.Dock = DockStyle.Fill;
                value.Margin = Padding.Empty;
                value.AutoEllipsis = true;
                value.TextAlign = ContentAlignment.MiddleLeft;
                value.ForeColor = row < 3 ? UiTheme.Muted : UiTheme.InkSecondary;
                layout.Controls.Add(value, 1, row);
            }
            feedbackCard.Controls.Add(layout);
            leftContent.Controls.Add(feedbackCard, 0, 1);
        }
        void BuildMonitoring()
        {
            monitorTabs.Dock = DockStyle.Fill; monitorTabs.Margin = new Padding(0); monitorTabs.Padding = new Point(16, 7);
            var curvePage  = new TabPage("实时曲线")  { BackColor = UiTheme.Surface,       Padding = new Padding(0) };
            var logPage    = new TabPage("通信日志")  { BackColor = UiTheme.Surface,       Padding = new Padding(0) };
            var usartPage  = new TabPage("USART 数据") { BackColor = UiTheme.Surface,      Padding = new Padding(0) };
            monitorTabs.TabPages.Add(curvePage); monitorTabs.TabPages.Add(logPage); curvePage.Controls.Add(curves);
            monitorTabs.TabPages.Add(usartPage); usartPage.Controls.Add(usart);
            workspace.Panel2.Controls.Add(monitorTabs); BuildLog(logPage);
            monitorTabs.SelectedIndexChanged += delegate { if (curves.Visible) curves.RefreshPlots(); };
        }
        void BuildLog(TabPage page)
        {
            var card = Card(""); card.Margin = new Padding(0); card.Padding = new Padding(8); page.Controls.Add(card);
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            card.Controls.Add(layout);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.RightToLeft, WrapContents = true, Margin = new Padding(0, 0, 0, 4) };
            followLog.Text = "跟随最新"; followLog.Checked = true;
            var clear = new MotorHost.UiButton { Text = "清空", TextAlign = ContentAlignment.MiddleCenter };
            UiButton.ToolbarSize(clear, 64);
            clear.ForeColor = UiTheme.InkSecondary;
            clear.Click += delegate { ClearLog(); };
            canAutoLog.Text = "CAN 自动存盘"; usartAutoLog.Text = "USART 自动存盘";
            actions.Controls.Add(clear);
            foreach (var option in new[] { followLog, usartAutoLog, canAutoLog })
            {
                option.AutoSize = true;
                option.Margin = new Padding(6, 8, 6, 2);
                option.TextAlign = ContentAlignment.MiddleLeft;
                actions.Controls.Add(option);
            }
            var options = new[] { followLog, usartAutoLog, canAutoLog };
            var compactOptions = new MotorHost.UiButton { Text = "日志选项 ▾", Name = "CompactLogOptions", Visible = false };
            UiButton.ToolbarSize(compactOptions, 104);
            actions.Controls.Add(compactOptions);
            compactOptions.Click += delegate
            {
                var menu = new ContextMenuStrip { Font = Font };
                foreach (CheckBox option in options)
                {
                    CheckBox setting = option;
                    var item = new ToolStripMenuItem(setting.Text) { Checked = setting.Checked, CheckOnClick = true };
                    item.Click += delegate { setting.Checked = item.Checked; };
                    menu.Items.Add(item);
                }
                menu.Closed += delegate { if (compactOptions.IsHandleCreated) compactOptions.BeginInvoke(new Action(menu.Dispose)); else menu.Dispose(); };
                menu.Show(compactOptions, new Point(0, compactOptions.Height));
            };
            Action fitActions = delegate {
                bool compact = card.ClientSize.Width < DisplayLayout.Pixels(475, LayoutDpi) &&
                    card.ClientSize.Height < DisplayLayout.Pixels(225, LayoutDpi);
                int dpi = LayoutDpi;
                int inset = DisplayLayout.Pixels(compact ? 3 : 8, dpi);
                int row = DisplayLayout.Pixels(compact ? 24 : 30, dpi);
                int margin = DisplayLayout.Pixels(compact ? 1 : 2, dpi);
                card.Padding = new Padding(inset);
                actions.Margin = new Padding(0, 0, 0, DisplayLayout.Pixels(compact ? 2 : 4, dpi));
                foreach (var button in new[] { clear, compactOptions })
                {
                    button.Height = row;
                    button.Margin = new Padding(DisplayLayout.Pixels(3, dpi), margin, DisplayLayout.Pixels(3, dpi), margin);
                }
                compactOptions.Visible = compact;
                foreach (CheckBox option in options) option.Visible = !compact;
            };
            card.SizeChanged += delegate { fitActions(); };
            card.VisibleChanged += delegate { if (card.Visible) fitActions(); };
            layout.Controls.Add(actions, 0, 0);
            logGrid.Dock = DockStyle.Fill; logGrid.BackgroundColor = UiTheme.Surface; logGrid.BorderStyle = BorderStyle.None;
            logGrid.AllowUserToAddRows = logGrid.AllowUserToDeleteRows = logGrid.AllowUserToResizeRows = false;
            logGrid.ReadOnly = true; logGrid.RowHeadersVisible = false; logGrid.AutoGenerateColumns = false;
            logGrid.SelectionMode = DataGridViewSelectionMode.FullRowSelect; logGrid.MultiSelect = true;
            logGrid.EnableHeadersVisualStyles = false; logGrid.ColumnHeadersHeight = 32; logGrid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            logGrid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle { BackColor = UiTheme.SurfaceHover, ForeColor = UiTheme.Muted,
                Font = LayoutFont(LayoutDpi, true), Padding = new Padding(3, 0, 0, 0) };
            logGrid.DefaultCellStyle = new DataGridViewCellStyle { Font = LayoutFont(LayoutDpi, false, true), ForeColor = UiTheme.Ink, BackColor = UiTheme.Surface,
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
            layout.Controls.Add(logGrid, 0, 1);
        }

        void ApplyLogTableDpi()
        {
            if (logGrid.Columns.Count < 5) return;
            int dpi = LayoutDpi;
            int[] widths = { 100, 44, 60, 40 };
            for (int i = 0; i < widths.Length; i++)
                logGrid.Columns[i].Width = DisplayLayout.Pixels(widths[i], dpi);
            logGrid.RowTemplate.Height = DisplayLayout.Pixels(27, dpi);
            logGrid.ColumnHeadersHeight = DisplayLayout.Pixels(22, dpi) + 10;
            int bytes = Math.Max(16, measuredPayloadBytes);
            int dataWidth = TextRenderer.MeasureText(Protocol.Hex(new byte[bytes], true), logGrid.DefaultCellStyle.Font,
                Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;
            logGrid.Columns[4].MinimumWidth = dataWidth + DisplayLayout.Pixels(18, dpi);
        }
    }
}
