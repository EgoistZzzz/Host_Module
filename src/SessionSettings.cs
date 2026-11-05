using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace MotorHost
{
    // Small versioned configuration; values are encoded so text cannot create new keys.
    internal sealed class SessionSettings
    {
        readonly Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.Ordinal);
        internal bool Has(string key) { return values.ContainsKey(key); }
        internal void Set(string key, object value) { values[key] = value is double ? ((double)value).ToString("R", CultureInfo.InvariantCulture) : Convert.ToString(value, CultureInfo.InvariantCulture); }
        internal string Text(string key, string fallback) { string value; return values.TryGetValue(key, out value) ? value : fallback; }
        internal int Int(string key, int fallback, int min, int max) { int n; return int.TryParse(Text(key, ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out n) && n >= min && n <= max ? n : fallback; }
        internal double Number(string key, double fallback, double min, double max) { double n; return double.TryParse(Text(key, ""), NumberStyles.Float, CultureInfo.InvariantCulture, out n) && !double.IsNaN(n) && !double.IsInfinity(n) && n >= min && n <= max ? n : fallback; }
        internal bool Bool(string key, bool fallback) { bool b; return bool.TryParse(Text(key, ""), out b) ? b : fallback; }
        internal void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                var lines = new List<string>(); lines.Add("MotorHostSettings=1");
                foreach (var entry in values) lines.Add(entry.Key + "=" + Convert.ToBase64String(Encoding.UTF8.GetBytes(entry.Value ?? "")));
                File.WriteAllLines(temp, lines.ToArray(), new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(temp, path, null); else File.Move(temp, path);
            } finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        internal static SessionSettings Load(string path)
        {
            var result = new SessionSettings(); if (!File.Exists(path)) return result;
            if (new FileInfo(path).Length > 4 * 1024 * 1024) throw new InvalidDataException("设置文件过大。");
            string[] lines = File.ReadAllLines(path, Encoding.UTF8);
            if (lines.Length == 0 || lines[0] != "MotorHostSettings=1") throw new InvalidDataException("设置文件版本不受支持。");
            for (int i = 1; i < lines.Length; i++) {
                int at = lines[i].IndexOf('=');
                if (at < 1) throw new InvalidDataException("设置文件格式不正确。");
                result.values[lines[i].Substring(0, at)] = Encoding.UTF8.GetString(Convert.FromBase64String(lines[i].Substring(at + 1)));
            }
            return result;
        }
    }
}
