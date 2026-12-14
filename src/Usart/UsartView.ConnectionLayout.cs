using System;
using System.Drawing;
using System.Windows.Forms;

namespace MotorHost.Usart
{
    public sealed partial class UsartView
    {
        readonly Button captureSettings = new MotorHost.UiButton { Text = "采集设置", Name = "UsartCaptureSettings", Visible = false };
        readonly Panel captureSettingsPanel = new Panel { BackColor = Color.White };
        readonly ToolStripDropDown captureSettingsPopup = new ToolStripDropDown { AutoSize = false, Padding = new Padding(1) };
        ToolStripControlHost captureSettingsHost;
        bool arrangingConnection, connectionSettingsCollapsed;
        internal bool ConnectionSettingsCollapsed { get { return connectionSettingsCollapsed; } }
        internal ToolStripDropDown CaptureSettingsPopup { get { return captureSettingsPopup; } }
        internal Control CaptureSettingsSurface { get { return captureSettingsPanel; } }

        static int FieldGroupWidth(Control group)
        {
            if (group == null) return 0;
            int width = group.Padding.Horizontal + group.Margin.Horizontal;
            foreach (Control child in group.Controls) width += child.Width + child.Margin.Horizontal;
            return width;
        }
        static int OccupiedWidth(Control control) { return control.Width + control.Margin.Horizontal; }
        int LogicOptionsWidth()
        {
            int width = OccupiedWidth(logicChannelLabel) + OccupiedWidth(logicChannelField) + OccupiedWidth(logicInvert);
            if (SourceKind == InputSource.LogicUsb) width += OccupiedWidth(logicRateLabel) + OccupiedWidth(logicRate.Parent);
            else width += captureClock.GetPreferredSize(Size.Empty).Width + captureClock.Margin.Horizontal;
            return width;
        }
        void InitializeConnectionLayout()
        {
            commonOptions.AutoSizeMode = logicOptions.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            CurveView.AddButton(ConnectionBar, captureSettings);
            ConnectionBar.Controls.SetChildIndex(captureSettings, ConnectionBar.Controls.IndexOf(connect));
            captureSettingsPanel.Font = Font;
            captureSettingsHost = new ToolStripControlHost(captureSettingsPanel) { AutoSize = false, Margin = Padding.Empty, Padding = Padding.Empty };
            captureSettingsPopup.Items.Add(captureSettingsHost);
            captureSettingsPopup.Renderer = new ToolStripProfessionalRenderer { RoundedEdges = false };
            captureSettings.Click += delegate {
                LayoutCaptureSettings();
                captureSettingsPopup.Show(captureSettings, new Point(0, captureSettings.Height));
                captureSettingsPanel.PerformLayout(); logicOptions.PerformLayout();
            };
            ConnectionBar.SizeChanged += delegate { UpdateConnectionLayout(); };
        }
        void LayoutCaptureSettings()
        {
            int pad = (int)Math.Round(8 * MotorHost.DisplayLayout.DpiFor(this) / 96f), row = (int)Math.Round(34 * MotorHost.DisplayLayout.DpiFor(this) / 96f);
            int width = Math.Max(FieldGroupWidth(sampleRateField), LogicOptionsWidth()) + pad * 2;
            captureSettingsPanel.Size = new Size(width, row * 2 + pad * 2);
            sampleRateField.Location = new Point(pad, pad);
            logicOptions.Location = new Point(pad, pad + row);
            sampleRateField.PerformLayout(); logicOptions.PerformLayout();
            captureSettingsHost.Size = captureSettingsPanel.Size;
            captureSettingsPopup.Size = new Size(width + captureSettingsPopup.Padding.Horizontal,
                captureSettingsPanel.Height + captureSettingsPopup.Padding.Vertical);
        }
        internal void RefreshConnectionLayout(int dpi)
        {
            ConnectionBar.SuspendLayout(); serialOptions.SuspendLayout(); commonOptions.SuspendLayout(); logicOptions.SuspendLayout();
            try
            {
                Font = ConnectionBar.Font;
                captureSettingsPanel.Font = Font;
                ConnectionStrip.SizeField(source.Parent, 160, dpi);
                ConnectionStrip.SizeField(ports.Parent, 112, dpi);
                ConnectionStrip.SizeField(baud.Parent, 124, dpi);
                ConnectionStrip.SizeField(sampleRate.Parent, 124, dpi);
                ConnectionStrip.SizeField(logicChannelField, 64, dpi);
                ConnectionStrip.SizeField(logicRate.Parent, 72, dpi);
                foreach (Label label in new[] { (Label)baudField.Controls[0], (Label)sampleRateField.Controls[0], logicChannelLabel, logicRateLabel })
                    AlignConnectionLabel(label, Font, dpi);
                int logicMargin = MotorHost.DisplayLayout.Pixels(2, dpi);
                logicChannelLabel.Margin = logicRateLabel.Margin = new Padding(logicMargin, 0, logicMargin, 0);
                logicChannelField.Margin = logicRate.Parent.Margin = new Padding(logicMargin);
                foreach (Button button in new[] { refresh, connect, captureSettings })
                    MotorHost.UiButton.ResizeToolbar(button, dpi);
                serialOptions.Size = new Size(OccupiedWidth(ports.Parent) + OccupiedWidth(refresh),
                    MotorHost.DisplayLayout.Pixels(34, dpi));
            }
            finally { logicOptions.ResumeLayout(); commonOptions.ResumeLayout(); serialOptions.ResumeLayout(); ConnectionBar.ResumeLayout(); }
            UpdateConnectionLayout();
            ConnectionBar.PerformLayout();
        }

