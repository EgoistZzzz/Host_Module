using System;
using System.Drawing;
using System.Windows.Forms;

namespace MotorHost.Usart
{
    internal sealed partial class ChannelBrowser
    {
        readonly Panel hostGroups = new Panel { Dock = DockStyle.Bottom, AutoScroll = true, Height = 0 };
        SignalTree references, feedback, meter;
        readonly string[] referenceValues = new string[ReferenceHistory.Names.Length];
        readonly string[] feedbackValues = new string[CanFeedbackHistory.Names.Length];
        readonly string[] meterValues = new string[TorqueMeterHistory.Names.Length];
        const int HostLabelLeft = 7;
        internal int ReferenceCount { get { return references == null ? 0 : references.Nodes.Count; } }
        internal int FeedbackCount { get { return feedback == null ? 0 : feedback.Nodes.Count; } }
        internal void EnableReferences()
        {
            if (references == null) references = AddHostSignals("CAN 已发送参考", "CanReferenceSignals", ReferenceHistory.Names,
                ScopeChannel.Reference, referenceValues, "CAN 实际发送值；未按 Enter/应用的编辑不计入。可拖入图窗。");
        }
        internal void EnableFeedback()
        {
            if (feedback == null) feedback = AddHostSignals("CAN 反馈", "CanFeedbackSignals", CanFeedbackHistory.Names,
                ScopeChannel.Feedback, feedbackValues, "CAN 实际收到的运动反馈，可拖入图窗；使用电脑接收时刻近似对齐。");
        }
        internal void EnableMeter(bool torqueOnly = false)
        {
            if (meter == null) meter = AddHostSignals("扭矩功率仪", "TorqueMeterSignals", TorqueMeterHistory.Names,
                ScopeChannel.Meter, meterValues, "可拖入图窗；按电脑接收时刻近似对齐。");
            int count = torqueOnly ? 1 : TorqueMeterHistory.Names.Length;
            if (meter.Nodes.Count != count)
            {
                while (meter.Nodes.Count > count) meter.Nodes.RemoveAt(meter.Nodes.Count - 1);
                while (meter.Nodes.Count < count) {
                    int i = meter.Nodes.Count;
                    meter.Nodes.Add(new TreeNode(TorqueMeterHistory.Names[i]) {
                        Tag = ScopeChannel.Meter(i), ToolTipText = meter.Nodes[0].ToolTipText });
                }
                ApplyDisplayScale(DisplayLayout.DpiFor(this));
            }
            hostGroups.ScrollControlIntoView(meter.Parent);
        }

        void SizeHostGroups()
        {
            int height = 0;
            foreach (Control group in hostGroups.Controls) height += group.Height;
            hostGroups.Height = Math.Min(height, Math.Max(0, ClientSize.Height - countLabel.Parent.Height - tree.ItemHeight - Padding.Vertical));
            hostGroups.AutoScrollMinSize = new Size(0, height);
        }

        SignalTree AddHostSignals(string caption, string name, string[] names, Func<int, ScopeChannel> channel,
            string[] values, string description)
        {
            var panel = new Panel { Dock = DockStyle.Top, Height = (names.Length + 1) * 26 + 6, Padding = new Padding(0, 4, 0, 0) };
            panel.SizeChanged += delegate { SizeHostGroups(); };
            var title = new Label { Dock = DockStyle.Top, Height = 28, Text = caption, Font = groupFont,
                TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(6, 0, 0, 0),
                BackColor = Color.FromArgb(236, 242, 248), ForeColor = Color.FromArgb(44, 64, 84) };
            var signals = new SignalTree { Name = name, AccessibleName = caption, Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.None, ItemHeight = 26, FullRowSelect = true, HideSelection = false,
                ShowLines = false, ShowRootLines = false, ShowPlusMinus = false, Indent = 0,
                DrawMode = TreeViewDrawMode.OwnerDrawText, ShowNodeToolTips = true };
            for (int i = 0; i < names.Length; i++) signals.Nodes.Add(new TreeNode(names[i]) { Tag = channel(i), ToolTipText = description });
            signals.DrawNode += delegate(object sender, DrawTreeNodeEventArgs e) { DrawHostValue(signals, e, values); };
            signals.MouseDown += delegate(object sender, MouseEventArgs e) {
                pending = null; dragSent = false;
                if (e.Button != MouseButtons.Left) return;
                var node = signals.GetNodeAt(2, e.Y);
                if (node == null) return;
                signals.SelectedNode = node; pending = (ScopeChannel)node.Tag;
                var size = SystemInformation.DragSize;
                dragThreshold = new Rectangle(e.X - size.Width / 2, e.Y - size.Height / 2, size.Width, size.Height);
            };
            Action<ScopeChannel> send = delegate(ScopeChannel key) {
                if (dragSent) return;
                dragSent = true; pending = null;
                if (DragSignal != null) DragSignal(key, signals);
            };
            signals.ItemDrag += delegate(object sender, ItemDragEventArgs e) {
                var node = e.Item as TreeNode;
                if (e.Button == MouseButtons.Left && node != null) send((ScopeChannel)node.Tag);
            };
            signals.MouseMove += delegate(object sender, MouseEventArgs e) {
                if (e.Button != MouseButtons.Left) pending = null;
                else if (pending.HasValue && !dragThreshold.Contains(e.Location)) send(pending.Value);
            };
            signals.MouseUp += delegate { pending = null; };
            panel.Controls.Add(signals); panel.Controls.Add(title); hostGroups.Controls.Add(panel);
            hostGroups.Controls.SetChildIndex(panel, 0);
            ApplyDisplayScale(DisplayLayout.DpiFor(this));
            return signals;
        }
        internal void UpdateReferences(SignalSample? sample) { UpdateSignalValues(references, referenceValues, sample, HostLabelLeft); }
        internal void UpdateFeedback(SignalSample? sample) { UpdateSignalValues(feedback, feedbackValues, sample, HostLabelLeft); }
        internal void UpdateMeter(SignalSample? sample) { UpdateSignalValues(meter, meterValues, sample, HostLabelLeft); }

        void DrawHostValue(SignalTree signals, DrawTreeNodeEventArgs e, string[] values)
        {
            if (e.Node == null || e.Bounds.Height == 0) return;
            var row = new Rectangle(HostLabelLeft, e.Bounds.Y, Math.Max(1, signals.ClientSize.Width - HostLabelLeft), e.Bounds.Height);
            using (var brush = new SolidBrush(signals.SelectedNode == e.Node ? Color.FromArgb(220, 235, 253) : Color.White)) e.Graphics.FillRectangle(brush, row);
            TextRenderer.DrawText(e.Graphics, e.Node.Text, Font, row, Color.FromArgb(52, 74, 102), SignalTextFlags);
            var key = (ScopeChannel)e.Node.Tag;
            TextRenderer.DrawText(e.Graphics, values[key.Index] ?? "—", valuesFont, SignalValueBounds(signals, e.Node.Text, e.Bounds, HostLabelLeft),
                Color.FromArgb(115, 80, 158), SignalTextFlags | TextFormatFlags.Right | TextFormatFlags.EndEllipsis);
        }
    }
}
