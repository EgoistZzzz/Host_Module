using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using MotorHost.Usart;

namespace MotorHost
{
    public sealed partial class MainForm
    {
        async Task VerifyTimerTimeAxisUi(string output)
        {
            bool changed = false;
            using (var dialog = usart.CreateTimeAxisDialog(TimerTimeSettings.DefaultProfile(), false, delegate { changed = true; })) {
                dialog.Show(this); await Task.Delay(100);
                var layout = (TableLayoutPanel)dialog.Controls[0];
                foreach (Control item in layout.Controls)
                    ModuleCheck(layout.ClientRectangle.Contains(item.Bounds), "时间轴设置控件被裁切：" + item.Text);
                var note = (Label)layout.GetControlFromPosition(0, 5);
                ModuleCheck(TextRenderer.MeasureText(note.Text, note.Font, new Size(note.Width, int.MaxValue), TextFormatFlags.WordBreak).Height <= note.Height, "时间轴说明被裁切");
                using (var bitmap = new Bitmap(dialog.Width, dialog.Height)) {
                    dialog.DrawToBitmap(bitmap, new Rectangle(Point.Empty, dialog.Size)); bitmap.Save(Path.Combine(output, "timer-axis-settings.png"));
                }
                dialog.Close(); ModuleCheck(!changed, "关闭时间轴设置改变了参数");
            }
            ModuleCheck(usart.Receiver.Stats().Running && !usart.Receiver.ActiveTimerSettings.Enabled, "时间轴设置影响模拟接收");
            File.WriteAllText(Path.Combine(output, "timer-axis-ui.txt"), "PASS: settings layout, readable notes, cancel isolation, simulation remains nominal. No hardware opened.");
        }
    }
}