        void UpdateConnectionLayout()
        {
            if (arrangingConnection || captureSettingsHost == null || ConnectionBar.ClientSize.Width < 1) return;
            bool logic = SourceKind == InputSource.LogicUsb || SourceKind == InputSource.LogicFile;
            int available = Math.Max(1, ConnectionBar.ClientSize.Width - ConnectionBar.Padding.Horizontal);
            int primary = OccupiedWidth(source.Parent) + OccupiedWidth(connect) + 4;
            int fullWidth = primary + CommonOptionsWidth + LogicOptionsWidth();
            bool collapse = logic && fullWidth > available;
            bool wrap = !logic || (collapse && primary + FieldGroupWidth(baudField) + OccupiedWidth(captureSettings) > available);
            if (ConnectionBar.WrapContents != wrap) ConnectionBar.WrapContents = wrap;
            bool wrapCommon = !logic && CommonOptionsWidth > available;
            if (commonOptions.WrapContents != wrapCommon) commonOptions.WrapContents = wrapCommon;
            Size maximum = wrapCommon ? new Size(available, 0) : Size.Empty;
            if (commonOptions.MaximumSize != maximum) commonOptions.MaximumSize = maximum;
            if (collapse == connectionSettingsCollapsed) {
                captureSettings.Visible = collapse;
                return;
            }
            arrangingConnection = true;
            ConnectionBar.SuspendLayout(); commonOptions.SuspendLayout();
            try {
                captureSettingsPopup.Close();
                if (collapse) {
                    captureSettingsPanel.Controls.Add(sampleRateField); captureSettingsPanel.Controls.Add(logicOptions);
                    LayoutCaptureSettings();
                } else {
                    commonOptions.Controls.Add(sampleRateField);
                    ConnectionBar.Controls.Add(logicOptions);
                    ConnectionBar.Controls.SetChildIndex(logicOptions, ConnectionBar.Controls.IndexOf(captureSettings));
                }
                connectionSettingsCollapsed = collapse;
                captureSettings.Visible = collapse;
            } finally {
                commonOptions.ResumeLayout(true); ConnectionBar.ResumeLayout(true);
                arrangingConnection = false;
            }
        }
    }
}
