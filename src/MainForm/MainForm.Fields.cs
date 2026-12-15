using System;
using System.Drawing;
using System.Windows.Forms;

namespace MotorHost
{
    public sealed partial class MainForm
    {
        static Rectangle ChoiceTextBounds(Control field)
        {
            int dpi = DisplayLayout.DpiFor(field);
            int left = DisplayLayout.Pixels(8, dpi);
            int right = 1 + DisplayLayout.Pixels(22, dpi) + DisplayLayout.Pixels(3, dpi);
            return new Rectangle(left, 1, Math.Max(1, field.ClientSize.Width - left - right),
                Math.Max(1, field.ClientSize.Height - 2));
        }

        // Keep the existing ComboBox as the data model, with a borderless edit
        // and a separate arrow inside a single, unclipped rectangular field.
        internal static Panel EditableChoice(ComboBox model, TextBox editor = null)
        {
            var panel = new BufferedPanel { Dock = DockStyle.Fill, BackColor = UiTheme.Surface,
                Margin = new Padding(2, 2, 2, 2), Name = model.Name + "Field" };
            var edit = editor ?? new TextBox();
            edit.BorderStyle = BorderStyle.None; edit.AutoSize = false; edit.Margin = Padding.Empty;
            edit.TextAlign = HorizontalAlignment.Left; edit.Name = model.Name + "Editor";
            edit.AccessibleName = model.AccessibleName; edit.Text = model.Text;
            var arrow = new FieldArrow { TabStop = false };
            model.Visible = false; model.TabStop = false;
            panel.Controls.Add(model); panel.Controls.Add(edit); panel.Controls.Add(arrow);
            model.SetBounds(-2000, -2000, 0, 0);
            Action layout = delegate {
                Rectangle bounds = ChoiceTextBounds(panel);
                int arrowWidth = DisplayLayout.Pixels(22, DisplayLayout.DpiFor(panel));
                arrow.SetBounds(Math.Max(1, panel.Width - arrowWidth - 1), 1, arrowWidth, bounds.Height);
                int height = TextRenderer.MeasureText("Ag", edit.Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Height;
                edit.SetBounds(bounds.Left, Math.Max(1, (panel.Height - height) / 2), bounds.Width, height + 2);
            };
            Action colors = delegate {
                panel.BackColor = edit.BackColor = arrow.BackColor = model.Enabled ? UiTheme.Surface : UiTheme.SurfaceDisabled;
                edit.ForeColor = model.Enabled ? UiTheme.Ink : UiTheme.Muted;
                edit.Enabled = arrow.Enabled = model.Enabled; panel.Invalidate();
            };
            edit.TextChanged += delegate { if (model.Text != edit.Text) model.Text = edit.Text; };
            model.TextChanged += delegate { if (edit.Text != model.Text) edit.Text = model.Text; };
            model.EnabledChanged += delegate { colors(); };
            model.FontChanged += delegate { edit.Font = model.Font; layout(); };
            edit.FontChanged += delegate { layout(); };
            panel.FontChanged += delegate { model.Font = edit.Font = panel.Font; layout(); };
            panel.Layout += delegate { layout(); };
            edit.Enter += delegate { panel.Invalidate(); }; edit.Leave += delegate { panel.Invalidate(); };
            Action showChoices = delegate {
                if (model.Items.Count == 0) return;
                var menu = ChoiceMenu(model, panel.Width);
                menu.Closed += delegate { if (panel.IsHandleCreated) panel.BeginInvoke(new Action(menu.Dispose)); else menu.Dispose(); };
                menu.Show(panel, new Point(0, panel.Height));
            };
            arrow.Click += delegate { showChoices(); };
            edit.KeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.KeyCode == Keys.F4 || e.Alt && (e.KeyCode == Keys.Down || e.KeyCode == Keys.Up)) {
                    showChoices(); e.Handled = e.SuppressKeyPress = true;
                } else if (!e.Control && !e.Alt && !e.Shift && model.Items.Count > 0 && (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down)) {
                    int index = model.SelectedIndex;
                    model.SelectedIndex = index < 0 ? e.KeyCode == Keys.Down ? 0 : model.Items.Count - 1
                        : Math.Max(0, Math.Min(model.Items.Count - 1, index + (e.KeyCode == Keys.Down ? 1 : -1)));
                    e.Handled = e.SuppressKeyPress = true;
                }
            };
            panel.Paint += delegate(object sender, PaintEventArgs e) {
                using (var pen = new Pen(edit.Focused ? UiTheme.BorderFocus : UiTheme.Border))
                    e.Graphics.DrawRectangle(pen, 0, 0, Math.Max(0, panel.Width - 1), Math.Max(0, panel.Height - 1));
            };
            colors(); return panel;
        }

