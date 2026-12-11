using System;
using System.Drawing;
using System.Windows.Forms;
using MotorHost;

namespace PhaseCurrentHost
{
    public sealed partial class CurveView
    {
        internal void SaveLayout(SessionSettings s)
        {
            s.Set("scope.pages", pages.Count); s.Set("scope.selected", pageTabs.SelectedIndex);
            s.Set("scope.nextNumber", nextNumber); s.Set("scope.sync", sync.Checked); s.Set("scope.paused", Paused);
            for (int i = 0; i < pages.Count; i++) {
                var page = pages[i]; string p = "scope.p" + i + ".";
                s.Set(p + "name", page.Tab.Text); s.Set(p + "windows", page.Windows.Count);
                var viewport = (Panel)page.Tab.Controls[0];
                s.Set(p + "scrollX", page.ScrollPending ? page.SavedScroll.X : -viewport.AutoScrollPosition.X);
                s.Set(p + "scrollY", page.ScrollPending ? page.SavedScroll.Y : -viewport.AutoScrollPosition.Y);
                for (int j = 0; j < page.Windows.Count; j++) {
                    var w = page.Windows[j]; var chart = w.Chart; string k = p + "w" + j + ".";
                    s.Set(k + "title", w.TitleBar.Text); s.Set(k + "left", w.Left); s.Set(k + "top", w.Top);
                    s.Set(k + "width", w.Width); s.Set(k + "height", w.Height); s.Set(k + "seconds", w.DefaultSeconds);
                    s.Set(k + "stacked", chart.Stacked); s.Set(k + "follow", chart.FollowTime); s.Set(k + "fitY", chart.FitValues);
                    s.Set(k + "x0", chart.View.X.Minimum); s.Set(k + "x1", chart.View.X.Maximum);
                    s.Set(k + "y0", chart.View.Y.Minimum); s.Set(k + "y1", chart.View.Y.Maximum);
                    s.Set(k + "series", chart.Series.Count);
                    for (int n = 0; n < chart.Series.Count; n++) {
                        var line = chart.Series[n]; string q = k + "s" + n + ".";
                        s.Set(q + "source", (int)line.Signal.Source);
                        s.Set(q + "kind", (int)line.Signal.Kind); s.Set(q + "index", line.Signal.Index); s.Set(q + "lane", line.Lane);
                        s.Set(q + "color", line.Color.ToArgb()); s.Set(q + "autoY", line.AutoY);
                        s.Set(q + "y0", line.Y.Minimum); s.Set(q + "y1", line.Y.Maximum);
                    }
                }
            }
        }
        static PlotAxisRange ReadRange(SessionSettings s, string prefix, PlotAxisRange fallback)
        {
            double low = s.Number(prefix + "0", fallback.Minimum, -1e100, 1e100);
            double high = s.Number(prefix + "1", fallback.Maximum, -1e100, 1e100);
            return high > low ? new PlotAxisRange(low, high) : fallback;
        }
        internal void LoadLayout(SessionSettings s)
        {
            restoringLayout = true;
            try { LoadLayoutCore(s); }
            finally { restoringLayout = false; }
            RefreshNow();
        }
        void LoadLayoutCore(SessionSettings s)
        {
            int count = s.Int("scope.pages", 0, 0, 1000); if (count == 0) return;
            ClearLayout();
            while (pages.Count > 1) { pageTabs.SelectedIndex = pages.Count - 1; DeleteCurrentPage(); }
            pageTabs.SelectedIndex = 0;
            sync.Checked = s.Bool("scope.sync", false);
            for (int i = 0; i < count; i++) {
                string p = "scope.p" + i + "."; string name = s.Text(p + "name", "页面 " + (i + 1));
                try { if (i == 0) RenamePage(name); else AddPage(name); }
                catch (ArgumentException) { if (i > 0) AddPage(null); }
                int nWindows = s.Int(p + "windows", 0, 0, 512);
                for (int j = 0; j < nWindows; j++) {
                    string k = p + "w" + j + "."; int nLines = s.Int(k + "series", 0, 0, 128);
                    PlotWindow w = null;
                    for (int n = 0; n < nLines; n++) {
                        string q = k + "s" + n + ".";
                        var source = (ScopeSource)s.Int(q + "source", 0, 0, (int)ScopeSource.Meter);
                        int index = s.Int(q + "index", -1, 0, 63), kind = s.Int(q + "kind", 0, 0, 2);
                        if (index < 0 || source != ScopeSource.Usart && index >= ScopeChannel.HostNames(source).Length) continue;
                        if (source == ScopeSource.Meter) Browser.EnableMeter();
                        var key = source == ScopeSource.Usart ? new ScopeChannel((FrameKind)kind, index) : new ScopeChannel(source, index);
                        int lane = w == null ? -1 : s.Int(q + "lane", w.Chart.GroupCount, 0, 63);
                        if (w != null && lane >= w.Chart.GroupCount) lane = -1;
                        w = BindChannel(key, w, new Point(8, 8), lane, true);
                        var line = w.Chart.Series.Find(delegate(ScopeSeries item) { return item.Signal.Equals(key); });
                        w.SetSeriesColor(line, Color.FromArgb(s.Int(q + "color", line.Color.ToArgb(), int.MinValue, int.MaxValue)));
                        line.Y = ReadRange(s, q + "y", line.Y); line.AutoY = s.Bool(q + "autoY", line.AutoY);
                        w.SetAvailability(line, false);
                    }
                    if (w == null) continue;
                    w.TitleBar.Text = s.Text(k + "title", w.TitleBar.Text);
                    Canvas.Place(w, new Rectangle(s.Int(k + "left", 8, 0, 32000), s.Int(k + "top", 8, 0, 32000),
                        s.Int(k + "width", 500, 1, 16000), s.Int(k + "height", 300, 1, 16000)));
                    w.DefaultSeconds = s.Number(k + "seconds", .5, .00005, CurrentHistory.MaximumRetentionSeconds);
                    w.Chart.Stacked = s.Bool(k + "stacked", false); w.Chart.FollowTime = s.Bool(k + "follow", true);
                    w.Chart.View.X = ReadRange(s, k + "x", w.Chart.View.X);
                    w.Chart.View.Y = ReadRange(s, k + "y", w.Chart.View.Y);
                    if (!w.Chart.Stacked) w.Chart.FitValues = s.Bool(k + "fitY", true);
                }
                CurrentPage.SavedScroll = new Point(s.Int(p + "scrollX", 0, 0, 32000), s.Int(p + "scrollY", 0, 0, 32000));
                CurrentPage.ScrollPending = true;
            }
            nextNumber = Math.Max(nextNumber, s.Int("scope.nextNumber", nextNumber, 1, 100000));
            pageTabs.SelectedIndex = s.Int("scope.selected", 0, 0, pages.Count - 1);
            if (s.Bool("scope.paused", false)) SetPaused(true);
            dirty = true; QueueRestoreScroll();
        }
    }
}
