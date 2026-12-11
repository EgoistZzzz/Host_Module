using System;
using System.Drawing;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MotorHost
{
    internal static class DisplayLayout
    {
        internal static int Pixels(int logical, int dpi) { return Scale(logical, 96, dpi); }
        internal static int Scale(int value, int fromDpi, int toDpi)
        { return (int)Math.Round((double)value * toDpi / fromDpi, MidpointRounding.AwayFromZero); }

        internal static Size Minimum(Rectangle area, int dpi)
        {
            return new Size(Math.Min(Pixels(780, dpi), area.Width), Math.Min(Pixels(475, dpi), area.Height));
        }

        internal static Rectangle Fit(Rectangle bounds, Rectangle area, int dpi)
        {
            Size min = Minimum(area, dpi);
            int width = Math.Max(min.Width, Math.Min(bounds.Width, area.Width));
            int height = Math.Max(min.Height, Math.Min(bounds.Height, area.Height));
            int left = Math.Max(area.Left, Math.Min(bounds.Left, area.Right - width));
            int top = Math.Max(area.Top, Math.Min(bounds.Top, area.Bottom - height));
            return new Rectangle(left, top, width, height);
        }

        internal static Size PaneMinimums(int space, int dpi)
        {
            return new Size(Math.Min(Pixels(300, dpi), Math.Max(0, space * 42 / 100)),
                Math.Min(Pixels(650, dpi), Math.Max(0, space * 55 / 100)));
        }
    }

    public sealed partial class MainForm
    {
        bool watchingDisplays;
        SessionSettings pendingWindowLayout;

        void RefreshDisplayLayout()
        {
            if (IsDisposed || !IsHandleCreated) return;
            FitToWorkingArea(Screen.FromHandle(Handle).WorkingArea);
            leftLayoutKey = null;
            ResizeConnectionFields(DeviceDpi);
            usart.RefreshConnectionLayout(DeviceDpi);
            curves.ApplyDisplayScale(DeviceDpi);
            UpdateMeterRows();
            ResizeWorkspace();
            ApplyLogTableDpi();
            Invalidate(true);
        }

        void FitToWorkingArea(Rectangle area)
        {
            if (area.Width < 1 || area.Height < 1) return;
            MinimumSize = DisplayLayout.Minimum(area, DeviceDpi);
            if (WindowState == FormWindowState.Normal)
            {
                Rectangle fitted = DisplayLayout.Fit(Bounds, area, DeviceDpi);
                if (fitted != Bounds) Bounds = fitted;
            }
        }

        protected override void OnShown(EventArgs e)
        {
            if (pendingWindowLayout != null)
            {
                RestoreWindowPlacement(pendingWindowLayout);
                pendingWindowLayout = null;
            }
            RefreshDisplayLayout();
            SystemEvents.DisplaySettingsChanged += DisplaySettingsChanged;
            watchingDisplays = true;
            base.OnShown(e);
        }

        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            base.OnDpiChanged(e);
            if (watchingDisplays) QueueDisplayRefresh();
        }

        void DisplaySettingsChanged(object sender, EventArgs e) { QueueDisplayRefresh(); }

        void QueueDisplayRefresh()
        {
            if (!IsHandleCreated || Disposing || IsDisposed) return;
            try { BeginInvoke(new Action(RefreshDisplayLayout)); }
            catch (InvalidOperationException) { } // The handle may be closing on the UI thread.
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (watchingDisplays)
            {
                watchingDisplays = false;
                SystemEvents.DisplaySettingsChanged -= DisplaySettingsChanged;
            }
            base.OnFormClosed(e);
        }

        void RestoreWindowMonitor(SessionSettings settings)
        {
            if (!settings.Has("form.left") || !settings.Has("form.top")) return;
            int left = settings.Int("form.left", Left, -32000, 32000);
            int top = settings.Int("form.top", Top, -32000, 32000);
            // Keep even a partially visible window on its original screen. A disconnected
            // screen falls back to the default screen selected by WinForms.
            int width = settings.Int("form.width", Width, 1, 10000);
            var caption = new Rectangle(left, top, Math.Min(width, 300), 30);
            foreach (Screen screen in Screen.AllScreens)
                if (screen.WorkingArea.IntersectsWith(caption))
                {
                    StartPosition = FormStartPosition.Manual;
                    Location = caption.Location;
                    break;
                }
        }

        void RestoreWindowPlacement(SessionSettings settings)
        {
            Rectangle area = Screen.FromControl(this).WorkingArea;
            int fromDpi = settings.Int("form.dpi", DeviceDpi, 48, 768);
            int width = DisplayLayout.Scale(settings.Int("form.width", Width, 1, 10000), fromDpi, DeviceDpi);
            int height = DisplayLayout.Scale(settings.Int("form.height", Height, 1, 10000), fromDpi, DeviceDpi);
            if (!settings.Has("form.width")) width = Width;
            if (!settings.Has("form.height")) height = Height;
            MinimumSize = DisplayLayout.Minimum(area, DeviceDpi);
            Bounds = DisplayLayout.Fit(new Rectangle(Location, new Size(width, height)), area, DeviceDpi);
            if (settings.Has("form.split"))
            {
                int saved = settings.Int("form.split", workspace.SplitterDistance, 1, 10000);
                preferredSidebarWidth = DisplayLayout.Scale(saved, fromDpi, 96);
            }
            ResizeWorkspace();
            if (settings.Bool("form.maximized", false)) WindowState = FormWindowState.Maximized;
        }
    }
}
