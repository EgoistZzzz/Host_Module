using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MotorHost
{
    internal sealed class UiButton : Button
    {
        bool hover, pressed;
        public UiButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0;
            BackColor = UiTheme.Surface; ForeColor = UiTheme.Ink; Cursor = Cursors.Hand;
        }
        internal static void ToolbarSize(Button button, int width = 80)
        {
            button.AutoSize = false; button.Dock = DockStyle.None;
            button.MinimumSize = Size.Empty;
            ResizeToolbar(button, 96, width);
            button.FlatStyle = FlatStyle.Flat; button.Cursor = Cursors.Hand;
        }

        internal static void ResizeToolbar(Button button, int dpi, int logicalWidth = 80)
        {
            Size caption = TextRenderer.MeasureText(button.Text, button.Font, Size.Empty,
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            button.Size = new Size(Math.Max(DisplayLayout.Pixels(logicalWidth, dpi), caption.Width + DisplayLayout.Pixels(12, dpi)),
                Math.Max(DisplayLayout.Pixels(30, dpi), caption.Height + DisplayLayout.Pixels(4, dpi)));
            int x = DisplayLayout.Pixels(3, dpi), y = DisplayLayout.Pixels(2, dpi);
            button.Margin = new Padding(x, y, x, y);
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { pressed = e.Button == MouseButtons.Left; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent == null ? UiTheme.Surface : Parent.BackColor);
            if (Width < 3 || Height < 3) return;
            var bounds = new Rectangle(0, 0, Width - 1, Height - 1);
            Color fill = Enabled ? BackColor : UiTheme.SurfaceDisabled;
            if (Enabled && (hover || pressed)) fill = ControlPaint.Dark(fill, pressed ? .10f : .04f);
            e.Graphics.SmoothingMode = SmoothingMode.None;
            using (var path = UiTheme.RoundedPath(bounds, UiTheme.RadiusButton))
            using (var brush = new SolidBrush(fill))
            using (var border = new Pen(Enabled && Focused ? UiTheme.BorderFocus : UiTheme.Border)) {
                e.Graphics.FillPath(brush, path);
                if (ForeColor != Color.White || !Enabled) e.Graphics.DrawPath(border, path);
            }
            var textBounds = bounds;
            var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            if (Text.IndexOf('\n') < 0) flags |= TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
            else {
                flags |= TextFormatFlags.WordBreak;
                int height = Math.Min(bounds.Height, TextRenderer.MeasureText(e.Graphics, Text, Font, bounds.Size, flags).Height);
                textBounds.Y += (bounds.Height - height) / 2; textBounds.Height = height;
            }
            TextRenderer.DrawText(e.Graphics, Text, Font, textBounds, Enabled ? ForeColor : UiTheme.Muted, flags);
        }
    }
}
