using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using MotorHost.Usart;

namespace MotorHost
{
    internal sealed class JointCapture
    {
        readonly object gate = new object();
        readonly CsvRecorder[] files = new CsvRecorder[3];
        readonly uint[] counts = new uint[3];
        readonly int[] widths;
        readonly double start;
        bool ended;
        double serialOffset = double.NaN;
        public readonly string Folder;
        public JointCapture(bool[] selected, int meterWidth)
        {
            widths = new[] { WireProtocol.MaxChannels, 4, meterWidth };
            Folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "records", "joint",
                DateTime.Now.ToString("yyyyMMdd_HHmmss_fff"));
            Directory.CreateDirectory(Folder);
            string[] names = { "USART", "CAN", "Meter" };
            try {
                for (int i=0;i<3;i++) if (selected[i])
                    files[i] = new CsvRecorder(Path.Combine(Folder,names[i]+".csv"),
                        "source="+names[i]+"\r\nclock=joint_elapsed_s",true,widths[i],names[i]);
                File.WriteAllText(Path.Combine(Folder,"read_joint.m"),
                    "% elapsed_s is relative to the same start. No interpolation.\r\n"+
                    "% CAN: CH0 angle (deg), CH1 speed (rpm), CH2 Iq (A), CH3 mode\r\n"+
                    "% Meter: CH0 torque (Nm), CH1 speed (rpm), CH2 power (kW). Mode 2: CH0 only.\r\n"+
                    "folder = fileparts(mfilename('fullpath'));\r\nJ = struct();\r\n"+
                    "for name = {'USART','CAN','Meter'}\r\n    f = fullfile(folder,[name{1} '.csv']);\r\n"+
                    "    if isfile(f), J.(name{1}) = readtable(f); end\r\nend\r\n"+
                    "% Example: plot(J.USART.elapsed_s,J.USART.CH0)\r\n");
                start = HostTime.Now;
            } catch { Finish(); throw; }
        }
        public bool Has(int i) { return files[i]!=null; }
        public bool Failed { get { foreach(var file in files) if(file!=null && file.Error!=null) return true; return false; } }
        public void Serial(SignalSample[] samples, ScopeTimeAnchor anchor)
        {
            if (!Has(0) || anchor.Replay) return;
            lock(gate) {
                if(ended || samples.Length==0) return;
                // Anchor at the first recorded batch, not the (possibly hours-old) connection.
                if(double.IsNaN(serialOffset))
                    serialOffset=HostTime.Now-start-samples[samples.Length-1].Seconds;
                foreach(var sample in samples) {
                    var s=sample;
                    s.Seconds = serialOffset + sample.Seconds;
                    if(s.Seconds<0) continue;
                    files[0].Add(new[]{s}); counts[0]++;
                }
            }
        }
        public void Can(double t, Feedback f)
        {
            if(Has(1) && f.IsMotionSample) Write(1,t,new float[]{f.Position,f.Speed,f.Iq,f.Mode});
        }
        public void Meter(TorqueReading m)
        {
            if(Has(2)) Write(2,m.Seconds,widths[2]==1 ? new[]{(float)m.TorqueNm} :
                new[]{(float)m.TorqueNm,(float)m.SpeedRpm,(float)m.PowerKw});
        }
        void Write(int i,double t,float[] data)
        {
            lock(gate) {
                if(ended || t<start) return;
                files[i].Add(new[]{new SignalSample{Index=counts[i]++,Seconds=t-start,
                    SegmentSeconds=t-start,ChannelCount=data.Length,RawValues=data}});
            }
        }
        public string Finish()
        {
            lock(gate) { if(ended) return ""; ended=true; }
            string report="";
            for(int i=0;i<3;i++) {
                var f=files[i]; if(f==null) continue;
                try {
                    f.Finish("samples="+counts[i]);
                    report+=Path.GetFileName(f.PathName)+"　收到 "+counts[i]+" 条，丢弃 "+f.Dropped+" 条 "+f.Error+"\r\n";
                } catch(Exception ex) { report+=ex.Message+"\r\n"; }
            }
            return report+Folder;
        }
    }

    public sealed partial class MainForm
    {
        volatile JointCapture joint;
        readonly Button jointButton=new UiButton { Text="联合录波", Name="JointRecord" };
        Task<string> jointSaving;
        bool Available(int i)
        {
            if(i==0) return usart.Receiver.LiveCapture;
            if(i==1) return state!=SessionState.Disconnected;
            return meterTask!=null && !meterTask.IsCompleted;
        }
        void SetupJoint()
        {
            usart.Curves.AddJointButton(jointButton);
            worker.JointFeedback = delegate(double time,Feedback f) { var j=joint; if(j!=null) j.Can(time,f); };
            usart.Receiver.JointSamples = delegate(SignalSample[] samples,ScopeTimeAnchor anchor) {
                var j=joint; if(j!=null) j.Serial(samples,anchor);
            };
            help.SetToolTip(jointButton,"选择已连接的数据源，同步保存到 records\\joint。各 CSV 共用 elapsed_s。");
            jointButton.Click+=delegate {
                if(joint!=null) { EndJoint(); return; }
                var menu=new ContextMenuStrip();
                string[] names={"USART / DSLogic","CAN 运动反馈","扭矩仪"};
                var choices=new ToolStripMenuItem[3];
                for(int i=0;i<3;i++) {
                    bool ok=Available(i);
                    choices[i]=new ToolStripMenuItem(names[i]+(ok?"":"（未连接）")){Enabled=ok,Checked=ok,CheckOnClick=true};
                    menu.Items.Add(choices[i]);
                }
                bool choosing=false;
                menu.ItemClicked+=delegate(object sender,ToolStripItemClickedEventArgs e) {
                    choosing=Array.IndexOf(choices,e.ClickedItem as ToolStripMenuItem)>=0;
                };
                menu.Closing+=delegate(object sender,ToolStripDropDownClosingEventArgs e) {
                    if(e.CloseReason==ToolStripDropDownCloseReason.ItemClicked && choosing) e.Cancel=true;
                };
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("开始联合录波",null,delegate {
                    bool[] use=new bool[3];
                    for(int i=0;i<3;i++) use[i]=choices[i].Checked && Available(i);
                    if(closing || joint!=null) return;
                    if(!Array.Exists(use,x=>x)){ MessageBox.Show(this,"请先连接并勾选数据源。"); return; }
                    try {
                        joint=new JointCapture(use,meterMode.SelectedIndex==2?1:3);
                        jointButton.Text="结束联录";
                    } catch(Exception ex){ MessageBox.Show(this,ex.Message,"无法联合录波"); }
                });
                menu.Items.Add("打开联合录波目录",null,delegate{
                    try { var path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"records","joint");
                        Directory.CreateDirectory(path); System.Diagnostics.Process.Start("explorer.exe","\""+path+"\""); }
                    catch(Exception ex){MessageBox.Show(this,ex.Message);}
                });
                menu.Closed+=delegate { if(IsHandleCreated) BeginInvoke(new Action(menu.Dispose)); };
                menu.Show(jointButton,0,jointButton.Height);
            };
            timer.Tick+=delegate {
                var j=joint;
                if(j==null) return;
                if(j.Failed || (j.Has(0)&&!Available(0)) || (j.Has(1)&&!Available(1)) || (j.Has(2)&&!Available(2))) EndJoint();
            };
        }
        async void EndJoint()
        {
            var j=joint; if(j==null) return;
            joint=null; jointButton.Enabled=false; jointButton.Text="保存中";
            jointSaving=Task.Run(()=>j.Finish());
            string report=await jointSaving;
            if(closing || IsDisposed) return;
            jointButton.Text="联合录波"; jointButton.Enabled=true;
            MessageBox.Show(this,report,"联合录波已结束");
        }
    }
}

