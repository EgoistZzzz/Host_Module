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
        async Task VerifyWorkspacePages(string output)
        {
            var view = usart.Curves;
            SetControlPanelVisible(true); SetPreviewExpanded(true); usart.ShowCurveTab();
            await Task.Delay(100);
            ModuleCheck(preview.Visible && copy.Visible && preview.Parent.Height > 100 && preview.Height > 50 && copy.Top > 0,
                "重新展开侧栏/预览后仍为空白或复制按钮被裁切");
            File.WriteAllText(Path.Combine(output, "preview-after-toggle.txt"),
                "expanded=" + previewExpanded + " preview=" + preview.Visible + "/" + preview.Bounds +
                " parent=" + preview.Parent.Visible + "/" + preview.Parent.Bounds + " card=" + preview.Parent.Parent.Visible + "/" + preview.Parent.Parent.Bounds +
                " copy=" + copy.Visible + "/" + copy.Bounds + " left=" + leftContent.Bounds);
            view.ClearLayout(); view.RenamePage("电流观察");
            DropForSmoke(0, view.Canvas, new Point(8, 8));
            var first = view.Windows[0]; first.DefaultSeconds = .05; first.RestoreDefault();
            DropForSmoke(1, first.Chart, new Point(120, 75));
            first.Chart.Stacked = true;
            view.Canvas.Place(first, new Rectangle(8, 8, view.Canvas.Parent.ClientSize.Width - 32, 320));
            var originalCanvas = view.Canvas;
            var originalBounds = first.Bounds;
            view.AddPage("速度与参考");
            ModuleCheck(view.PageCount == 2 && view.Windows.Count == 0, "新页面未保持空白");
            DropForSmoke(2, view.Canvas, new Point(8, 8));
            var second = view.Windows[0]; second.DefaultSeconds = .05; second.RestoreDefault();
            DropSignalForSmoke(ScopeChannel.Reference(1), second.Chart, new Point(150, 70));
            second.Chart.Stacked = true;
            view.Canvas.Place(second, new Rectangle(8, 8, view.Canvas.Parent.ClientSize.Width - 32, 330));
            await Task.Delay(250); view.RefreshData();
            SaveScreenshot(Path.Combine(output, "workspace-page-reference.png"));
            var stats = usart.Receiver.Stats(); int can = StatusCount;
            for (int i = 0; i < 8; i++) { view.SelectedPage = i % 2; await Task.Delay(35); }
            view.SelectedPage = 0; view.RefreshData();
            ModuleCheck(view.Canvas == originalCanvas && view.Windows.Count == 1 && view.Windows[0] == first &&
                first.Bounds == originalBounds && first.Chart.Series.Count == 2 && first.Chart.Stacked, "切页丢失布局或绑定");
            bool duplicate = false;
            try { view.RenamePage("速度与参考"); } catch (ArgumentException) { duplicate = true; }
            ModuleCheck(duplicate && view.PageName == "电流观察", "同名页面未验证");
            var canvas = view.Canvas;
            DropForSmoke(8, canvas, new Point(20, 350));
            var overflow = view.Windows[1]; overflow.DefaultSeconds = .05; overflow.RestoreDefault();
            Rectangle viewport = canvas.Parent.ClientRectangle;
            canvas.Place(overflow, new Rectangle(viewport.Width + 100, viewport.Height + 80, 480, 250));
            await Task.Delay(100);
            var scroll = (Panel)canvas.Parent;
            ModuleCheck(scroll.HorizontalScroll.Visible && scroll.VerticalScroll.Visible && canvas.ClientRectangle.Contains(overflow.Bounds),
                "超出可见区的图窗没有扩展画布与双向滚动条");
            scroll.AutoScrollPosition = new Point(overflow.Left - 24, overflow.Top - 24); await Task.Delay(80);
            Point samplePoint = overflow.Chart.PointToScreen(new Point(120, 70));
            ModuleCheck(canvas.IsVisiblePoint(samplePoint) && canvas.WindowAt(canvas.PointToClient(samplePoint)) == overflow,
                "滚动后图窗命中坐标偏移");
            DropForSmoke(3, overflow.Chart, new Point(120, 70));
            ModuleCheck(overflow.Chart.Series.Count == 2, "滚动后拖入已有图失败");
            view.RefreshData(); SaveScreenshot(Path.Combine(output, "workspace-scrolled.png"));
            scroll.AutoScrollPosition = Point.Empty;
            canvas.Place(overflow, new Rectangle(8, first.Bottom + 12, first.Width, 280));
            await Task.Delay(180); view.RefreshData();
            SaveScreenshot(Path.Combine(output, "workspace-page-current.png"));
            view.AddPage("临时页"); DropForSmoke(4, view.Canvas, new Point(8, 8));
            var removed = view.Windows[0]; view.RequestRefreshData(); view.DeleteCurrentPage();
            await Task.Delay(80); view.RefreshData();
            ModuleCheck(view.PageCount == 2 && removed.IsDisposed && view.Windows.Count == 1 && view.Windows[0] == second,
                "删除页面后图窗或异步任务状态无效");
            view.SelectedPage = 0; view.ClearLayout();
            view.SelectedPage = 1;
            ModuleCheck(view.Windows.Count == 1 && view.Windows[0] == second, "清空本页影响了其他页");
            var after = usart.Receiver.Stats();
            ModuleCheck(after.Samples > stats.Samples && after.Recording && after.RecordWritten > stats.RecordWritten &&
                state == SessionState.Running && StatusCount > can, "分页、滚动或清空布局影响采集/录波/CAN");
            ModuleCheck(usart.ConnectionDot.DotColor == UiTheme.Success, "USART 接收指示灯未亮");
            File.WriteAllText(Path.Combine(output, "workspace-pages.txt"),
                "PASS: independent named pages, duplicate-name validation, selected-page refresh and stale-frame rejection, layout/lane preservation on switching, two-axis scrolling and exact hit/drop coordinates after scroll, page deletion while display preparation is pending, clear-current-page isolation, CAN/acquisition/recording continue; USART live status lamp. Synthetic inputs only.");
        }
    }
}
