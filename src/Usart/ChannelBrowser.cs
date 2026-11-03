using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace PhaseCurrentHost
{
    internal sealed partial class ChannelBrowser : UserControl
    {
        sealed class SignalTree : TreeView
        {
            public SignalTree() { DoubleBuffered = true; }
        }

        readonly SignalTree tree = new SignalTree();
        readonly Label countLabel = new Label();

        CurrentSample? latest;
        readonly Font valuesFont = new Font("Consolas", 9f);
        readonly Font groupFont = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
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
            Controls.Add(tree); Controls.Add(heading);
        }

        internal int Count(FrameKind kind) { return kind == FrameKind.Fast ? tree.Nodes.Count : 0; }

        internal void UpdateGroup(FrameKind kind, int count, CurrentSample? sample)
        {
            if (kind != FrameKind.Fast) return;
            latest = sample;
            if (tree.Nodes.Count != count) {
                tree.BeginUpdate();
                try {
                    while (tree.Nodes.Count > count) tree.Nodes.RemoveAt(tree.Nodes.Count - 1);
                    while (tree.Nodes.Count < count) {
                        int index = tree.Nodes.Count;
                        tree.Nodes.Add(new TreeNode("CH" + index) { Tag = new ScopeChannel(FrameKind.Fast, index) });
                    }
                } finally { tree.EndUpdate(); }
                countLabel.Text = count.ToString(CultureInfo.InvariantCulture);
            }
            tree.Invalidate();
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
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
            TextRenderer.DrawText(e.Graphics, e.Node.Text, Font, new Rectangle(left + 2, row.Y, row.Width - 3, row.Height),
                Color.FromArgb(44, 69, 94), flags);
            var key = (ScopeChannel)e.Node.Tag;
            var sample = latest;
            string value = sample.HasValue && key.Index < sample.Value.Channels
                ? sample.Value.Value(key.Index).ToString("G5", CultureInfo.InvariantCulture) : "—";
            int nameWidth = TextRenderer.MeasureText(e.Node.Text, Font).Width + 4;
            var valueArea = new Rectangle(left + nameWidth, row.Y, Math.Max(0, row.Width - nameWidth - 5), row.Height);
            TextRenderer.DrawText(e.Graphics, value, valuesFont, valueArea, Color.FromArgb(75, 101, 126),
                flags | TextFormatFlags.Right | TextFormatFlags.EndEllipsis);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { valuesFont.Dispose(); groupFont.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
