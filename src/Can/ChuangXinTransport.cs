using System;
using System.IO;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Text;
using System.Runtime.InteropServices;

namespace MotorHost
{
    // ControlCANFD.h, Windows x64. Keep native handles on the CAN worker.
    public sealed class ChuangXinTransport : ICanTransport
    {
        const string Lib = "ControlCANFD.dll";
        const int Batch = 64;
        readonly CanConnectionSettings settings;
        readonly byte[] rx = new byte[Batch * 80];
        IntPtr device, channel;
        double checkAt;

        public ChuangXinTransport(CanConnectionSettings settings) { this.settings = settings; }

        static bool Valid(IntPtr h) { return h != IntPtr.Zero && h != new IntPtr(-1); }
        static void Check(uint result, string action)
        {
            if (result != 1) throw new IOException("CANFD分析仪 " + action + "失败，返回值 " + result);
        }
        static IntPtr OpenAdapter()
        {
            if (!File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, Lib)))
                throw new IOException("请把 x64 ControlCANFD.dll 放在 MotorHost.exe 同目录。");
            try { return ZCAN_OpenDevice(41, 0, 0); }
            catch (BadImageFormatException) { throw new IOException("请使用 64 位 ControlCANFD.dll。"); }
            catch (DllNotFoundException) { throw new IOException("无法加载 ControlCANFD.dll，请检查依赖和驱动。"); }
            catch (EntryPointNotFoundException) { throw new IOException("驱动库接口不匹配，请检查 ControlCANFD.dll 版本。"); }
        }

        // Probe device handles only. No channel initialization or bus traffic.
        public static string Detect()
        {
            IntPtr h = OpenAdapter();
            if (!Valid(h)) return "未找到CANFD分析仪。请检查 USB、驱动和设备占用。";
            try
            {
                byte[] info = new byte[96];
                string detail = ZCAN_GetDeviceInf(h, info) == 1 ?
                    info[10] + " 路 · SN " + Encoding.ASCII.GetString(info, 11, 20).TrimEnd('\0', ' ') : "已打开，未获取序列号";
                return "CANFD分析仪 · " + detail + "\r\n本次只检测 USB，未向总线发帧。";
            }
            finally { ZCAN_CloseDevice(h); }
        }

        // Probe only the selected adapter, never sweep speeds or send control frames.
        public static string FindChannel(CanConnectionSettings settings, out int selected, out int targetId)
        {
            if (!settings.IsChuangXin) throw new ArgumentException("请选择CANFD分析仪。");
            selected = -1;
            targetId = 0;
            var replies = new SortedSet<int>[2];
            var result = new StringBuilder();
            var hits = new List<int>();
            bool failed = false;
            for (int n = 0; n < 2; n++)
            {
                var config = new CanConnectionSettings(settings.NominalBitRate, settings.DataBitRate,
                    settings.SerialBaudRate, settings.Brs, settings.Profile, n);
                result.Append("CAN" + (n + 1) + "    ");
                var ids = replies[n] = new SortedSet<int>();
                try
                {
                    using (var link = new ChuangXinTransport(config))
                    {
                        link.Open();
                        link.Advance(0);
                        Check(ZCAN_ClearBuffer(link.channel), "清空接收队列");
                        QueryIds(link, config, ids);
                    }
                    if (ids.Count > 0) hits.Add(n);
                    result.AppendLine(ids.Count == 0 ? "未收到 ID 应答" : "收到 ID " + string.Join("、", ids));
                }
                catch (IOException ex) { failed = true; result.AppendLine(ex.Message); }
            }
            selected = UniqueChannel(hits, failed);
            result.AppendLine();
            if (selected >= 0)
            {
                targetId = UniqueId(replies[selected]);
                result.Append("已选中 CAN" + (selected + 1) + "。" + IdNotice(targetId));
            }
            else if (failed) result.Append("检测未完成，保留原选择。请检查设备、驱动和通道占用。");
            else if (hits.Count == 2) result.Append("两路都有应答。请按目标 ID 手动选择通道。");
            else result.Append("保留原选择。请检查接线、供电、协议和速率。");
            return result.ToString();
        }

        internal static int UniqueId(SortedSet<int> ids) { return ids.Count == 1 ? ids.Min : 0; }

        static string IdNotice(int id)
        {
            return id > 0 ? "已填入目标 ID " + id + "。" : "收到多个 ID，请手动填写目标 ID。";
        }

        internal static string FindSerialId(string port, CanConnectionSettings config, out int targetId)
        {
            var ids = new SortedSet<int>();
            using (var link = new SerialTransport(port, config.SerialBaudRate))
            {
                link.Open();
                try
                {
                    foreach (var command in config.ConfigurationCommands)
                    {
                        link.WriteLine(command);
                        Thread.Sleep(40);
                        if (link.ReadAvailable().Contains("\a")) throw new IOException("适配器拒绝配置，请检查速率和协议。");
                    }
                    QueryIds(link, config, ids);
                }
                finally { link.WriteLine("C"); }
            }
            targetId = UniqueId(ids);
            return ids.Count == 0 ? port + " 未收到 ID 应答，保留原 ID。" :
                port + " 收到 ID " + string.Join("、", ids) + "。\r\n" + IdNotice(targetId);
        }

        internal static void QueryIds(ICanTransport link, CanConnectionSettings config, SortedSet<int> ids)
        {
            var query = new SettingCommand(SettingKind.QueryId, 1, 1, config.Profile);
            link.WriteLine(config.FormatFrame(query.Frame()).ToSlcan());
            var timer = Stopwatch.StartNew();
            var framer = new SlcanFramer();
            do
            {
                foreach (string line in framer.Feed(link.ReadAvailable()))
                {
                    int id = QueryReplyId(query, line);
                    if (id > 0) ids.Add(id);
                }
                Thread.Sleep(5);
            } while (timer.ElapsedMilliseconds < 500);
            link.Advance(timer.Elapsed.TotalMilliseconds);
        }

        internal static int UniqueChannel(List<int> hits, bool failed)
        {
            return !failed && hits.Count == 1 ? hits[0] : -1;
        }

        internal static int QueryReplyId(SettingCommand query, string line)
        {
            CanFrame frame;
            if (query.Kind != SettingKind.QueryId || !Protocol.TryParse(line, out frame) || !query.Matches(frame)) return 0;
            return frame.Data[frame.Fd ? 1 : 4];
        }

        public void Open()
        {
            device = OpenAdapter();
            if (!Valid(device)) throw new IOException("无法打开CANFD分析仪，请检查驱动和设备占用。");
            try
            {
                uint n = (uint)settings.UsbChannel;
                Check(ZCAN_SetAbitBaud(device, n, (uint)settings.NominalBitRate), "设置仲裁速率");
                Check(ZCAN_SetDbitBaud(device, n, settings.Profile.Fd ? (uint)settings.DataBitRate : 5000000u), "设置数据速率");
                Check(ZCAN_SetCANFDStandard(device, n, 0), "设置 ISO CAN FD");
                // FD controller in normal mode accepts both classical and FD frames.
                byte[] config = new byte[32];
                config[0] = 1;
                channel = ZCAN_InitCAN(device, n, config);
                if (!Valid(channel)) throw new IOException("CANFD分析仪 CAN" + (n+1) + " 初始化失败，请检查通道和速率。");
                Check(ZCAN_StartCAN(channel), "启动通道");
            }
            catch { Dispose(); throw; }
        }
        public void Advance(double nowMs)
        {
            if (nowMs < checkAt) return;
            checkAt = nowMs + 500;
            if (ZCAN_IsDeviceOnLine(device) == 3) throw new IOException("CANFD分析仪已离线。");
        }

        // Native layout: 8-byte header, 8/64-byte payload, then TX type (4) or RX timestamp (8).
        public static byte[] Encode(CanFrame frame)
        {
            var data = new byte[frame.Fd ? 76 : 20];
            Buffer.BlockCopy(BitConverter.GetBytes(frame.Id), 0, data, 0, 4);
            data[4] = (byte)frame.Data.Length;
            data[5] = (byte)(frame.Fd && frame.Brs ? 1 : 0);
            Buffer.BlockCopy(frame.Data, 0, data, 8, frame.Data.Length);
            return data;
        }
        public static CanFrame Decode(byte[] bytes, int offset, bool fd)
        {
            uint id = BitConverter.ToUInt32(bytes, offset);
            int len = bytes[offset + 4];
            if (id > 0x7ff || len > 8 && (!fd || (len != 12 && len != 16 && len != 20 &&
                len != 24 && len != 32 && len != 48 && len != 64))) return null;
            var payload = new byte[len];
            Buffer.BlockCopy(bytes, offset+8, payload, 0, len);
            return new CanFrame((int)id, payload, fd, fd && (bytes[offset+5] & 1) != 0);
        }
        public void WriteLine(string line)
        {
            CanFrame frame;
            if (!Protocol.TryParse(line, out frame) || frame.Fd != settings.Profile.Fd)
                throw new IOException("CANFD分析仪发送帧格式不匹配。");
            var data = Encode(frame);
            Check(frame.Fd ? ZCAN_TransmitFD(channel, data, 1) : ZCAN_Transmit(channel, data, 1), "发送");
        }
        public string ReadAvailable()
        {
            var lines = new StringBuilder();
            for (byte type = 0; type <= 1; type++)
            {
                uint pending = ZCAN_GetReceiveNum(channel, type);
                if (pending == 0) continue;
                if (pending == uint.MaxValue) throw new IOException("CANFD分析仪读取接收队列失败。");
                bool fd = type == 1;
                uint n = Math.Min(pending, (uint)Batch);
                uint got = fd ? ZCAN_ReceiveFD(channel, rx, n, 0) : ZCAN_Receive(channel, rx, n, 0);
                if (got > n) throw new IOException("CANFD分析仪接收失败。");
                if (fd != settings.Profile.Fd) continue;
                for (int i = 0; i < got; i++)
                {
                    var frame = Decode(rx, i * (fd ? 80 : 24), fd);
                    if (frame != null) lines.Append(frame.ToSlcan()).Append('\r');
                }
            }
            return lines.ToString();
        }
        public void Dispose()
        {
            IntPtr c = channel, d = device;
            channel = device = IntPtr.Zero;
            try { if (Valid(c)) ZCAN_ResetCAN(c); }
            finally { if (Valid(d)) ZCAN_CloseDevice(d); }
        }

        [DllImport(Lib, ExactSpelling = true)] static extern IntPtr ZCAN_OpenDevice(uint type, uint index, uint reserved);
        [DllImport(Lib, ExactSpelling = true)] static extern uint ZCAN_CloseDevice(IntPtr device);
        [DllImport(Lib, ExactSpelling = true)] static extern uint ZCAN_GetDeviceInf(IntPtr device, [Out] byte[] info);
        [DllImport(Lib, ExactSpelling = true)] static extern uint ZCAN_IsDeviceOnLine(IntPtr device);
        [DllImport(Lib, ExactSpelling = true)] static extern uint ZCAN_SetAbitBaud(IntPtr device, uint index, uint rate);
        [DllImport(Lib, ExactSpelling = true)] static extern uint ZCAN_SetDbitBaud(IntPtr device, uint index, uint rate);
        [DllImport(Lib, ExactSpelling = true)] static extern uint ZCAN_SetCANFDStandard(IntPtr device, uint index, uint standard);
        [DllImport(Lib, ExactSpelling = true)] static extern IntPtr ZCAN_InitCAN(IntPtr device, uint index, [In] byte[] config);
        [DllImport(Lib, ExactSpelling = true)] static extern uint ZCAN_StartCAN(IntPtr channel);
        [DllImport(Lib, ExactSpelling = true)] static extern uint ZCAN_ClearBuffer(IntPtr channel);
        [DllImport(Lib, ExactSpelling = true)] static extern uint ZCAN_ResetCAN(IntPtr channel);
        [DllImport(Lib, ExactSpelling = true)] static extern uint ZCAN_Transmit(IntPtr channel, [In] byte[] data, uint count);
        [DllImport(Lib, ExactSpelling = true)] static extern uint ZCAN_TransmitFD(IntPtr channel, [In] byte[] data, uint count);
        [DllImport(Lib, ExactSpelling = true)] static extern uint ZCAN_GetReceiveNum(IntPtr channel, byte type);
        [DllImport(Lib, ExactSpelling = true)] static extern uint ZCAN_Receive(IntPtr channel, [Out] byte[] data, uint count, int wait);
        [DllImport(Lib, ExactSpelling = true)] static extern uint ZCAN_ReceiveFD(IntPtr channel, [Out] byte[] data, uint count, int wait);
    }
}
