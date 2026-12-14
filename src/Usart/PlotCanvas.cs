using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PhaseCurrentHost
{
    [Flags]
    internal enum ResizeSide { None = 0, Left = 1, Right = 2, Top = 4, Bottom = 8 }

    internal sealed class PlotWindow : UserControl
    {
        static readonly Color[] palette = {
            Color.FromArgb(38, 101, 212), Color.FromArgb(11, 137, 120), Color.FromArgb(167, 80, 164),
            Color.FromArgb(203, 105, 24), Color.FromArgb(55, 131, 181), Color.FromArgb(164, 64, 81)
        };
        internal readonly CurrentPlot Chart = new CurrentPlot();
        internal readonly Label TitleBar = new Label();
        internal readonly Button CloseButton = new MotorHost.UiButton();
        internal readonly Button ResetButton = new MotorHost.UiButton(), SettingsButton = new MotorHost.UiButton();
        internal readonly ToolStrip Legend = new ToolStrip();
        readonly Timer flash = new Timer { Interval = 700 };
        ToolStripItem highlighted;
        Control gestureOwner;
        Rectangle initialBounds;
        Point initialPointer;
        ResizeSide sides;
        bool dropTarget;
        public event Action<PlotWindow> CloseRequested;
        internal event Action BindingsChanged;
        internal double DefaultSeconds = .5;
        internal bool DropTarget { get { return dropTarget; } set { if (dropTarget != value) { dropTarget = value; Invalidate(); } } }

        internal PlotWindow(int number)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.White;
            TitleBar.Text = "图 " + number;
            TitleBar.TextAlign = ContentAlignment.MiddleCenter;
            TitleBar.Font = new Font(Font, FontStyle.Bold);
            FontChanged += delegate {
                var previous = TitleBar.Font;
                TitleBar.Font = new Font(Font, FontStyle.Bold);
                Legend.Font = Font;
                previous.Dispose();
            };
            TitleBar.ForeColor = Color.FromArgb(48, 67, 90);
            TitleBar.BackColor = Color.FromArgb(231, 238, 248);
            TitleBar.Cursor = Cursors.SizeAll;
            CloseButton.Text = "×";
            CloseButton.AccessibleName = "关闭" + TitleBar.Text;
            CloseButton.FlatStyle = FlatStyle.Flat;
            CloseButton.FlatAppearance.BorderSize = 0;
            CloseButton.BackColor = Color.FromArgb(246, 248, 251);
            CloseButton.Cursor = Cursors.Hand;
            CloseButton.Click += delegate { RequestClose(); };
            ConfigureAction(ResetButton, "默认", delegate { RestoreDefault(); });
            ConfigureAction(SettingsButton, "设置", delegate {
                using (var dialog = new PlotSettingsDialog(this)) dialog.ShowDialog(FindForm());
            });
            Legend.GripStyle = ToolStripGripStyle.Hidden;
            Legend.Dock = DockStyle.None;
            Legend.AutoSize = false;
            Legend.BackColor = BackColor;
            Legend.RenderMode = ToolStripRenderMode.Professional;
            Legend.CanOverflow = true;
            Legend.LayoutStyle = ToolStripLayoutStyle.HorizontalStackWithOverflow;
            Controls.AddRange(new Control[] { TitleBar, Legend, ResetButton, SettingsButton, CloseButton, Chart });
            Chart.View.X = new PlotAxisRange(0, DefaultSeconds);
            HookGesture(this); HookGesture(TitleBar); HookGesture(Legend);
            Chart.MouseDown += delegate { BringToFront(); };
            flash.Tick += delegate { ResetHighlight(); };
        }

        int Px(int logical) { return (int)Math.Round(logical * MotorHost.DisplayLayout.DpiFor(this) / 96.0); }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (Chart == null || TitleBar == null || CloseButton == null || Legend == null) return;
            int edge = Px(6), bar = Px(30), title = Px(48), close = Px(30);
            TitleBar.SetBounds(edge, edge, title, bar);
            CloseButton.SetBounds(Width - edge - close, edge, close, bar);
            SettingsButton.SetBounds(CloseButton.Left - Px(49), edge, Px(46), bar);
            ResetButton.SetBounds(SettingsButton.Left - Px(49), edge, Px(46), bar);
            Legend.SetBounds(TitleBar.Right + 3, edge, Math.Max(1, ResetButton.Left - TitleBar.Right - 6), bar);
            Chart.SetBounds(edge, edge + bar + Px(5), Math.Max(1, Width - edge * 2),
                            Math.Max(1, Height - edge * 2 - bar - Px(5)));
        }

        internal ScopeSeries Bind(ScopeChannel key, int lane = -1)
        {
            BringToFront();
            foreach (var existing in Chart.Series)
                if (existing.Signal.Equals(key)) { Highlight(existing); return existing; }
            var color = palette[Chart.Series.Count % palette.Length];
            foreach (Color candidate in palette) {
                if (!Chart.Series.Exists(delegate(ScopeSeries s) { return s.Color == candidate; })) { color = candidate; break; }
            }
            if (lane < -1 || lane >= Chart.GroupCount) throw new ArgumentOutOfRangeException("lane");
            var series = new ScopeSeries(key, color) { Lane = lane < 0 ? Chart.GroupCount : lane };
            var shared = lane < 0 ? null : Chart.LaneSeries(lane);
            if (shared != null) { series.Y = shared.Y; series.AutoY = shared.AutoY; }
            Chart.Series.Add(series);
            var item = new ToolStripDropDownButton { Tag = series, Text = "● " + key, ForeColor = color,
                DisplayStyle = ToolStripItemDisplayStyle.Text, ToolTipText = key + " 的图例菜单" };
            item.DropDownItems.Add("移除 " + key, null, delegate { Unbind(series); });
            var colors = new ToolStripMenuItem("曲线颜色");
            foreach (Color choice in palette) {
                Color selected = choice;
                var option = new ToolStripMenuItem("●") { ForeColor = selected, BackColor = Color.White };
                option.Click += delegate { SetSeriesColor(series, selected); };
                colors.DropDownItems.Add(option);
            }
            colors.DropDownItems.Add("自定义颜色…", null, delegate {
                using (var dialog = new ColorDialog { Color = series.Color, FullOpen = true })
                    if (dialog.ShowDialog(FindForm()) == DialogResult.OK) SetSeriesColor(series, dialog.Color);
            });
            item.DropDownItems.Add(colors);
            Legend.Items.Add(item);
            return series;
        }

        void ConfigureAction(Button button, string text, EventHandler action)
        {
            button.Text = text; button.FlatStyle = FlatStyle.Flat; button.FlatAppearance.BorderSize = 0;
            button.BackColor = MotorHost.UiTheme.Surface; button.ForeColor = MotorHost.UiTheme.Ink;
            button.Cursor = Cursors.Hand; button.Click += action;
        }
        internal void SetSeriesColor(ScopeSeries series, Color color)
        {
            series.Color = color;
            var item = FindLegend(series); if (item != null) item.ForeColor = color;
            Chart.Invalidate();
        }
        internal void RestoreDefault()
        {
            Chart.EndPan(); Chart.FollowTime = true; Chart.FitValues = true;
            Chart.View.X = new PlotAxisRange(0, DefaultSeconds);
            if (BindingsChanged != null) BindingsChanged();
        }
        internal void ApplySettings(double seconds, bool stacked, bool follow, PlotAxisRange x, PlotAxisRange[] y, bool[] automatic)
        {
            if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < .00005 || seconds > CurrentHistory.MaximumRetentionSeconds ||
                y.Length != (stacked ? Chart.GroupCount : 1) || automatic.Length != y.Length)
                throw new ArgumentException("请检查默认时长与坐标设置。");
            Chart.EndPan(); DefaultSeconds = seconds; Chart.Stacked = stacked; Chart.FollowTime = follow; Chart.View.X = x;
            for (int i = 0; i < y.Length; i++) Chart.SetYRange(stacked ? Chart.LaneSeries(i) : null, y[i], automatic[i]);
            if (BindingsChanged != null) BindingsChanged();
        }

        internal void SetAvailability(ScopeSeries series, bool available)
        {
            if (series.Available == available) return;
            series.Available = available;
            var item = FindLegend(series);
            if (item != null) item.Text = "● " + series.Signal + (available ? "" : " · 暂无");
        }

        ToolStripItem FindLegend(ScopeSeries series)
        {
            foreach (ToolStripItem item in Legend.Items) if (item.Tag == series) return item;
            return null;
        }

        void Highlight(ScopeSeries series)
        {
            ResetHighlight();
            highlighted = FindLegend(series);
            if (highlighted == null) return;
            highlighted.BackColor = Color.FromArgb(198, 229, 255);
            highlighted.Select(); flash.Start();
        }

        void ResetHighlight()
        {
            flash.Stop();
            if (highlighted != null) highlighted.BackColor = Color.Empty;
            highlighted = null;
        }

        void Unbind(ScopeSeries series)
        {
            var item = FindLegend(series);
            if (item == highlighted) ResetHighlight();
            if (item != null) { Legend.Items.Remove(item); item.Dispose(); }
            Chart.RemoveSeries(series);
            if (Chart.Series.Count == 0) RequestClose();
            else if (BindingsChanged != null) BindingsChanged();
        }

        void RequestClose() { if (CloseRequested != null) CloseRequested(this); }

        ResizeSide EdgeAt(Point point)
        {
            int edge = Px(7);
            ResizeSide result = ResizeSide.None;
            if (point.X < edge) result |= ResizeSide.Left;
            else if (point.X >= Width - edge) result |= ResizeSide.Right;
            if (point.Y < edge) result |= ResizeSide.Top;
            else if (point.Y >= Height - edge) result |= ResizeSide.Bottom;
            return result;
        }

        static Cursor EdgeCursor(ResizeSide edge)
        {
            if (edge == (ResizeSide.Left | ResizeSide.Top) || edge == (ResizeSide.Right | ResizeSide.Bottom)) return Cursors.SizeNWSE;
            if (edge == (ResizeSide.Right | ResizeSide.Top) || edge == (ResizeSide.Left | ResizeSide.Bottom)) return Cursors.SizeNESW;
            if ((edge & (ResizeSide.Left | ResizeSide.Right)) != 0) return Cursors.SizeWE;
            if (edge != ResizeSide.None) return Cursors.SizeNS;
            return Cursors.SizeAll;
        }

        void HookGesture(Control surface)
        {
            surface.MouseDown += delegate(object sender, MouseEventArgs e) {
                if (e.Button != MouseButtons.Left || surface == Legend && Legend.GetItemAt(e.Location) != null) return;
                BringToFront();
                sides = surface == this ? EdgeAt(e.Location) : ResizeSide.None;
                gestureOwner = surface;
                initialBounds = Bounds;
                initialPointer = surface.PointToScreen(e.Location);
                surface.Capture = true;
            };
            surface.MouseMove += delegate(object sender, MouseEventArgs e) {
                if (gestureOwner != surface) {
                    if (surface == this) Cursor = EdgeCursor(EdgeAt(e.Location));
                    return;
                }
                var canvas = Parent as PlotCanvas;
                if (canvas == null) return;
                Point current = surface.PointToScreen(e.Location);
                canvas.TrackWindow(this, initialBounds, new Size(current.X - initialPointer.X, current.Y - initialPointer.Y), sides);
            };
            surface.MouseUp += delegate(object sender, MouseEventArgs e) {
                if (e.Button == MouseButtons.Left && gestureOwner == surface) { gestureOwner = null; surface.Capture = false; }
            };
            surface.MouseCaptureChanged += delegate { if (gestureOwner == surface && !surface.Capture) gestureOwner = null; };
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var border = new Pen(dropTarget ? Color.FromArgb(25, 119, 198) : Color.FromArgb(185, 201, 220), dropTarget ? Px(3) : 1))
                e.Graphics.DrawRectangle(border, 1, 1, Math.Max(0, Width - 3), Math.Max(0, Height - 3));
            using (var grip = new Pen(Color.FromArgb(140, 161, 182))) {
                for (int n = 3; n <= 9; n += 3) e.Graphics.DrawLine(grip, Width - n - 2, Height - 3, Width - 3, Height - n - 2);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { flash.Dispose(); TitleBar.Font.Dispose(); }
            base.Dispose(disposing);
        }
    }

    internal sealed class PlotCanvas : Panel
    {
        Rectangle preview;
        PlotWindow target;
        bool updatingExtent;
        internal PlotCanvas()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
            Dock = DockStyle.Fill; Margin = Padding.Empty;
            BackColor = Color.FromArgb(245, 248, 252);
            AccessibleName = "时间曲线画布";
        }

        int Px(int logical) { return (int)Math.Round(logical * MotorHost.DisplayLayout.DpiFor(this) / 96.0); }
        internal bool IsVisiblePoint(Point screen)
        { return Parent != null && Parent.RectangleToScreen(Parent.ClientRectangle).Contains(screen); }
        Size ViewportSize { get { return Parent == null ? ClientSize : Parent.ClientSize; } }
        internal void UpdateExtent()
        {
            if (updatingExtent || Parent == null || IsDisposed) return;
            updatingExtent = true;
            try {
                int right = 1, bottom = 1;
                foreach (PlotWindow window in Controls) {
                    right = Math.Max(right, window.Right + Px(8)); bottom = Math.Max(bottom, window.Bottom + Px(8));
                }
                Size size = new Size(Math.Max(ViewportSize.Width, right), Math.Max(ViewportSize.Height, bottom));
                if (Size != size) Size = size;
                var viewport = Parent as Panel;
                var contentSize = Controls.Count == 0 ? Size.Empty : new Size(right, bottom);
                if (viewport != null && viewport.AutoScrollMinSize != contentSize) viewport.AutoScrollMinSize = contentSize;
            } finally { updatingExtent = false; }
        }
        static int Limit(int value, int min, int max) { return Math.Max(min, Math.Min(max, value)); }
        internal Rectangle NewBounds(Point at)
        {
            var size = ViewportSize;
            return Constrain(new Rectangle(at, new Size((int)((size.Width - Px(16)) * .91), (int)((size.Height - Px(16)) * .45))));
        }

        Rectangle Constrain(Rectangle rect)
        {
            int w = Limit(rect.Width, Px(275), Px(16000));
            int h = Limit(rect.Height, Px(158), Px(16000));
            return new Rectangle(Limit(rect.X, Px(8), Px(32000) - w), Limit(rect.Y, Px(8), Px(32000) - h), w, h);
        }

        internal void Place(PlotWindow window, Rectangle bounds)
        {
            window.Bounds = Constrain(bounds);
            UpdateExtent();
        }

        internal void TrackWindow(PlotWindow window, Rectangle start, Size delta, ResizeSide sides)
        {
            if (sides == ResizeSide.None) { start.Offset(delta.Width, delta.Height); Place(window, start); return; }
            int left = start.Left, top = start.Top, right = start.Right, bottom = start.Bottom;
            int minWidth = Px(275), minHeight = Px(158);
            if ((sides & ResizeSide.Left) != 0) left = Limit(left + delta.Width, Px(8), right - minWidth);
            if ((sides & ResizeSide.Right) != 0) right = Limit(right + delta.Width, left + minWidth, Px(32000));
            if ((sides & ResizeSide.Top) != 0) top = Limit(top + delta.Height, Px(8), bottom - minHeight);
            if ((sides & ResizeSide.Bottom) != 0) bottom = Limit(bottom + delta.Height, top + minHeight, Px(32000));
            Place(window, Rectangle.FromLTRB(left, top, right, bottom));
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            Invalidate();
        }

        internal PlotWindow WindowAt(Point position)
        {
            return GetChildAtPoint(position) as PlotWindow;
        }

        internal void Preview(Point position, PlotWindow window)
        {
            if (target != window) {
                if (target != null) target.DropTarget = false;
                target = window;
                if (target != null) target.DropTarget = true;
            }
            Rectangle next = window == null ? NewBounds(position) : Rectangle.Empty;
            if (next != preview) { preview = next; Invalidate(); }
        }

        internal void EndPreview()
        {
            if (target != null && !target.IsDisposed) target.DropTarget = false;
            target = null; preview = Rectangle.Empty; Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            int gap = Px(18);
            using (var dot = new SolidBrush(Color.FromArgb(214, 223, 234))) {
                for (int y = e.ClipRectangle.Top / gap * gap + gap / 2; y < e.ClipRectangle.Bottom; y += gap)
                    for (int x = e.ClipRectangle.Left / gap * gap + gap / 2; x < e.ClipRectangle.Right; x += gap) g.FillRectangle(dot, x, y, 1, 1);
            }
            if (!preview.IsEmpty) {
                using (var fill = new SolidBrush(Color.FromArgb(32, 48, 128, 202)))
                using (var edge = new Pen(Color.FromArgb(36, 112, 189), Px(2)) { DashStyle = DashStyle.Dash }) {
                    g.FillRectangle(fill, preview); g.DrawRectangle(edge, preview);
                }
                TextRenderer.DrawText(g, "新建时间曲线", Font, preview, Color.FromArgb(36, 97, 155),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            } else if (Controls.Count == 0) {
                int y = Height / 2, x = Width / 2;
                using (var edge = new Pen(Color.FromArgb(127, 151, 181), Px(2))) {
                    g.DrawRectangle(edge, x - Px(23), y - Px(53), Px(46), Px(31));
                    g.DrawLines(edge, new[] { new Point(x - Px(18), y - Px(32)), new Point(x - Px(10), y - Px(37)),
                        new Point(x - Px(3), y - Px(30)), new Point(x + Px(5), y - Px(43)), new Point(x + Px(16), y - Px(38)) });
                }
                using (var heading = new Font(Font.FontFamily, Font.Size + 2, FontStyle.Bold))
                    TextRenderer.DrawText(g, "从左侧拖入通道", heading, new Rectangle(0, y - Px(8), Width, Px(30)),
                        Color.FromArgb(58, 80, 107), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                TextRenderer.DrawText(g, "拖到空白处建图，拖到已有图中叠加", Font, new Rectangle(0, y + Px(24), Width, Px(24)),
                    Color.FromArgb(98, 116, 137), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }
    }
}
