using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace MotorHost
{
    // Keep the ComboBox items as raw port names for persistence and port ownership checks.
    internal sealed class SerialPortChoice : ComboBox
    {
        internal static string Label(string port, string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return port;
            name = name.Trim();
            string suffix = "(" + port + ")";
            if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                name = name.Substring(0, name.Length - suffix.Length).TrimEnd();
            return name.Length == 0 || string.Equals(name, port, StringComparison.OrdinalIgnoreCase)
                ? port : port + "  —  " + name;
        }

        // Enumerate only present devices in the Windows Ports setup class.
        internal static Dictionary<string, string> DeviceNames()
        {
            var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Guid ports = new Guid("4D36E978-E325-11CE-BFC1-08002BE10318");
            const uint Present = 2, FriendlyName = 12, DeviceDescription = 0;
            IntPtr set = SetupDiGetClassDevs(ref ports, null, IntPtr.Zero, Present);
            if (set == new IntPtr(-1)) return names;
            try
            {
                var info = new DeviceInfo { Size = Marshal.SizeOf(typeof(DeviceInfo)) };
                for (uint i = 0; SetupDiEnumDeviceInfo(set, i, ref info); i++)
                {
                    try
                    {
                        const uint Global = 1, DeviceKey = 1, QueryValue = 1;
                        using (var handle = SetupDiOpenDevRegKey(set, ref info, Global, 0, DeviceKey, QueryValue))
                        {
                            if (handle.IsInvalid) continue;
                            using (var key = RegistryKey.FromHandle(handle))
                            {
                                string port = key.GetValue("PortName") as string;
                                if (string.IsNullOrEmpty(port)) continue;
                                string name = Property(set, ref info, FriendlyName) ?? Property(set, ref info, DeviceDescription);
                                if (name != null) names[port] = name;
                            }
                        }
                    }
                    catch (UnauthorizedAccessException) { }
                    catch (System.Security.SecurityException) { }
                    catch (System.IO.IOException) { } // Device removed during enumeration.
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
            return names;
        }

        static string Property(IntPtr set, ref DeviceInfo info, uint property)
        {
            var value = new StringBuilder(1024);
            uint type, required;
            return SetupDiGetDeviceRegistryProperty(set, ref info, property, out type, value,
                (uint)value.Capacity * 2, out required) ? value.ToString() : null;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct DeviceInfo { public int Size; public Guid ClassGuid; public uint DevInst; public IntPtr Reserved; }

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SetupDiGetClassDevs(ref Guid id, string enumerator, IntPtr parent, uint flags);
        [DllImport("setupapi.dll")]
        static extern bool SetupDiEnumDeviceInfo(IntPtr set, uint index, ref DeviceInfo info);
        [DllImport("setupapi.dll")]
        static extern SafeRegistryHandle SetupDiOpenDevRegKey(IntPtr set, ref DeviceInfo info,
            uint scope, uint profile, uint keyType, uint access);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)]
        static extern bool SetupDiGetDeviceRegistryProperty(IntPtr set, ref DeviceInfo info,
            uint property, out uint type, StringBuilder buffer, uint bytes, out uint required);
        [DllImport("setupapi.dll")]
        static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    }
}
