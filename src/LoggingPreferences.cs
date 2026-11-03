using System;
using System.IO;
using System.Text;

namespace MotorHost
{
    internal sealed class LoggingPreferences
    {
        readonly string path;
        internal bool Can = true, Usart = true;
        internal string Error;
        internal LoggingPreferences(string file)
        {
            path = file;
            if (file == null || !File.Exists(file)) return;
            try {
                foreach (string line in File.ReadAllLines(file)) {
                    if (line.StartsWith("can_auto_log=", StringComparison.Ordinal)) Can = bool.Parse(line.Substring(13));
                    if (line.StartsWith("usart_auto_log=", StringComparison.Ordinal)) Usart = bool.Parse(line.Substring(15));
                }
            } catch (Exception ex) { Can = Usart = true; Error = "日志设置读取失败，使用默认开启：" + ex.Message; }
        }
        internal void Save(bool can, bool usart)
        {
            if (path != null) {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try {
                    File.WriteAllText(temporary, "can_auto_log=" + can.ToString().ToLowerInvariant() + "\r\nusart_auto_log=" + usart.ToString().ToLowerInvariant() + "\r\n", new UTF8Encoding(true));
                    if (File.Exists(path)) File.Replace(temporary, path, null); else File.Move(temporary, path);
                } finally { if (File.Exists(temporary)) File.Delete(temporary); }
            }
            Can = can; Usart = usart;
        }
    }
}
