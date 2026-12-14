using System;
using System.Drawing;
using System.Collections.Generic;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MotorHost
{
    internal static class DisplayLayout
    {
        // The monitor DPI belongs to Windows. Only the main window has a zoom override.
        internal static int DpiFor(Control control)
        {
            var host = control.FindForm() as MainForm;
            return host == null ? control.DeviceDpi : host.LayoutDpi;
        }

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
        static readonly int[] ScaleOptions = { 0, 100, 125, 150, 175, 200 };
        readonly ComboBox displayScale = new ComboBox { Name = "DisplayScale", DropDownStyle = ComboBoxStyle.DropDownList };
        int ScalePercent { get { return ScaleOptions[displayScale.SelectedIndex]; } }
        internal int LayoutDpi
        {
            get { return !watchingDisplays || ScalePercent == 0 ? DeviceDpi : DisplayLayout.Scale(ScalePercent, 100, 96); }
        }
        float appliedZoom = 1;
        // Editors can keep the assigned font while their page is hidden.
        readonly Dictionary<int, Font> zoomFonts = new Dictionary<int, Font>();
        Font LayoutFont(int dpi, bool bold = false, bool mono = false)
        {
            int key = dpi * 4 + (bold ? 1 : 0) + (mono ? 2 : 0);
            Font result;
            if (!zoomFonts.TryGetValue(key, out result))
            {
                float size = Font.Size * dpi / DeviceDpi;
                result = new Font(mono ? "Consolas" : Font.Name, mono ? size * 9 / 9.5f : size,
                    bold ? FontStyle.Bold : FontStyle.Regular);
                zoomFonts.Add(key, result);
            }
            return result;
        }

        ChoiceDisplayButton scaleCaption;
        Control BuildScaleChoice()
        {
            foreach (int percent in ScaleOptions)
                displayScale.Items.Add(percent == 0 ? "跟随 Windows" : "缩放 " + percent + "%");
            displayScale.SelectedIndex = 0;
            var field = Choice(displayScale, out scaleCaption);
            field.Margin = new Padding(6, 1, 0, 1);
            displayScale.SelectedIndexChanged += delegate { if (watchingDisplays) RefreshDisplayLayout(); };
            return field;
        }

        void RestoreScale(SessionSettings settings)
        {
            int percent = settings.Int("form.scalePercent", 0, 0, 200);
            displayScale.SelectedIndex = Math.Max(0, Array.IndexOf(ScaleOptions, percent));
        }

        void ApplyWindowZoom()
        {
            string automatic = "跟随 Windows " + DisplayLayout.Scale(DeviceDpi, 96, 100) + "%";
            if (displayScale.Items[0].ToString() != automatic)
            {
                displayScale.Items[0] = automatic;
                if (ScalePercent == 0) scaleCaption.Text = automatic;
            }
            // PerMonitorV2 already scales the form. Apply only the additional factor to its content.
            float zoom = (float)LayoutDpi / DeviceDpi;
            if (zoom != appliedZoom)
            {
                float factor = zoom / appliedZoom;
                appliedZoom = zoom;
                connectionRoot.SuspendLayout();
                resizingWorkspace = true;
                try { connectionRoot.Scale(new SizeF(factor, factor)); }
                finally { resizingWorkspace = false; connectionRoot.ResumeLayout(); }
            }
            connectionRoot.Font = ScalePercent == 0 ? Font : LayoutFont(LayoutDpi);
            var bold = LayoutFont(LayoutDpi, true);
            canBadge.Font = usartBadge.Font = bold;
            feedbackPosition.Font = feedbackSpeed.Font = feedbackIq.Font = bold;
            preview.Font = logGrid.DefaultCellStyle.Font = LayoutFont(LayoutDpi, false, true);
            logGrid.ColumnHeadersDefaultCellStyle.Font = bold;
            connectionRoot.RowStyles[2].Height = DisplayLayout.Pixels(30, LayoutDpi);
            ((TableLayoutPanel)status.Parent).ColumnStyles[2].Width = DisplayLayout.Pixels(190, LayoutDpi);
        }

        bool watchingDisplays;
        SessionSettings pendingWindowLayout;

        void RefreshDisplayLayout()
        {
            if (IsDisposed || !IsHandleCreated) return;
            ApplyWindowZoom();
            FitToWorkingArea(Screen.FromHandle(Handle).WorkingArea);
            leftLayoutKey = null;
            int dpi = LayoutDpi;
            ResizeConnectionFields(dpi);
            usart.RefreshConnectionLayout(dpi);
            curves.ApplyDisplayScale(dpi);
            usart.Curves.ApplyDisplayScale(dpi);
            UpdateMeterRows();
            ResizeWorkspace();
            ApplyLogTableDpi();
            Invalidate(true);
        }

        void FitToWorkingArea(Rectangle area)
        {
            if (area.Width < 1 || area.Height < 1) return;
            MinimumSize = DisplayLayout.Minimum(area, LayoutDpi);
            if (WindowState == FormWindowState.Normal)
            {
                Rectangle fitted = DisplayLayout.Fit(Bounds, area, LayoutDpi);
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
            watchingDisplays = true;
            RefreshDisplayLayout();
            SystemEvents.DisplaySettingsChanged += DisplaySettingsChanged;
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
            foreach (var font in zoomFonts.Values) font.Dispose();
            zoomFonts.Clear();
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
            MinimumSize = DisplayLayout.Minimum(area, LayoutDpi);
            Bounds = DisplayLayout.Fit(new Rectangle(Location, new Size(width, height)), area, LayoutDpi);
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
