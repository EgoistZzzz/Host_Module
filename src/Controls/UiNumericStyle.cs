using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MotorHost
{
    internal static class UiNumericStyle
    {
        internal static void Arrange(Control field, TextBox editor, Button up, Button down)
        {
            int padding = (int)Math.Round(8 * DisplayLayout.DpiFor(field) / 96f);
            int arrows = (int)Math.Round(22 * DisplayLayout.DpiFor(field) / 96f);
            int x = Math.Max(1, field.Width - arrows - 1), height = Math.Max(2, field.Height - 2), upper = height / 2;
            up.SetBounds(x, 1, arrows, upper); down.SetBounds(x, 1 + upper, arrows, height - upper);
            int textHeight = Math.Max(editor.Font.Height, TextRenderer.MeasureText("Ag", editor.Font, Size.Empty, TextFormatFlags.NoPadding).Height) + 2;
            editor.SetBounds(padding, Math.Max(1, (field.Height - textHeight) / 2), Math.Max(1, x - padding - 3), textHeight);
        }
        internal static void DrawFrame(Graphics graphics, Control field, bool focused, int separator)
        {
            graphics.SmoothingMode = SmoothingMode.None;
            using (var border = new Pen(focused ? UiTheme.BorderFocus : UiTheme.Border))
                graphics.DrawRectangle(border, 0, 0, Math.Max(0, field.Width - 1), Math.Max(0, field.Height - 1));
            using (var line = new Pen(UiTheme.Border))
                graphics.DrawLine(line, separator, 1, separator, Math.Max(1, field.Height - 2));
        }
        internal static void DrawStep(Graphics graphics, Control button, bool up, bool hovered)
        {
            graphics.SmoothingMode = SmoothingMode.None;
            graphics.Clear(button.Enabled && hovered ? UiTheme.AccentSubtle : button.BackColor);
            int x = button.Width / 2, y = button.Height / 2;
            int w = Math.Max(3, (int)Math.Round(4 * DisplayLayout.DpiFor(button) / 96f));
            int h = Math.Max(1, (int)Math.Round(2 * DisplayLayout.DpiFor(button) / 96f));
            using (var brush = new SolidBrush(button.Enabled ? UiTheme.InkSecondary : UiTheme.Muted))
                graphics.FillPolygon(brush, up ? new[] { new Point(x, y - h), new Point(x - w, y + h), new Point(x + w, y + h) }
                    : new[] { new Point(x - w, y - h), new Point(x + w, y - h), new Point(x, y + h) });
        }
    }
}
