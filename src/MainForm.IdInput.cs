using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace MotorHost
{
    public sealed partial class MainForm
    {
        // A single native edit window avoids the hidden NumericUpDown spinner
        // being repainted when Windows changes enabled state, focus or DPI.
        sealed class FlatIdNumber : TextBox
        {
            decimal current = 1, minimum = 1, maximum = 255;
            bool formatting;
            public event EventHandler ValueChanged;
            public decimal Minimum
            {
                get { return minimum; }
                set { if (value > maximum) throw new ArgumentOutOfRangeException("value"); minimum = value; SetValue(current); }
            }
            public decimal Maximum
            {
                get { return maximum; }
                set { if (value < minimum) throw new ArgumentOutOfRangeException("value"); maximum = value; SetValue(current); }
            }
            public decimal Value { get { Commit(); return current; } set { SetValue(value); } }
            public FlatIdNumber() { BorderStyle = BorderStyle.None; TextAlign = HorizontalAlignment.Left; Text = "1"; }
            void SetValue(decimal value)
            {
                value = Math.Max(minimum, Math.Min(maximum, decimal.Truncate(value)));
                bool changed = current != value; current = value;
                formatting = true;
                try { Text = current.ToString("0", System.Globalization.CultureInfo.InvariantCulture); }
                finally { formatting = false; }
                if (changed && ValueChanged != null) ValueChanged(this, EventArgs.Empty);
            }
            void Commit()
            {
                if (formatting) return;
                decimal parsed;
                SetValue(decimal.TryParse(Text.Trim(), System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out parsed) ? parsed : current);
            }
            public void UpButton() { Commit(); SetValue(current + 1); }
            public void DownButton() { Commit(); SetValue(current - 1); }
            protected override void OnLeave(EventArgs e) { Commit(); base.OnLeave(e); }
            protected override void OnKeyDown(KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down)
                { if (e.KeyCode == Keys.Up) UpButton(); else DownButton(); e.Handled = e.SuppressKeyPress = true; }
                else if (e.KeyCode == Keys.Enter) { Commit(); e.Handled = e.SuppressKeyPress = true; }
                base.OnKeyDown(e);
            }
            protected override void OnMouseWheel(MouseEventArgs e)
            {
                if (Enabled && Focused) { if (e.Delta > 0) UpButton(); else if (e.Delta < 0) DownButton(); }
                var handled = e as HandledMouseEventArgs; if (handled != null) handled.Handled = true;
            }
        }

        sealed class IdStepButton : Button
        {
            readonly bool up;
            bool hovered;
            public IdStepButton(bool increase)
            {
                up = increase; TabStop = false; Cursor = Cursors.Hand;
                FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0;
                AccessibleName = increase ? "增大 ID" : "减小 ID";
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            }
            protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }
            protected override void OnPaint(PaintEventArgs e)
            {
                UiNumericStyle.DrawStep(e.Graphics, this, up, hovered);
            }
        }

        sealed class IdInputPanel : Panel
        {
            public readonly FlatIdNumber Input;
            public readonly Button Increase = new IdStepButton(true), Decrease = new IdStepButton(false);
            public IdInputPanel(FlatIdNumber input)
            {
                Input = input; Dock = DockStyle.Fill; Margin = new Padding(2, 3, 2, 3); Padding = new Padding(8, 0, 0, 0);
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                input.BorderStyle = BorderStyle.None; input.AutoSize = false; input.Dock = DockStyle.None; input.Margin = Padding.Empty;
                Controls.Add(input); Controls.Add(Increase); Controls.Add(Decrease);
                Increase.Click += delegate { if (input.Enabled) { input.Focus(); input.UpButton(); } };
                Decrease.Click += delegate { if (input.Enabled) { input.Focus(); input.DownButton(); } };
                input.EnabledChanged += delegate { UpdateColors(); }; input.Enter += delegate { Invalidate(); }; input.Leave += delegate { Invalidate(); };
                input.FontChanged += delegate { PerformLayout(); };
                MouseDown += delegate { if (input.Enabled) input.Focus(); };
                UpdateColors();
            }
            void UpdateColors()
            {
                BackColor = Input.BackColor = Input.Enabled ? UiTheme.Surface : UiTheme.SurfaceDisabled;
                Input.ForeColor = Input.Enabled ? UiTheme.Ink : UiTheme.Muted;
                Increase.BackColor = Decrease.BackColor = BackColor;
                Increase.Enabled = Decrease.Enabled = Input.Enabled; Invalidate();
            }
            protected override void OnLayout(LayoutEventArgs e)
            {
                base.OnLayout(e); if (Input == null) return;
                UiNumericStyle.Arrange(this, Input, Increase, Decrease);
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                UiNumericStyle.DrawFrame(e.Graphics, this, Input.ContainsFocus, Increase.Left - 1);
            }
        }

        void VerifyIdInputStyleForSmoke(string directory)
        {
            decimal oldId = jointId.Value, oldNewId = newId.Value; int oldTab = tabs.SelectedIndex, oldSetting = settings.SelectedIndex;
            tabs.SelectedIndex = 1; SelectForSmoke(settings, 2); jointId.Value = 255; newId.Value = 255;
            var panel = (IdInputPanel)newId.Parent;
            if (newId.Controls.Count != 0 || jointId.Controls.Count != 0) throw new Exception("ID 输入仍残留原生上下按钮窗口");
            panel.Increase.PerformClick(); if (newId.Value != 255) throw new Exception("ID 上界失效");
            panel.Decrease.PerformClick(); if (newId.Value != 254) throw new Exception("ID 减小按钮失效");
            newId.Value = 1; panel.Decrease.PerformClick(); if (newId.Value != 1) throw new Exception("ID 下界失效");
            newId.Text = "12"; panel.Increase.PerformClick(); if (newId.Value != 13) throw new Exception("ID 输入校验或增大按钮失效");
            newId.Text = "999"; if (newId.Value != 255) throw new Exception("粘贴越界 ID 未限幅");
            newId.Text = "0"; if (newId.Value != 1) throw new Exception("粘贴零 ID 未限幅");
            newId.Text = "abc"; if (newId.Value != 1 || newId.Text != "1") throw new Exception("非法 ID 未恢复有效值");
            newId.Text = "13"; if (newId.Value != 13) throw new Exception("ID 直接输入未提交");
            SaveScreenshot(Path.Combine(directory, "id-input-enabled.png"));
            SelectForSmoke(settings, 0); decimal before = newId.Value; panel.Increase.PerformClick();
            if (newId.Value != before || panel.Increase.Enabled || panel.Decrease.Enabled || panel.BackColor != UiTheme.SurfaceDisabled)
                throw new Exception("禁用 ID 输入框仍可修改或配色不一致");
            SaveScreenshot(Path.Combine(directory, "id-input-disabled.png"));
            newId.Value = oldNewId; jointId.Value = oldId; SelectForSmoke(settings, oldSetting); tabs.SelectedIndex = oldTab;
        }
    }
}
