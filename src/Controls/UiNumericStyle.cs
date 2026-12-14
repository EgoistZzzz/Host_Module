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
            DrawArrow(graphics, button, button.Width / 2, button.Height / 2, up);
        }
        internal static void DrawArrow(Graphics graphics, Control button, int x, int y, bool up)
        {
            DrawArrowPixels(graphics, x, y, up, DisplayLayout.DpiFor(button), button.Enabled ? UiTheme.InkSecondary : UiTheme.Muted);
        }
        internal static void DrawArrowPixels(Graphics graphics, int x, int y, bool up, int dpi, Color color)
        {
            var smoothing = graphics.SmoothingMode;
            graphics.SmoothingMode = SmoothingMode.None;
            int rows = Math.Max(3, DisplayLayout.Pixels(4, dpi));
            int top = y - rows / 2;
            // GDI+ excludes the lower polygon edge. Mirror identical pixel rows
            // so both arrows keep the same tip, base and filled area at every DPI.
            using (var brush = new SolidBrush(color))
                for (int i = 0; i < rows; i++)
                {
                    int half = i + 1;
                    graphics.FillRectangle(brush, x - half, top + (up ? i : rows - 1 - i), 2 * half, 1);
                }
            graphics.SmoothingMode = smoothing;
        }
    }
}
