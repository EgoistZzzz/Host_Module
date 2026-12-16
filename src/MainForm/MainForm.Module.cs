using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using MotorHost.Usart;

namespace MotorHost
{
    public sealed partial class MainForm
    {
        bool canCurvesExpanded, moduleCloseReady;

        async void CloseModule(object sender, FormClosingEventArgs e)
        {
            if (moduleCloseReady) return;
            e.Cancel = true;
            if (closing) return;
            closing = true; Enabled = false; timer.Stop();
            // Request CAN stop immediately; wait for USART capture and recording to finish too.
            EndJoint();
            Task receiveShutdown = usart.ShutdownAsync();
            Task canShutdown = Task.Run(delegate { worker.Dispose(); });
            SaveSessionSettings();
            try { await Task.WhenAll(jointSaving ?? Task.FromResult(""), receiveShutdown, canShutdown, StopMeterAsync(), canDetection ?? Task.FromResult("")); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "关闭接收与记录"); }
            finally { help.Dispose(); moduleCloseReady = true; Close(); }
        }

        public async Task ShowModuleDemo()
        {
            SelectMenuItem(connectionType, DemoAdapter); ConnectClick();
            await WaitFor(delegate { return state == SessionState.Idle; }, "CAN 模拟连接失败");
            duration.Text = "0"; target.Text = "1"; StartClick();
            await WaitFor(delegate { return state == SessionState.Running; }, "CAN 模拟运行失败");
            monitorTabs.SelectedIndex = 2; usart.StartDemo();
        }
    }
}
