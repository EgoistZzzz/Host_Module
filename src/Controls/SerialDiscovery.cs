using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO.Ports;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MotorHost
{
    internal enum ProbeKind { Meter, Can, Usart, MeterStream, MeterAuto }

    internal sealed class ProbeResponse
    {
        readonly TorqueMeterDecoder meter = new TorqueMeterDecoder();
        readonly Usart.StreamParser parser = new Usart.StreamParser();
        readonly StringBuilder text = new StringBuilder();
        int consecutive, channels;
        readonly MeterStreamDecoder stream = new MeterStreamDecoder(1, 0);
        bool found;
        internal bool ReliableStream
        {
            get { return consecutive >= 3 && parser.ValidBytes * 5 >= (parser.Bytes - parser.BufferedBytes) * 4; }
        }

        internal bool Feed(ProbeKind kind, byte[] bytes, int count)
        {
            if (kind == ProbeKind.MeterStream)
                stream.Feed(bytes, count, value => { if (stream.Consecutive >= 3) found = true; });
            else if (kind == ProbeKind.Meter)
                meter.Feed(bytes, count, value => found = true);
            else if (kind == ProbeKind.Can)
            {
                text.Append(Encoding.ASCII.GetString(bytes, 0, count));
                // CANable 2 firmware can return a git revision and repository instead of Vhhss.
                found = Regex.IsMatch(text.ToString(),
                    @"(?:^|[\r\n])(?:V[0-9A-Fa-f]{4}|[0-9a-fA-F]{7,40}(?:-dirty)? github\.com/[\w.-]+/canable2\.git)\r");
                if (text.Length > 128) text.Remove(0, text.Length - 128);
            }
            else parser.Feed(bytes, 0, count, block => {
                if (block.BreakBefore || block.ChannelCount != channels) consecutive = 0;
                channels = block.ChannelCount;
                foreach (float value in block.Values)
                    if (!Usart.WireProtocol.Finite(value)) { consecutive = 0; return; }
                if (++consecutive >= 3) found = true;
            });
            return found;
        }
    }

    internal static class SerialDiscovery
    {
        internal sealed class MeterMatch
        {
            internal int Mode, Baud;
            public override string ToString() { return "模式 " + Mode + " · " + Baud; }
        }

        internal static MeterMatch FindInstrument(string port, int preferred, bool query, CancellationToken stop)
        {
            var speeds = new List<int>();
            foreach (int baud in new[] { preferred, 115200, 38400, 19200, 57600, 9600, 4800, 2400, 1200 })
                if (baud > 0 && !speeds.Contains(baud)) speeds.Add(baud);
            bool traffic = false;
            foreach (int baud in speeds)
            {
                stop.ThrowIfCancellationRequested();
                using (var link = new SerialPort(port, baud, Parity.None, 8, StopBits.One))
                {
                    link.ReadTimeout = 100;
                    link.Open();
                    if (stop.WaitHandle.WaitOne(100)) return null;
                    traffic |= link.BytesToRead > 0;
                    link.DiscardInBuffer();
                    var decoders = new[] { new MeterStreamDecoder(1, 0, 3), new MeterStreamDecoder(1, 0, 0),
                        new MeterStreamDecoder(1, 0, 2) };
                    var buffer = new byte[4096];
                    var timer = Stopwatch.StartNew();
                    while (timer.ElapsedMilliseconds < Math.Max(350, 1600000 / baud) && !stop.WaitHandle.WaitOne(10))
                    {
                        int n = Math.Min(buffer.Length, link.BytesToRead);
                        if (n == 0) continue;
                        traffic = true;
                        n = link.Read(buffer, 0, n);
                        foreach (var parser in decoders)
                        {
                            parser.Feed(buffer, n, null);
                            if (parser.Matched) return new MeterMatch { Mode = parser.Mode, Baud = baud };
                        }
                    }
                }
            }
            if (query && !traffic)
                foreach (int baud in speeds)
                {
                    stop.ThrowIfCancellationRequested();
                    string result = Probe(port, baud, ProbeKind.Meter, stop);
                    if (result == null) return new MeterMatch { Mode = 1, Baud = baud };
                    if (result != "无数据") break;
                }
            return null;
        }

        internal static string Probe(string port, int baud, ProbeKind kind, CancellationToken stop)
        {
            using (var link = new SerialPort(port, baud, Parity.None, 8, StopBits.One))
            {
                link.ReadTimeout = 100; link.WriteTimeout = 150;
                link.Open();
                var response = new ProbeResponse();
                var buffer = new byte[4096];
                bool passive = kind == ProbeKind.Usart || kind == ProbeKind.MeterStream;
                // USB adapters can deliver several frames buffered at the previous baud.
                if (passive)
                {
                    if (stop.WaitHandle.WaitOne(100)) return "取消";
                    link.DiscardInBuffer();
                }
                if (!passive && stop.WaitHandle.WaitOne(100)) return "取消";
                if (!passive && link.BytesToRead > 0) return "已有数据流，跳过发送";
                int total = 0;
                for (int i = 0; i < (passive ? 1 : 2) && !stop.IsCancellationRequested; i++)
                {
                    if (kind == ProbeKind.Can) link.Write("V\r");
                    if (kind == ProbeKind.Meter)
                    {
                        byte[] request = TorqueMeterDecoder.Request;
                        link.Write(request, 0, request.Length);
                    }
                    var timer = Stopwatch.StartNew();
                    while (timer.ElapsedMilliseconds < (passive ? 1000 : 400) && !stop.WaitHandle.WaitOne(10))
                    {
                        int n = Math.Min(buffer.Length, link.BytesToRead);
                        if (n == 0) continue;
                        n = link.Read(buffer, 0, n);
                        total += n;
                        bool match = response.Feed(kind, buffer, n);
                        if (kind == ProbeKind.Usart ? timer.ElapsedMilliseconds >= 100 && response.ReliableStream : match) return null;
                    }
                }
                return total == 0 ? "无数据" : "协议不符";
            }
        }

        internal static bool Show(Control owner, ComboBox box, int baud, ProbeKind kind, Func<string, bool> busy,
            Action<MeterMatch> apply = null, bool poll = false)
        {
            bool auto = kind == ProbeKind.MeterAuto;
            string mode = auto ? "先监听主动上传，自动匹配串口、模式和波特率。" :
                kind == ProbeKind.MeterStream ? "被动监听模式 3（连续 3 帧 CRC 正确）" : kind == ProbeKind.Meter ? "Modbus 03 读取地址 1 的测量值" :
                kind == ProbeKind.Can ? "SLCAN 版本查询 V（不启用 CAN 总线）" : "被动监听 JustFloat（不发送数据）";
            using (var dialog = new Form { Text = "查找串口 · " + baud + " 8N1", Font = owner.Font,
                StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(510, 340),
                AutoScaleMode = AutoScaleMode.Font, MinimizeBox = false, MaximizeBox = false,
                FormBorderStyle = FormBorderStyle.FixedDialog, Padding = new Padding(10) })
            using (var stop = new CancellationTokenSource())
            {
                if (auto) dialog.Text = "自动查找扭矩仪 · 8N1";
                var hint = new Label { Text = mode + "\n请取消勾选无关设备，再开始查找。", Dock = DockStyle.Top, Height = 56 };
                var query = new CheckBox { Dock = DockStyle.Top, Height = 32, Checked = poll,
                    Text = "静默端口同时查找模式 1（发送地址 1 的只读请求）" };
                var list = new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true, IntegralHeight = false };
                var start = new Button { Text = "开始查找", Dock = DockStyle.Bottom, Height = 38 };
                var status = new Label { Dock = DockStyle.Bottom, Height = 45, TextAlign = ContentAlignment.MiddleLeft };
                dialog.Controls.AddRange(new Control[] { list, query, hint, status, start });
                query.Visible = auto;
                var names = SerialPortChoice.DeviceNames();
                var ports = new List<string>();
                foreach (string port in box.Items)
                {
                    if (busy(port)) continue;
                    string name; names.TryGetValue(port, out name);
                    ports.Add(port); list.Items.Add(SerialPortChoice.Label(port, name), true);
                }
                if (ports.Count == 0) { status.Text = "没有可用串口"; start.Enabled = false; }
                bool running = false;
                dialog.FormClosing += (s, e) => {
                    if (running) { stop.Cancel(); e.Cancel = true; }
                };
                start.Click += async delegate {
                    if (running) { stop.Cancel(); return; }
                    if (list.CheckedItems.Count == 0) { status.Text = "请选择候选串口"; return; }
                    running = true; list.Enabled = false; start.Text = "取消查找";
                    bool allowPoll = query.Checked;
                    query.Enabled = false;
                    MeterMatch detected = null;
                    var matches = new List<string>();
                    for (int i = 0; i < ports.Count && !stop.IsCancellationRequested; i++)
                    {
                        if (!list.GetItemChecked(i)) continue;
                        string port = ports[i], result;
                        status.Text = "正在检查 " + port;
                        MeterMatch match = null;
                        try {
                            if (auto) {
                                match = await Task.Run(() => FindInstrument(port, baud, allowPoll, stop.Token));
                                result = match == null ? "未匹配" : null;
                                if (match != null) detected = match;
                            } else result = await Task.Run(() => Probe(port, baud, kind, stop.Token));
                        }
                        catch (OperationCanceledException) { break; }
                        catch (UnauthorizedAccessException) { result = "占用或无权限"; }
                        catch (Exception ex) { result = ex.Message; }
                        if (result == null) matches.Add(port);
                        list.Items[i] = port + "  ·  " + (result ?? (match == null ? "协议匹配" : match.ToString()));
                    }
                    running = false;
                    if (stop.IsCancellationRequested) { dialog.Close(); return; }
                    if (matches.Count == 1)
                    {
                        box.SelectedItem = matches[0];
                        if (detected != null && apply != null) apply(detected);
                        dialog.DialogResult = DialogResult.OK;
                        return;
                    }
                    status.Text = matches.Count == 0 ? "未匹配，请检查波特率和设备状态。" :
                        "多路匹配，请关闭窗口后手选：" + string.Join("、", matches);
                    list.Enabled = query.Enabled = true; start.Text = "重新查找";
                };
                return dialog.ShowDialog(owner.FindForm()) == DialogResult.OK;
            }
        }
    }
}
