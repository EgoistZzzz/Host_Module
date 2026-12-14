using System;
using System.Collections.Concurrent;
using System.Drawing;
using System.Globalization;
using System.IO.Ports;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MotorHost
{
    public sealed partial class MainForm
    {
        readonly TorqueMeterHistory meterHistory = new TorqueMeterHistory();
        readonly ConcurrentQueue<Action> meterUpdates = new ConcurrentQueue<Action>();
        readonly ComboBox meterTransport = new ComboBox { Name = "MeterTransport", DropDownStyle = ComboBoxStyle.DropDownList };
        readonly ComboBox meterPort = new ComboBox { Name = "MeterSerialPort", DropDownStyle = ComboBoxStyle.DropDown };
        readonly TextBox meterBaud = new TextBox(), meterListenAddress = new TextBox(), meterPeer = new TextBox(), meterTcpPort = new TextBox();
        readonly Button meterConnect = new UiButton { Text = "连接仪表" };
        readonly Label meterStatus = LabelFor("未连接");
        TableLayoutPanel meterGrid;
        Task meterTask;
        CancellationTokenSource meterCancellation;
        string meterActivePort;

        void BuildMeterTab()
        {
            var tab = new TabPage("扭矩仪") { BackColor = UiTheme.AppBackground, Padding = Padding.Empty };
            tabs.TabPages.Add(tab);
            var card = Card("扭矩功率仪");
            card.Padding = new Padding(12, 30, 12, 6);
            tab.Controls.Add(card);
            meterGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 8, Margin = Padding.Empty };
            meterGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));
            meterGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60));
            for (int i = 0; i < 8; i++) meterGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            card.Controls.Add(meterGrid);
            meterTransport.Items.AddRange(new object[] { "串口", "网口 TCP" });
            AddMeterRow("连接方式", Choice(meterTransport), 0);
            AddMeterRow("仪表串口", EditableChoice(meterPort), 1);
            AddMeterRow("波特率", Edit(meterBaud, "9600"), 2);
            AddMeterRow("本机监听 IP", Edit(meterListenAddress, "0.0.0.0"), 3);
            AddMeterRow("仪表 IP", Edit(meterPeer, "192.168.2.201"), 4);
            AddMeterRow("TCP 端口", Edit(meterTcpPort, "4197"), 5);

            var plot = new UiButton { Text = "显示测量曲线", Name = "ShowMeterCurves", Dock = DockStyle.Fill };
            plot.Click += delegate { monitorTabs.SelectedIndex = 2; usart.ShowCurveTab(); usart.Curves.ShowMeterCurves(); };
            meterConnect.Dock = DockStyle.Fill;
            meterConnect.Click += delegate { ToggleMeter(); };
            meterGrid.Controls.Add(meterConnect, 0, 6); meterGrid.Controls.Add(plot, 1, 6);
            meterGrid.Controls.Add(meterStatus, 0, 7); meterGrid.SetColumnSpan(meterStatus, 2);
            help.SetToolTip(meterListenAddress, "填本机接仪表的网卡 IP。0.0.0.0 允许在任一本机网卡上接收指定仪表。");
            help.SetToolTip(meterPeer, "填写扭矩仪的 IPv4 地址。连接到监听端口后，仪表会收到读取请求。");
            meterTransport.SelectedIndexChanged += delegate { UpdateMeterRows(); };
            meterTransport.SelectedIndex = 0;
            RefreshMeterPorts();
        }

        void AddMeterRow(string caption, Control field, int row)
        { meterGrid.Controls.Add(LabelFor(caption), 0, row); meterGrid.Controls.Add(field, 1, row); }

        void UpdateMeterRows()
        {
            bool serial = meterTransport.SelectedIndex == 0;
            for (int row = 1; row <= 5; row++)
            {
                bool visible = row <= 2 ? serial : !serial;
                meterGrid.RowStyles[row].Height = visible ? DisplayLayout.Pixels(30, LayoutDpi) : 0;
                for (int column = 0; column < 2; column++) meterGrid.GetControlFromPosition(column, row).Visible = visible;
            }
            leftLayoutKey = null;
            ResizeLeftPanels();
        }

        void RefreshMeterPorts()
        {
            string previous = meterPort.Text;
            string[] entries = SerialPort.GetPortNames(); Array.Sort(entries, StringComparer.OrdinalIgnoreCase);
            meterPort.Items.Clear(); meterPort.Items.AddRange(entries);
            meterPort.Text = previous;
        }

        bool MeterUsesPort(string port)
        {
            return meterActivePort != null && meterTask != null &&
                string.Equals(meterActivePort, port.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        void ToggleMeter()
        {
            if (meterTask != null)
            {
                meterConnect.Enabled = false;
                meterCancellation.Cancel();
                return;
            }
            try
            {
                Action<Action<TorqueReading>, Action<MeterState>, CancellationToken> read;
                if (meterTransport.SelectedIndex == 0)
                {
                    RefreshMeterPorts();
                    string port = meterPort.Text.Trim();
                    int baud;
                    if (port.Length == 0 || !int.TryParse(meterBaud.Text, out baud) || baud <= 0)
                        throw new ArgumentException("请输入仪表 COM 口和有效波特率。");
                    if (usart.UsesSerialPort(port) || state != SessionState.Disconnected && connectionType.SelectedIndex == 0 &&
                        string.Equals(ports.Text.Trim(), port, StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException("该 COM 口已用于 CAN 或 USART，请为仪表选择独立端口。");
                    read = (sample, status, stop) => TorqueMeter.ReadSerial(port, baud, sample, status, stop);
                    meterActivePort = port;
                }
                else
                {
                    IPAddress local, peer; int port;
                    if (!IPAddress.TryParse(meterListenAddress.Text.Trim(), out local) || local.AddressFamily != AddressFamily.InterNetwork ||
                        !IPAddress.TryParse(meterPeer.Text.Trim(), out peer) || peer.AddressFamily != AddressFamily.InterNetwork ||
                        peer.Equals(IPAddress.Any) || !int.TryParse(meterTcpPort.Text, out port) || port < 1 || port > 65535)
                        throw new ArgumentException("请填写本机 IPv4、仪表 IPv4 和 1～65535 之间的监听端口。");
                    read = (sample, status, stop) => {
                        var listener = new TcpListener(local, port) { ExclusiveAddressUse = true };
                        TorqueMeter.ReadNetwork(listener, peer, sample, status, stop);
                    };
                }
                usart.Curves.Browser.EnableMeter();
                meterHistory.Break();
                SetMeterStatus("正在连接…");
                SetMeterConnectionControls(true);
                meterCancellation = new CancellationTokenSource();
                var cancellation = meterCancellation.Token;
                meterTask = Task.Run(delegate
                {
                    try
                    {
                        read(value => meterUpdates.Enqueue(() => meterHistory.Add(value)),
                            phase => meterUpdates.Enqueue(() => UpdateMeterState(phase)), cancellation);
                    }
                    catch (Exception ex)
                    {
                        if (!cancellation.IsCancellationRequested) meterUpdates.Enqueue(() => SetMeterStatus("连接失败：" + ex.Message));
                    }
                });
            }
            catch (Exception ex) { SetMeterStatus(ex.Message); }
        }

        void UpdateMeterState(MeterState phase)
        {
            switch (phase)
            {
                case MeterState.Listening:
                    meterHistory.Break();
                    SetMeterStatus("等待仪表接入 TCP " + meterTcpPort.Text + "…");
                    break;
                case MeterState.Waiting: SetMeterStatus("已连接，等待仪表回包…"); break;
                case MeterState.Receiving: SetMeterStatus("正在接收"); break;
                case MeterState.TimedOut:
                    meterHistory.Break();
                    SetMeterStatus("仪表回包超时，继续等待…");
                    break;
            }
        }

        void SetMeterStatus(string text)
        {
            meterStatus.Text = text;
            help.SetToolTip(meterStatus, text);
        }

        void SetMeterConnectionControls(bool running)
        {
            meterTransport.Enabled = meterPort.Enabled = meterBaud.Enabled = meterListenAddress.Enabled =
                meterPeer.Enabled = meterTcpPort.Enabled = !running;
            meterConnect.Enabled = true;
            meterConnect.Text = running ? "断开仪表" : "连接仪表";
        }

        void DrainMeter()
        {
            Action update;
            while (meterUpdates.TryDequeue(out update)) update();
            if (meterTask == null || !meterTask.IsCompleted) return;
            if (meterCancellation.IsCancellationRequested) SetMeterStatus("未连接");
            meterCancellation.Dispose(); meterCancellation = null;
            meterTask = null; meterActivePort = null;
            SetMeterConnectionControls(false);
        }

        async Task StopMeterAsync()
        {
            if (meterTask == null) return;
            meterCancellation.Cancel();
            await meterTask;
            DrainMeter();
        }

        void SaveMeterSettings(SessionSettings settings)
        {
            SaveChoice(settings, "meter.transport", meterTransport);
            settings.Set("meter.port", meterPort.Text);
            settings.Set("meter.baud", meterBaud.Text);
            settings.Set("meter.address", meterListenAddress.Text);
            settings.Set("meter.peer", meterPeer.Text);
            settings.Set("meter.tcpPort", meterTcpPort.Text);
        }

        void LoadMeterSettings(SessionSettings settings)
        {
            LoadChoice(settings, "meter.transport", meterTransport);
            meterPort.Text = settings.Text("meter.port", meterPort.Text);
            meterBaud.Text = settings.Text("meter.baud", meterBaud.Text);
            meterListenAddress.Text = settings.Text("meter.address", meterListenAddress.Text);
            meterPeer.Text = settings.Text("meter.peer", meterPeer.Text);
            meterTcpPort.Text = settings.Text("meter.tcpPort", meterTcpPort.Text);
        }
    }
}