        sealed class FieldArrow : Button
        {
            internal FieldArrow()
            {
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
                FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0; Cursor = Cursors.Hand; AccessibleName = "展开选项";
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.Clear(BackColor);
                UiNumericStyle.DrawArrow(e.Graphics, this, Width / 2, Height / 2, false);
            }
        }

        internal static Panel NumberField(NumericUpDown input)
        {
            var panel = new BufferedPanel { Dock = DockStyle.Fill, Margin = new Padding(2, 2, 2, 2),
                Name = input.Name + "Field", BackColor = UiTheme.Surface };
            var edit = new TextBox { BorderStyle = BorderStyle.None, AutoSize = false, Margin = Padding.Empty,
                TextAlign = HorizontalAlignment.Left, Name = input.Name + "Editor", Text = input.Text };
            var up = new NumberStepButton(true, delegate { input.UpButton(); });
            var down = new NumberStepButton(false, delegate { input.DownButton(); });
            up.AccessibleName = input.Name + " 增大"; down.AccessibleName = input.Name + " 减小";
            input.TextAlign = HorizontalAlignment.Left; input.Visible = false; input.TabStop = false;
            panel.Controls.Add(input); panel.Controls.Add(edit); panel.Controls.Add(up); panel.Controls.Add(down);
            input.SetBounds(-2000, -2000, 0, 0);
            panel.Layout += delegate {
                UiNumericStyle.Arrange(panel, edit, up, down);
            };
            Action commit = delegate { input.Value = input.Value; edit.Text = input.Text; };
            edit.TextChanged += delegate { if (input.Text != edit.Text) input.Text = edit.Text; };
            input.TextChanged += delegate { if (edit.Text != input.Text) edit.Text = input.Text; };
            edit.Leave += delegate { commit(); panel.Invalidate(); };
            edit.Enter += delegate { panel.Invalidate(); };
            edit.KeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down || e.KeyCode == Keys.Enter) {
                    commit();
                    if (e.KeyCode == Keys.Up) input.UpButton(); else if (e.KeyCode == Keys.Down) input.DownButton();
                    e.Handled = e.SuppressKeyPress = true;
                }
            };
            edit.KeyPress += delegate(object sender, KeyPressEventArgs e) {
                var format = System.Globalization.CultureInfo.CurrentCulture.NumberFormat;
                if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar) &&
                    !(format.NumberDecimalSeparator + format.NumberGroupSeparator + format.NegativeSign + format.PositiveSign).Contains(e.KeyChar.ToString()))
                    e.Handled = true;
            };
            edit.MouseWheel += delegate(object sender, MouseEventArgs e) {
                if (!edit.Focused || !input.Enabled) return;
                commit(); if (e.Delta > 0) input.UpButton(); else if (e.Delta < 0) input.DownButton();
                var handled = e as HandledMouseEventArgs; if (handled != null) handled.Handled = true;
            };
            panel.FontChanged += delegate { input.Font = edit.Font = panel.Font; panel.PerformLayout(); };
            edit.FontChanged += delegate { panel.PerformLayout(); };
            Action colors = delegate {
                panel.BackColor = edit.BackColor = up.BackColor = down.BackColor = input.Enabled ? UiTheme.Surface : UiTheme.SurfaceDisabled;
                edit.ForeColor = input.Enabled ? UiTheme.Ink : UiTheme.Muted;
                edit.Enabled = up.Enabled = down.Enabled = input.Enabled; panel.Invalidate();
            };
            input.EnabledChanged += delegate { colors(); };
            panel.Paint += delegate(object sender, PaintEventArgs e) {
                UiNumericStyle.DrawFrame(e.Graphics, panel, edit.Focused, up.Left - 1);
            };
            colors(); return panel;
        }
        sealed class NumberStepButton : Button
        {
            readonly bool up;
            readonly Action step;
            readonly Timer repeat = new Timer { Interval = 400 };
            bool mouse;
            bool hovered;
            internal NumberStepButton(bool increase, Action action)
            {
                up = increase; step = action; TabStop = false; FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
                repeat.Tick += delegate { step(); repeat.Interval = 70; };
                EnabledChanged += delegate { if (!Enabled) repeat.Stop(); };
            }
            protected override void OnMouseDown(MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) { mouse = true; step(); repeat.Interval = 400; repeat.Start(); }
                base.OnMouseDown(e);
            }
            protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); mouse = false; repeat.Stop(); }
            protected override void OnMouseCaptureChanged(EventArgs e) { if (!Capture) repeat.Stop(); base.OnMouseCaptureChanged(e); }
            protected override void OnClick(EventArgs e) { if (!mouse) step(); base.OnClick(e); }
            protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }
            protected override void OnPaint(PaintEventArgs e)
            {
                UiNumericStyle.DrawStep(e.Graphics, this, up, hovered);
            }
            protected override void Dispose(bool disposing) { if (disposing) repeat.Dispose(); base.Dispose(disposing); }
        }
    }
}
