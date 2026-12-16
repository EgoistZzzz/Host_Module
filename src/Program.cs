using System;
using System.IO;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("扭矩酱")]
[assembly: System.Reflection.AssemblyProduct("扭矩酱")]
[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

namespace MotorHost
{
    public static class Program
    {
        internal const string LastUpdated = "2026-12-16";

        [STAThread]
        public static int Main(string[] args)
        {
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            if (args.Length == 2 && (args[0] == "--ui-smoke" || args[0] == "--display-ui-smoke" ||
                args[0] == "--style-ui-smoke" || args[0] == "--module-ui-smoke" || args[0] == "--ui-perf-smoke"))
            {
                string runner = Path.Combine(Application.StartupPath, "HostUiTests.exe");
                if (!File.Exists(runner)) {
                    Console.Error.WriteLine("请先在源码目录执行 tools/Build.ps1 -Test 生成 UI 测试程序。");
                    return 2;
                }
                string output = Path.Combine(Path.GetFullPath(args[1]), ".");
                using (var tests = System.Diagnostics.Process.Start(runner, args[0] + " \"" + output + "\"")) {
                    tests.WaitForExit();
                    return tests.ExitCode;
                }
            }
            using (var form = new MainForm())
            {
                if (args.Length == 1 && args[0] == "--demo")
                    form.Shown += async delegate { await form.ShowModuleDemo(); };
                Application.Run(form);
            }
            return 0;
        }
    }
}
