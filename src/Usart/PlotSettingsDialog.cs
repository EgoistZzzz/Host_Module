using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace PhaseCurrentHost
{
    internal sealed class PlotSettingsDialog : Form
    {
        readonly PlotWindow target;
        readonly ComboBox layout = new ComboBox(), mode = new ComboBox();
        readonly NumericUpDown duration = new NumericUpDown { DecimalPlaces = 5, Minimum = .00005m, Maximum = CurrentHistory.MaximumRetentionSeconds, Increment = .01m };
        readonly TextBox xmin = new TextBox(), xmax = new TextBox();
        readonly DataGridView yRanges = new DataGridView();
        readonly Label error = new Label();

        internal PlotSettingsDialog(PlotWindow window)
        {
            target = window; Text = window.TitleBar.Text + " · 坐标与显示";
            layout.Name = "PlotLayout"; mode.Name = "AxisMode"; duration.Name = "DefaultSeconds";
            xmin.Name = "XMinimum"; xmax.Name = "XMaximum"; yRanges.Name = "YRanges"; error.Name = "ValidationMessage";
            Font = new Font("Microsoft YaHei UI", 9F);
            AutoScaleMode = AutoScaleMode.Dpi; AutoScaleDimensions = new SizeF(96, 96);
            ClientSize = new Size(520, 428); MinimumSize = new Size(500, 420);
            StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false; MinimizeBox = MaximizeBox = false;
            BackColor = Color.White;
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 7, Padding = new Padding(16) };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 115)); root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (int height in new[] { 36, 36, 36, 39 }) root.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); root.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 38)); Controls.Add(root);

            layout.DropDownStyle = mode.DropDownStyle = ComboBoxStyle.DropDownList;
            layout.Items.AddRange(new object[] { "叠加曲线 · 共用 XY", "上下分栏 · 共用 X" });
            layout.SelectedIndex = target.Chart.Stacked ? 1 : 0;
            mode.Items.AddRange(new object[] { "跟随最新数据", "手动坐标范围" });
            mode.SelectedIndex = target.Chart.FollowTime ? 0 : 1;
            duration.Value = (decimal)target.DefaultSeconds; duration.Width = 135;
            duration.TextAlign = HorizontalAlignment.Left;
            AddRow(root, 0, "显示方式", layout); AddRow(root, 1, "默认时长 (s)", duration); AddRow(root, 2, "时间轴模式", mode);
            var xfields = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
            xfields.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            xfields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); xfields.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 26));
            xfields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            xmin.Dock = xmax.Dock = DockStyle.Fill; xmin.TextAlign = xmax.TextAlign = HorizontalAlignment.Left;
            xmin.Text = Format(target.Chart.StartSeconds); xmax.Text = Format(target.Chart.EndSeconds);
            xfields.Controls.Add(MotorHost.MainForm.Edit(xmin, xmin.Text), 0, 0); xfields.Controls.Add(new Label { Text = "至", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter }, 1, 0);
            xfields.Controls.Add(MotorHost.MainForm.Edit(xmax, xmax.Text), 2, 0); AddRow(root, 3, "X 范围 (s)", xfields);

            yRanges.Dock = DockStyle.Fill; yRanges.AllowUserToAddRows = yRanges.AllowUserToDeleteRows = yRanges.AllowUserToResizeRows = false;
            yRanges.RowHeadersVisible = false; yRanges.BackgroundColor = Color.White; yRanges.BorderStyle = BorderStyle.FixedSingle;
            yRanges.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill; yRanges.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
            yRanges.Columns.Add(new DataGridViewTextBoxColumn { Name = "Signal", HeaderText = "Y 坐标", ReadOnly = true, FillWeight = 65 });
            yRanges.Columns.Add(new DataGridViewCheckBoxColumn { Name = "Auto", HeaderText = "自动", FillWeight = 45 });
            yRanges.Columns.Add("Minimum", "最小值"); yRanges.Columns.Add("Maximum", "最大值");
            yRanges.Columns[2].DefaultCellStyle.Alignment = yRanges.Columns[3].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleLeft;
            root.Controls.Add(yRanges, 0, 4); root.SetColumnSpan(yRanges, 2);
            yRanges.CurrentCellDirtyStateChanged += delegate { if (yRanges.IsCurrentCellDirty) yRanges.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            yRanges.CellValueChanged += delegate(object sender, DataGridViewCellEventArgs e) { if (e.RowIndex >= 0) UpdateYEditor(yRanges.Rows[e.RowIndex]); };
            layout.SelectedIndexChanged += delegate { FillYRanges(); };
            mode.SelectedIndexChanged += delegate { UpdateMode(); };
            error.Dock = DockStyle.Fill; error.ForeColor = Color.FromArgb(94, 111, 133);
            error.Text = "双击 X 轴追上最新数据并保留当前跨度。\n图窗上的“默认”恢复默认时长及自动 Y 轴。";
            root.Controls.Add(error, 0, 5); root.SetColumnSpan(error, 2);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
            var apply = new MotorHost.UiButton { Text = "应用", Name = "ApplySettings", Width = 85, Height = 29 };
            var cancel = new MotorHost.UiButton { Text = "取消", DialogResult = DialogResult.Cancel, Width = 85, Height = 29 };
            MotorHost.UiButton.ToolbarSize(apply); MotorHost.UiButton.ToolbarSize(cancel);
            apply.Click += Apply; actions.Controls.Add(apply); actions.Controls.Add(cancel);
            root.Controls.Add(actions, 0, 6); root.SetColumnSpan(actions, 2); AcceptButton = apply; CancelButton = cancel;
            FillYRanges(); UpdateMode();
        }
        static string Format(double value) { return value.ToString("G12", CultureInfo.InvariantCulture); }
        static void AddRow(TableLayoutPanel root, int row, string text, Control input)
        {
            root.Controls.Add(new Label { Text = text, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, row);
            var choice = input as ComboBox;
            if (choice != null) input = MotorHost.MainForm.Choice(choice);
            var number = input as NumericUpDown;
            if (number != null) input = MotorHost.MainForm.NumberField(number);
            input.Dock = DockStyle.Fill; input.Margin = new Padding(0, 3, 0, 4); root.Controls.Add(input, 1, row);
        }
        void UpdateMode() { xmin.ReadOnly = xmax.ReadOnly = mode.SelectedIndex == 0; }
        void FillYRanges()
        {
            yRanges.Rows.Clear();
            if (layout.SelectedIndex == 0) {
                yRanges.Rows.Add("共用 Y", target.Chart.FitValues, Format(target.Chart.View.Y.Minimum), Format(target.Chart.View.Y.Maximum));
            } else for (int lane = 0; lane < target.Chart.GroupCount; lane++) {
                var series = target.Chart.LaneSeries(lane);
                var range = target.Chart.Stacked ? series.Y : target.Chart.AutomaticYRange(series);
                yRanges.Rows.Add(target.Chart.LaneTitle(lane), series.AutoY, Format(range.Minimum), Format(range.Maximum));
            }
            foreach (DataGridViewRow row in yRanges.Rows) UpdateYEditor(row);
        }
        void UpdateYEditor(DataGridViewRow row)
        {
            bool auto = row.Cells[1].Value != null && (bool)row.Cells[1].Value;
            for (int i = 2; i < 4; i++) {
                row.Cells[i].ReadOnly = auto;
                row.Cells[i].Style.BackColor = auto ? Color.FromArgb(243, 246, 250) : Color.White;
            }
        }
        static double Number(string text)
        {
            double value;
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) || double.IsNaN(value) || double.IsInfinity(value))
                throw new ArgumentException("坐标请输入有限数值，小数点使用 .");
            return value;
        }
        void Apply(object sender, EventArgs args)
        {
            try {
                yRanges.EndEdit();
                var x = new PlotAxisRange(Number(xmin.Text), Number(xmax.Text));
                if (x.Minimum < 0) throw new ArgumentException("X 轴起点应大于或等于 0。");
                var ranges = new PlotAxisRange[yRanges.Rows.Count]; var automatic = new bool[ranges.Length];
                for (int i = 0; i < ranges.Length; i++) {
                    var row = yRanges.Rows[i]; automatic[i] = (bool)row.Cells[1].Value;
                    ranges[i] = new PlotAxisRange(Number(Convert.ToString(row.Cells[2].Value)), Number(Convert.ToString(row.Cells[3].Value)));
                }
                target.ApplySettings((double)duration.Value, layout.SelectedIndex == 1, mode.SelectedIndex == 0, x, ranges, automatic);
                DialogResult = DialogResult.OK; Close();
            } catch (ArgumentException ex) { error.ForeColor = Color.Firebrick; error.Text = ex.Message; }
        }
    }
}
