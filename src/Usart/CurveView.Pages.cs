using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace PhaseCurrentHost
{
    public sealed partial class CurveView
    {
        sealed class ScopePage
        {
            internal readonly TabPage Tab;
            internal readonly PlotCanvas Canvas = new PlotCanvas();
            internal readonly List<PlotWindow> Windows = new List<PlotWindow>();
            internal Point SavedScroll;
            internal int SavedScrollDpi;
            internal bool ScrollPending { get { return SavedScrollDpi != 0; } }
            internal Point ScrollAt(int dpi)
            {
                if (!ScrollPending)
                {
                    Point position = ((Panel)Tab.Controls[0]).AutoScrollPosition;
                    return new Point(-position.X, -position.Y);
                }
                return new Point(MotorHost.DisplayLayout.Scale(SavedScroll.X, SavedScrollDpi, dpi),
                    MotorHost.DisplayLayout.Scale(SavedScroll.Y, SavedScrollDpi, dpi));
            }
            internal ScopePage(string name)
            {
                Tab = new TabPage(name) { Padding = Padding.Empty, BackColor = Color.White };
                var viewport = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Margin = Padding.Empty,
                    Name = "PlotViewport", BackColor = Color.FromArgb(245, 248, 252) };
                Canvas.Dock = DockStyle.None; Canvas.Location = Point.Empty;
                viewport.Controls.Add(Canvas); Tab.Controls.Add(viewport);
                viewport.SizeChanged += delegate { Canvas.UpdateExtent(); };
            }
        }
        readonly TabControl pageTabs = new TabControl { Dock = DockStyle.Fill, Name = "ScopePages",
            Padding = new Point(14, 5) };
        readonly List<ScopePage> pages = new List<ScopePage>();
        int nextPage = 1;
        bool changingPages;
        ScopePage CurrentPage { get { return pages[Math.Max(0, pageTabs.SelectedIndex)]; } }
        internal int PageCount { get { return pages.Count; } }
        internal string PageName { get { return CurrentPage.Tab.Text; } }
        internal int SelectedPage { get { return pageTabs.SelectedIndex; } set { pageTabs.SelectedIndex = value; } }

        void InitializePages()
        {
            AddPage(null);
            pageTabs.SelectedIndexChanged += delegate {
                if (changingPages || pageTabs.SelectedIndex < 0) return;
                if (LaneMenu != null) LaneMenu.Close();
                EndDrag(); active = null; dirty = true; frameRevision++;
                Canvas.UpdateExtent(); QueueRestoreScroll(); RefreshNow();
            };
            pageTabs.MouseDoubleClick += delegate(object sender, MouseEventArgs e) {
                for (int i = 0; i < pageTabs.TabCount; i++)
                    if (pageTabs.GetTabRect(i).Contains(e.Location)) { pageTabs.SelectedIndex = i; RenameCurrentPage(); break; }
            };
            var menu = new ContextMenuStrip();
            menu.Items.Add("新建页面", null, delegate { AddPage(null); });
            menu.Items.Add("重命名页面…", null, delegate { RenameCurrentPage(); });
            var delete = menu.Items.Add("删除当前页", null, delegate {
                if (CurrentPage.Windows.Count > 0 && MessageBox.Show(this, "删除当前页及其中的图窗？采样缓存和记录将继续保留。",
                    "删除绘图页", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
                DeleteCurrentPage();
            });
            menu.Opening += delegate { delete.Enabled = pages.Count > 1; };
            pageTabs.MouseDown += delegate(object sender, MouseEventArgs e) {
                if (e.Button != MouseButtons.Right) return;
                for (int i = 0; i < pageTabs.TabCount; i++)
                    if (pageTabs.GetTabRect(i).Contains(e.Location)) { pageTabs.SelectedIndex = i; menu.Show(pageTabs, e.Location); break; }
            };
            pageTabs.Disposed += delegate { menu.Dispose(); };
        }

        void QueueRestoreScroll()
        {
            if (!IsHandleCreated || !Visible || pages.Count == 0 || pageTabs.SelectedIndex < 0) return;
            var page = CurrentPage;
            if (!page.ScrollPending) return;
            BeginInvoke(new MethodInvoker(delegate {
                if (IsDisposed || !Visible || pageTabs.SelectedTab != page.Tab || !page.ScrollPending) return;
                page.Canvas.UpdateExtent();
                ((Panel)page.Tab.Controls[0]).AutoScrollPosition = page.ScrollAt(MotorHost.DisplayLayout.DpiFor(this));
                page.SavedScrollDpi = 0;
            }));
        }

        internal void AddPage(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) {
                do { name = "页面 " + nextPage++; } while (pages.Exists(delegate(ScopePage p) { return p.Tab.Text == name; }));
            }
            name = ValidatePageName(name, null);
            var page = new ScopePage(name); pages.Add(page);
            RegisterDropSurface(page.Canvas);
            page.Canvas.SizeChanged += delegate { dirty = true; frameRevision++; };
            pageTabs.TabPages.Add(page.Tab); pageTabs.SelectedTab = page.Tab;
            page.Canvas.UpdateExtent(); dirty = true; frameRevision++;
        }
        string ValidatePageName(string name, ScopePage current)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0 || name.Length > 24 || name.IndexOfAny(new[] { '\r', '\n', '\t' }) >= 0)
                throw new ArgumentException("页面名称请输入 1～24 个字符。");
            if (pages.Exists(delegate(ScopePage page) { return page != current && string.Equals(page.Tab.Text, name, StringComparison.OrdinalIgnoreCase); }))
                throw new ArgumentException("已有同名页面，请使用其他名称。");
            return name;
        }
        internal void RenamePage(string name) { CurrentPage.Tab.Text = ValidatePageName(name, CurrentPage); }
        void RenameCurrentPage()
        {
            using (var dialog = new Form { Text = "页面名称", StartPosition = FormStartPosition.CenterParent,
                ClientSize = new Size(340, 116), FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false, MinimizeBox = false, Font = Font, BackColor = Color.White }) {
                var name = new TextBox { MaxLength = 24 };
                var field = MotorHost.MainForm.Edit(name, PageName); field.Dock = DockStyle.None; field.SetBounds(16, 18, 308, 32);
                var ok = new MotorHost.UiButton { Text = "确定" }; MotorHost.UiButton.ToolbarSize(ok); ok.Location = new Point(150, 68);
                var cancel = new MotorHost.UiButton { Text = "取消", DialogResult = DialogResult.Cancel }; MotorHost.UiButton.ToolbarSize(cancel); cancel.Location = new Point(240, 68);
                ok.Click += delegate { try { RenamePage(name.Text); dialog.DialogResult = DialogResult.OK; }
                    catch (ArgumentException ex) { MessageBox.Show(dialog, ex.Message, "页面名称"); } };
                dialog.Controls.AddRange(new Control[] { field, ok, cancel }); dialog.AcceptButton = ok; dialog.CancelButton = cancel;
                dialog.Shown += delegate { name.Focus(); name.SelectAll(); }; dialog.ShowDialog(FindForm());
            }
        }
        internal void DeleteCurrentPage()
        {
            if (pages.Count <= 1) return;
            if (LaneMenu != null) LaneMenu.Close();
            EndDrag(); frameRevision++; dirty = true; active = null;
            var page = CurrentPage;
            int index = pageTabs.SelectedIndex;
            changingPages = true;
            try { pages.Remove(page); pageTabs.TabPages.Remove(page.Tab); page.Tab.Dispose(); }
            finally { changingPages = false; }
            pageTabs.SelectedIndex = Math.Min(index, pages.Count - 1); RefreshNow();
        }
    }
}
