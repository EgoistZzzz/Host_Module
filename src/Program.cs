using System;
using System.IO;
using System.Windows.Forms;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

namespace MotorHost
{
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            if (args.Length == 2 && args[0] == "--style-ui-smoke")
            {
                string output = Path.GetFullPath(args[1]); Directory.CreateDirectory(output); int code = 0;
                using (var form = new MainForm(true)) {
                    form.Shown += async delegate {
                        try { await form.RunStyleUiSmoke(output); }
                        catch (Exception ex) { code = 1; form.SaveScreenshot(Path.Combine(output, "failure.png")); File.WriteAllText(Path.Combine(output, "style-ui-smoke.txt"), "FAIL: " + ex); }
                        finally { form.Close(); }
                    };
                    Application.Run(form);
                }
                return code;
            }
            if (args.Length == 2 && args[0] == "--display-ui-smoke")
            {
                string output = Path.GetFullPath(args[1]); Directory.CreateDirectory(output); int code = 0;
                using (var form = new MainForm(true)) {
                    form.Shown += async delegate {
                        try { await form.RunDisplayUiSmoke(output); }
                        catch (Exception ex) { code = 1; File.WriteAllText(Path.Combine(output, "display-ui-smoke.txt"), "FAIL: " + ex); form.SaveScreenshot(Path.Combine(output, "display-failure.png")); }
                        finally { form.Close(); }
                    };
                    Application.Run(form);
                }
                return code;
            }
            if (args.Length == 2 && args[0] == "--ui-perf-smoke")
            {
                string output = Path.GetFullPath(args[1]); Directory.CreateDirectory(output); int result = 0;
                using (var form = new MainForm(true))
                {
                    form.Shown += async delegate {
                        try { await form.RunPerformanceSmoke(output); }
                        catch (Exception ex) { result = 1; File.WriteAllText(Path.Combine(output, "performance.txt"), "FAIL: " + ex); }
                        finally { form.Close(); }
                    };
                    Application.Run(form);
                }
                return result;
            }
            if (args.Length == 2 && args[0] == "--module-ui-smoke")
            {
                string output = Path.GetFullPath(args[1]); Directory.CreateDirectory(output); int code = 0;
                using (var form = new MainForm(true))
                {
                    form.Shown += async delegate {
                        try { await form.RunModuleUiSmoke(output); }
                        catch (Exception ex) { code = 1; form.SaveScreenshot(Path.Combine(output, "failure.png")); File.WriteAllText(Path.Combine(output, "module-ui-smoke.txt"), "FAIL: " + ex); }
                        finally { form.Close(); }
                    };
                    Application.Run(form);
                }
                return code;
            }
            if (args.Length == 2 && args[0] == "--ui-smoke")
            {
                string directory = Path.GetFullPath(args[1]); Directory.CreateDirectory(directory);
                int exitCode = 0;
                using (var form = new MainForm(true))
                {
                    form.Shown += async delegate
                    {
                        try { await form.RunUiSmoke(directory); await form.RunModuleUiSmoke(Path.Combine(directory, "module")); File.WriteAllText(Path.Combine(directory, "ui-smoke.txt"), "PASS: simulator connect; speed/position/current Enter-to-apply through textbox key preprocessing; immediate submission without debounce; editing alone does not apply; invalid and out-of-range Enter rejected; idle/disconnected/stopped Enter cannot start; manual apply button retained; complete target/limit snapshots and limit-field Enter; sent-reference confirmation; inline feedback / last-sent target or signed limits in all three modes; unsubmitted edits do not change displayed references; stop retains and mode/ID changes clear unrelated references; copy-angle without auto-send; MCUID/ID/zero; supported menus; single-row CAN log and compact layouts; 2/3/1 feedback plots by mode; pause display while acquisition continues; resume; stop retains history; clear; 10/60 s windows; CSV/PNG export; 200 Hz bounded synthetic history and rendering; axis hit-testing and WM_MOUSEWHEEL routing without stealing input focus; independent X/Y and proportional XY zoom; X alignment and synchronization; display-only zoom during control; pause and return to auto-follow; expanded layout and extreme zoom rendering; all plots fit without scrollbars at normal and small sizes; left-button X/Y/XY drag, preserved scale, synchronized X drag and capture release on return to auto; readable globally aligned axis ticks with matching dynamic grid; click actual samples to show time and channel units in automatic/manual modes and PNG export; click versus drag discrimination; sparse-line interpolation is not a sample; clear and retention expiry remove stale point labels; detail zoom reveals every separated sample marker and overview hides markers; direct wheel without mode switch; persistent independent X/Y auto restore on axis double-click; plot double-click restores all axes; multiple point cards retain an exact data corner and can be dragged to four quadrants; frozen snapshots, expiry and focus/capture behavior verified; ID input has no residual native spinner window; protocol Byte1-based annotated send preview and FD padding; independent CAN settings tab with original defaults and reset; custom bitrates/serial/BRS passed through worker, settings locked while connected, actual simulator TX frames confirm BRS; compact header removed; adaptive left panels and compact one-row byte fields with complete preview at normal/small sizes; full-width selected menu; disconnect. No physical port opened."); }
                        catch (Exception ex) { exitCode = 1; File.WriteAllText(Path.Combine(directory, "ui-smoke.txt"), "FAIL: " + ex); }
                        finally { form.Close(); }
                    };
                    Application.Run(form);
                }
                return exitCode;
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
