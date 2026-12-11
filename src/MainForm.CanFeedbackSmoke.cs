using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using PhaseCurrentHost;

namespace MotorHost
{
    public sealed partial class MainForm
    {
        async Task VerifyCanFeedbackScopeUi(string output)
        {
            var view = usart.Curves;
            ModuleCheck(view.Browser.FeedbackCount == 3 && canFeedback.Count > 0, "CAN 反馈通道缺失");
            DropForSmoke(0, view.Canvas, new Point(10, 10));
            var window = view.Windows[0]; window.DefaultSeconds = 1; window.RestoreDefault();
            DropSignalForSmoke(ScopeChannel.Feedback(1), window.Chart, new Point(110, 70));
            DropSignalForSmoke(ScopeChannel.Reference(1), window.Chart, new Point(110, 70));
            await Task.Delay(150); view.RefreshData();
            var series = window.Chart.Series[1];
            ModuleCheck(series.Signal.Source == ScopeSource.CanFeedback && series.Samples.Length > 0 &&
                canFeedback.Last.Value.Value(1) == lastFeedback.Speed &&
                !series.Signal.Equals(window.Chart.Series[0].Signal) && !series.Signal.Equals(window.Chart.Series[2].Signal), "CAN 反馈与 CH/参考混淆");
            view.Canvas.Place(window, new Rectangle(8, 8, view.Canvas.Parent.ClientSize.Width - 16, view.Canvas.Parent.ClientSize.Height - 16));
            SaveScreenshot(Path.Combine(output, "can-feedback-overlay.png"));
            window.Chart.Stacked = true;
            DropSignalForSmoke(ScopeChannel.Feedback(0), window.Chart, new Point(110, 70));
            ModuleCheck(view.LaneMenu != null, "反馈拖入分栏未选择栏位");
            var menu = view.LaneMenu; menu.Items[0].PerformClick(); menu.Close();
            window.Chart.SetYRange(window.Chart.LaneSeries(0), new PhaseCurrentHost.PlotAxisRange(-4, 4), true);
            await Task.Delay(100); view.RefreshData();
            SaveScreenshot(Path.Combine(output, "can-feedback-stacked.png"));
            view.SetPaused(true); view.RefreshData();
            uint index = series.Samples[series.Samples.Length - 1].Index; long revision = canFeedback.Revision;
            await Task.Delay(180); view.RefreshData();
            ModuleCheck(canFeedback.Revision > revision && series.Samples[series.Samples.Length - 1].Index == index &&
                state == SessionState.Running && usart.Receiver.Stats().Recording, "反馈暂停影响实时接收/控制/录波");
            view.SetPaused(false); await Task.Delay(100); view.RefreshData();
            ModuleCheck(series.Samples[series.Samples.Length - 1].Index > index, "反馈恢复未追上最新");
            int count = canFeedback.Count; view.ClearLayout();
            ModuleCheck(canFeedback.Count >= count && state == SessionState.Running && usart.Receiver.Stats().Recording, "清图影响 CAN 反馈");
            File.WriteAllText(Path.Combine(output, "can-feedback-scope.txt"),
                "PASS: CAN angle/speed/Iq catalog; actual received feedback; drag with USART CH and sent references; overlay and shared-X lanes; pause freezes display while feedback/CAN/USART recording continue; resume; clear-layout isolation. Host-arrival approximate time alignment only.");
        }
    }
}
