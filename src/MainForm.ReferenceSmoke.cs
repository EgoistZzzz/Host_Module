using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using PhaseCurrentHost;

namespace MotorHost
{
    public sealed partial class MainForm
    {
        async Task VerifyReferenceScopeUi(string output)
        {
            var view = usart.Curves;
            SetControlPanelVisible(true); SetPreviewExpanded(true);
            monitorTabs.SelectedIndex = 0;
            string beforeTarget = target.Text, beforeLimit = currentLimit.Text, beforeDuration = duration.Text;
            var inputBounds = target.RectangleToScreen(target.ClientRectangle);
            var feedbackBounds = feedbackSpeed.RectangleToScreen(feedbackSpeed.ClientRectangle);
            monitorTabs.SelectedIndex = 2; await Task.Delay(100);
            ModuleCheck(target.Visible && !workspace.Panel1Collapsed && beforeTarget == target.Text &&
                beforeLimit == currentLimit.Text && beforeDuration == duration.Text &&
                inputBounds == target.RectangleToScreen(target.ClientRectangle) &&
                feedbackBounds == feedbackSpeed.RectangleToScreen(feedbackSpeed.ClientRectangle), "切页改变了参考输入/反馈界面");
            SetControlPanelVisible(false); monitorTabs.SelectedIndex = 0; monitorTabs.SelectedIndex = 2;
            ModuleCheck(workspace.Panel1Collapsed, "切页覆盖了手动收起状态");
            SetControlPanelVisible(true);
            ModuleCheck(view.Browser.ReferenceCount == 5 && view.Windows.Count == 0, "参考通道未默认提供或自动创建了图窗");
            DropForSmoke(0, view.Canvas, new Point(10, 10));
            var window = view.Windows[0]; window.DefaultSeconds = 2; window.RestoreDefault();
            DropSignalForSmoke(ScopeChannel.Reference(1), window.Chart, new Point(100, 65));
            ModuleCheck(window.Chart.Series.Count == 2 && !window.Chart.Series[0].Signal.Equals(window.Chart.Series[1].Signal),
                "参考速度与CH0发生冲突");
            view.Canvas.Place(window, new Rectangle(8, 8, view.Canvas.Width - 16, view.Canvas.Height - 16));
            target.Text = "1.5"; PressEnterForSmoke(target);
            await WaitFor(delegate { return lastSentMotion.Target == 1.5f; }, "参考目标未发送");
            await Task.Delay(180);
            target.Text = "3.5"; currentLimit.Text = "1.2"; await Task.Delay(180);
            ModuleCheck(sentReferences.Last.HasValue && sentReferences.Last.Value.Value(1) == 1.5f &&
                sentReferences.Last.Value.Value(4) != 1.2f, "未提交编辑进入了参考曲线");
            PressEnterForSmoke(target);
            await WaitFor(delegate { return sentReferences.Last.HasValue && sentReferences.Last.Value.Value(1) == 3.5f &&
                sentReferences.Last.Value.Value(4) == 1.2f; }, "实际发送目标和限幅未进入参考曲线");
            await Task.Delay(180); view.RefreshData();
            var series = window.Chart.Series[1];
            ModuleCheck(series.Samples.Length > 0 && series.Signal.IsReference &&
                series.Samples[series.Samples.Length - 1].Value(1) == 3.5f &&
                !series.Signal.Equals(new ScopeChannel(FrameKind.Fast, 1)), "参考与CH数据串线");
            SaveScreenshot(Path.Combine(output, "reference-overlay-inputs.png"));
            window.Chart.Stacked = true;
            DropSignalForSmoke(ScopeChannel.Reference(4), window.Chart, new Point(110, 70));
            ModuleCheck(view.LaneMenu != null, "参考拖入分栏未提供栏位选择");
            var menu = view.LaneMenu; menu.Items[0].PerformClick(); menu.Close();
            await Task.Delay(150); view.RefreshData();
            ModuleCheck(window.Chart.LaneCount == 3 && window.Chart.Series[2].Signal.IsReference, "参考限幅新栏失败");
            SaveScreenshot(Path.Combine(output, "reference-shared-x-inputs.png"));
            view.SetPaused(true); view.RefreshData();
            uint frozenIndex = series.Samples[series.Samples.Length - 1].Index;
            long received = usart.Receiver.Stats().Samples, referenceRevision = sentReferences.Revision;
            target.Text = "2"; PressEnterForSmoke(target);
            await WaitFor(delegate { return lastSentMotion.Target == 2; }, "暂停时参考更新未发送");
            await Task.Delay(150); view.RefreshData();
            ModuleCheck(series.Samples[series.Samples.Length - 1].Index == frozenIndex &&
                usart.Receiver.Stats().Samples > received && sentReferences.Revision > referenceRevision, "暂停显示影响接收/参考或混入实时数据");
            view.SetPaused(false); await Task.Delay(120); view.RefreshData();
            ModuleCheck(series.Samples[series.Samples.Length - 1].Value(1) == 2, "恢复显示未使用最新发送参考");
            int referenceCount = sentReferences.Count;
            view.ClearLayout();
            ModuleCheck(sentReferences.Count == referenceCount && state == SessionState.Running &&
                usart.Receiver.Stats().Recording, "清空图窗改变参考缓存或控制/录波");
            File.WriteAllText(Path.Combine(output, "reference-scope-ui.txt"),
                "PASS: reference inputs and feedback retain bounds/values across tabs; manual panel visibility persists; five reference channels available without auto charts; actual successful target/limit only; CH and reference identities distinct; overlay/new stacked lane; frozen reference snapshot; live acquisition/control/recording and layout clear preserved. Host-arrival approximate alignment only.");
        }
    }
}
