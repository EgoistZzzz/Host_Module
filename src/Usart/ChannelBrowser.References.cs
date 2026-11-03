using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using MotorHost;

namespace PhaseCurrentHost
{
    internal sealed partial class ChannelBrowser
    {
        SignalTree references, feedback;
        CurrentSample? referenceValue, feedbackValue;
        internal int ReferenceCount { get { return references == null ? 0 : references.Nodes.Count; } }
        internal int FeedbackCount { get { return feedback == null ? 0 : feedback.Nodes.Count; } }
        internal void EnableReferences()
        {
            if (references == null) references = AddHostSignals("CAN 已发送参考", "CanReferenceSignals", ReferenceHistory.Names,
                ScopeChannel.Reference, delegate { return referenceValue; }, "CAN 实际发送值；未按 Enter/应用的编辑不计入。可拖入图窗。");
        }
        internal void EnableFeedback()
        {
            if (feedback == null) feedback = AddHostSignals("CAN 反馈", "CanFeedbackSignals", CanFeedbackHistory.Names,
                ScopeChannel.Feedback, delegate { return feedbackValue; }, "CAN 实际收到的运动反馈，可拖入图窗；使用电脑接收时刻近似对齐。");
        }
        SignalTree AddHostSignals(string caption, string name, string[] names, Func<int, ScopeChannel> channel,
            Func<CurrentSample?> value, string description)
        {
            var panel = new Panel { Dock = DockStyle.Bottom, Height = (names.Length + 1) * 26 + 6, Padding = new Padding(0, 4, 0, 0) };
            var title = new Label { Dock = DockStyle.Top, Height = 28, Text = caption, Font = groupFont,
                TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(6, 0, 0, 0),
                BackColor = Color.FromArgb(236, 242, 248), ForeColor = Color.FromArgb(44, 64, 84) };
            var signals = new SignalTree { Name = name, AccessibleName = caption, Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.None, ItemHeight = 26, FullRowSelect = true, HideSelection = false,
                ShowLines = false, ShowRootLines = false, ShowPlusMinus = false, Indent = 0,
                DrawMode = TreeViewDrawMode.OwnerDrawText, ShowNodeToolTips = true };
            for (int i = 0; i < names.Length; i++) signals.Nodes.Add(new TreeNode(names[i]) { Tag = channel(i), ToolTipText = description });
            signals.DrawNode += delegate(object sender, DrawTreeNodeEventArgs e) { DrawHostValue(signals, e, value()); };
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
            panel.Controls.Add(signals); panel.Controls.Add(title); Controls.Add(panel);
            return signals;
        }
        internal void UpdateReferences(CurrentSample? sample) { referenceValue = sample; if (references != null) references.Invalidate(); }
        internal void UpdateFeedback(CurrentSample? sample) { feedbackValue = sample; if (feedback != null) feedback.Invalidate(); }
        void DrawHostValue(SignalTree signals, DrawTreeNodeEventArgs e, CurrentSample? sample)
        {
            if (e.Node == null || e.Bounds.Height == 0) return;
            var row = new Rectangle(7, e.Bounds.Y, Math.Max(1, signals.ClientSize.Width - 7), e.Bounds.Height);
            using (var brush = new SolidBrush(signals.SelectedNode == e.Node ? Color.FromArgb(220, 235, 253) : Color.White)) e.Graphics.FillRectangle(brush, row);
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
            int width = TextRenderer.MeasureText(e.Node.Text, Font, Size.Empty, flags).Width;
            TextRenderer.DrawText(e.Graphics, e.Node.Text, Font, row, Color.FromArgb(52, 74, 102), flags);
            var key = (ScopeChannel)e.Node.Tag;
            float number = sample.HasValue ? sample.Value.Value(key.Index) : float.NaN;
            string text = WireProtocol.Finite(number) ? number.ToString("G5", CultureInfo.InvariantCulture) : "—";
            TextRenderer.DrawText(e.Graphics, text, valuesFont, new Rectangle(row.Left + width + 3, row.Y,
                Math.Max(0, row.Width - width - 8), row.Height), Color.FromArgb(115, 80, 158), flags | TextFormatFlags.Right | TextFormatFlags.EndEllipsis);
        }
    }
}
