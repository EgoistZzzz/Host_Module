using System;
using System.Drawing;
using System.Windows.Forms;

namespace MotorHost
{
    internal sealed class ConnectionStrip : FlowLayoutPanel
    {
        internal event Action<int> RowsMeasured;
        bool measurePending;
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (measurePending || RowsMeasured == null || !IsHandleCreated || !Visible) return;
            // The parent table is still arranging its rows during this callback.
            measurePending = true;
            BeginInvoke(new MethodInvoker(delegate {
                measurePending = false;
                if (IsDisposed || !Visible || ClientSize.Width < 1) return;
                int bottom = 0;
                foreach (Control item in Controls)
                    if (item.Visible) bottom = Math.Max(bottom, item.Bottom + item.Margin.Bottom);
                if (bottom > 0) RowsMeasured(bottom + Padding.Bottom);
            }));
        }

        internal static void SizeField(Control field, int width, int dpi = 96)
        {
            field.Dock = DockStyle.None;
            field.Size = new Size(MotorHost.DisplayLayout.Pixels(width, dpi), MotorHost.DisplayLayout.Pixels(30, dpi));
            field.Margin = new Padding(MotorHost.DisplayLayout.Pixels(3, dpi), MotorHost.DisplayLayout.Pixels(2, dpi),
                MotorHost.DisplayLayout.Pixels(5, dpi), MotorHost.DisplayLayout.Pixels(2, dpi));
        }
        internal static Panel FlowChoice(ComboBox box)
        {
            int width = box.Width;
            Panel panel = MotorHost.MainForm.Choice(box);
            SizeField(panel, width);
            return panel;
        }
    }
}
