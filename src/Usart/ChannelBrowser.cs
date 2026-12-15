using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace MotorHost.Usart
{
    internal sealed partial class ChannelBrowser : UserControl
    {
        sealed class SignalTree : TreeView
        {
            public SignalTree() { DoubleBuffered = true; }
        }

        readonly SignalTree tree = new SignalTree();
        readonly Label countLabel = new Label();

        const int ChannelLabelLeft = 11;
        const TextFormatFlags SignalTextFlags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
            TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        string[] channelValues = new string[0];
        Font valuesFont = new Font("Consolas", 9f);
        Font groupFont = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
        ScopeChannel? pending;
        bool dragSent;
        Rectangle dragThreshold;
        internal event Action<ScopeChannel, Control> DragSignal;

        internal ChannelBrowser()
        {
            Dock = DockStyle.Fill;
            Margin = new Padding(0, 0, 6, 0);
            BackColor = Color.White;
            Padding = new Padding(1);
            var heading = new TableLayoutPanel { Dock = DockStyle.Top, Height = 40, ColumnCount = 2, RowCount = 1,
                BackColor = Color.FromArgb(236, 242, 248) };
            heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            heading.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 35));
            heading.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            heading.Controls.Add(new Label { Text = "已识别通道", Font = groupFont, TextAlign = ContentAlignment.MiddleLeft,
                Dock = DockStyle.Fill, Padding = new Padding(6, 0, 0, 0), ForeColor = Color.FromArgb(44, 64, 84) }, 0, 0);
            countLabel.Dock = DockStyle.Fill; countLabel.Font = groupFont; countLabel.Margin = Padding.Empty;
            countLabel.ForeColor = Color.FromArgb(27, 110, 108); countLabel.TextAlign = ContentAlignment.MiddleCenter;
            countLabel.Text = "0"; heading.Controls.Add(countLabel, 1, 0);
            tree.Name = "UsartSignals"; tree.AccessibleName = "已识别通道和最新值";
            tree.Dock = DockStyle.Fill; tree.BorderStyle = BorderStyle.None;
            tree.ItemHeight = 26; tree.Indent = 13; tree.FullRowSelect = true; tree.HideSelection = false;
            tree.ShowLines = false; tree.ShowRootLines = false; tree.ShowPlusMinus = false; tree.Indent = 0; tree.DrawMode = TreeViewDrawMode.OwnerDrawText;
            tree.DrawNode += DrawRow;
            tree.MouseDown += BeginPointer;
            tree.ItemDrag += delegate(object sender, ItemDragEventArgs e) {
                var node = e.Item as TreeNode;
                if (e.Button == MouseButtons.Left && node != null && node.Tag is ScopeChannel)
                    DispatchDrag((ScopeChannel)node.Tag);
            };
            tree.MouseMove += MovePointer;
            tree.MouseUp += delegate { pending = null; };
            Controls.Add(tree); Controls.Add(hostGroups); Controls.Add(heading);
            SizeChanged += delegate { SizeHostGroups(); };
            FontChanged += delegate {
                var oldValues = valuesFont;
                var oldGroup = groupFont;
                valuesFont = new Font("Consolas", Font.Size * 9 / 9.5f);
                groupFont = new Font(Font, FontStyle.Bold);
                heading.Controls[0].Font = countLabel.Font = groupFont;
                foreach (Control group in hostGroups.Controls) group.Controls[1].Font = groupFont;
                oldValues.Dispose();
                oldGroup.Dispose();
            };
        }

        internal void ApplyDisplayScale(int dpi)
        {
            int row = MotorHost.DisplayLayout.Pixels(26, dpi);
            tree.ItemHeight = row;
            countLabel.Parent.Height = MotorHost.DisplayLayout.Pixels(40, dpi);
            foreach (Control group in hostGroups.Controls)
            {
                var list = (SignalTree)group.Controls[0];
                list.ItemHeight = row;
                group.Controls[1].Height = MotorHost.DisplayLayout.Pixels(28, dpi);
                group.Height = list.Nodes.Count * row + group.Controls[1].Height + group.Padding.Vertical;
            }
            SizeHostGroups();
        }

        internal int Count { get { return tree.Nodes.Count; } }

        internal void UpdateGroup(int count, SignalSample? sample)
        {
            if (tree.Nodes.Count == count)
            {
                UpdateSignalValues(tree, channelValues, sample, ChannelLabelLeft, true);
                return;
            }

            tree.BeginUpdate();
            try
            {
                channelValues = new string[count];
                UpdateSignalValues(null, channelValues, sample, ChannelLabelLeft, true);
                while (tree.Nodes.Count > count) tree.Nodes.RemoveAt(tree.Nodes.Count - 1);
                while (tree.Nodes.Count < count)
                {
                    int index = tree.Nodes.Count;
                    tree.Nodes.Add(new TreeNode("CH" + index) { Tag = new ScopeChannel(index) });
                }
            }
            finally { tree.EndUpdate(); }
            countLabel.Text = count.ToString(CultureInfo.InvariantCulture);
        }

        internal int[] MeterDigits;
        void UpdateSignalValues(SignalTree signals, string[] values, SignalSample? sample, int labelLeft, bool showNonfinite = false)
        {
            int channels = sample.HasValue ? sample.Value.Channels : 0;
            for (int index = 0; index < values.Length; index++)
            {
                string text = null;
                if (index < channels)
                {
                    float number = sample.Value.Value(index);
                    if (showNonfinite || WireProtocol.Finite(number))
                        text = number.ToString(values == meterValues && MeterDigits != null ? "F" + MeterDigits[index] : "G5", CultureInfo.InvariantCulture);
                }
                if (values[index] == text) continue;
                values[index] = text;
                if (signals == null || !signals.IsHandleCreated || index >= signals.Nodes.Count) continue;
                TreeNode node = signals.Nodes[index];
                Rectangle bounds = SignalValueBounds(signals, node.Text, node.Bounds, labelLeft);
                bounds.Intersect(signals.ClientRectangle);
                if (bounds.Width > 0 && bounds.Height > 0) signals.Invalidate(bounds);
            }
        }

        Rectangle SignalValueBounds(SignalTree signals, string name, Rectangle itemBounds, int labelLeft)
        {
            int left = labelLeft + 3 + TextRenderer.MeasureText(name, Font, Size.Empty, SignalTextFlags).Width;
            return new Rectangle(left, itemBounds.Top, Math.Max(0, signals.ClientSize.Width - left - 5), itemBounds.Height);
        }

        TreeNode NodeAtRow(int y)
        {
            for (var node = tree.TopNode; node != null; node = node.NextVisibleNode) {
                Rectangle bounds = node.Bounds;
                if (bounds.Top > y) break;
                if (bounds.Height > 0 && y < bounds.Bottom) return node;
            }
            return null;
        }

        void BeginPointer(object sender, MouseEventArgs e)
        {
            pending = null; dragSent = false;
            if (e.Button != MouseButtons.Left) return;
            TreeNode node = NodeAtRow(e.Y);
            if (node == null || !(node.Tag is ScopeChannel)) return;
            tree.SelectedNode = node;
            pending = (ScopeChannel)node.Tag;
            Size size = SystemInformation.DragSize;
            dragThreshold = new Rectangle(e.X - size.Width / 2, e.Y - size.Height / 2, size.Width, size.Height);
        }

        void MovePointer(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) { pending = null; return; }
            if (!pending.HasValue || dragThreshold.Contains(e.Location)) return;
            DispatchDrag(pending.Value);
        }

        void DispatchDrag(ScopeChannel key)
        {
            if (dragSent) return;
            dragSent = true; pending = null;
            if (DragSignal != null) DragSignal(key, tree);
        }

        void DrawRow(object sender, DrawTreeNodeEventArgs e)
        {
            if (e.Node == null || e.Bounds.Height == 0) return;
            int left = 9;
            var row = new Rectangle(left, e.Bounds.Y, Math.Max(1, tree.ClientSize.Width - left), e.Bounds.Height);
            bool selected = tree.SelectedNode == e.Node;
            Color background = selected ? Color.FromArgb(220, 235, 253) : Color.White;
            using (var brush = new SolidBrush(background)) e.Graphics.FillRectangle(brush, row);
            TextRenderer.DrawText(e.Graphics, e.Node.Text, Font, new Rectangle(ChannelLabelLeft, row.Y, row.Width - 3, row.Height),
                Color.FromArgb(44, 69, 94), SignalTextFlags);
            var key = (ScopeChannel)e.Node.Tag;
            var valueArea = SignalValueBounds(tree, e.Node.Text, e.Bounds, ChannelLabelLeft);
            TextRenderer.DrawText(e.Graphics, channelValues[key.Index] ?? "—", valuesFont, valueArea, Color.FromArgb(75, 101, 126),
                SignalTextFlags | TextFormatFlags.Right | TextFormatFlags.EndEllipsis);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { valuesFont.Dispose(); groupFont.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
