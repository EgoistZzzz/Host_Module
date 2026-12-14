using System;
using System.IO;
using System.Windows.Forms;

namespace MotorHost
{
    static class UiTests
    {
        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Length != 2 || !args[0].StartsWith("--", StringComparison.Ordinal)) return 2;
            string output = Path.GetFullPath(args[1]);
            Directory.CreateDirectory(output);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            int result = 0;
            using (var form = new MainForm(true)) {
                form.Shown += async delegate {
                    string report = args[0] == "--ui-perf-smoke" ? "performance.txt" : args[0].Substring(2) + ".txt";
                    try {
                        switch (args[0]) {
                            case "--style-ui-smoke": await form.RunStyleUiSmoke(output); break;
                            case "--display-ui-smoke": await form.RunDisplayUiSmoke(output); break;
                            case "--ui-perf-smoke": await form.RunPerformanceSmoke(output); break;
                            case "--module-ui-smoke": await form.RunModuleUiSmoke(output); break;
                            case "--meter-ui-smoke": await form.VerifyWaveAndMeterUi(output); break;
                            case "--ui-smoke":
                                await form.RunUiSmoke(output);
                                await form.RunModuleUiSmoke(Path.Combine(output, "module"));
                                File.WriteAllText(Path.Combine(output, report), "PASS: CAN and module UI simulation");
                                break;
                            default: result = 2; break;
                        }
                    }
                    catch (Exception ex) {
                        result = 1;
                        File.WriteAllText(Path.Combine(output, report), "FAIL: " + ex);
                        form.SaveScreenshot(Path.Combine(output, args[0] == "--display-ui-smoke" ? "display-failure.png" : "failure.png"));
                    }
                    finally { form.Close(); }
                };
                Application.Run(form);
            }
            return result;
        }
    }
}
