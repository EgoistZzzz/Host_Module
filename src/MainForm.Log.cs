using System;
using System.Drawing;
using System.Windows.Forms;

namespace MotorHost
{
    public sealed partial class MainForm
    {
        sealed class LogEntry
        {
            internal string[] Cells;
            internal string Tooltip;
            internal Color Color;
        }
        readonly LogEntry[] logEntries = new LogEntry[2000];
        int logHead, logCount, measuredPayloadBytes = 16;
        bool logDirty;

        LogEntry LogAt(int row) { return row >= 0 && row < logCount ? logEntries[(logHead + row) % logEntries.Length] : null; }
        void ConfigureVirtualLog()
        {
            logGrid.VirtualMode = true;
            logGrid.CellValueNeeded += delegate(object sender, DataGridViewCellValueEventArgs e) {
                var entry = LogAt(e.RowIndex);
                if (entry != null) e.Value = entry.Cells[e.ColumnIndex];
            };
            logGrid.CellFormatting += delegate(object sender, DataGridViewCellFormattingEventArgs e) {
                var entry = LogAt(e.RowIndex);
                if (entry != null && e.ColumnIndex == 1) e.CellStyle.ForeColor = entry.Color;
            };
            logGrid.CellToolTipTextNeeded += delegate(object sender, DataGridViewCellToolTipTextNeededEventArgs e) {
                var entry = LogAt(e.RowIndex);
                if (entry != null && e.ColumnIndex == 4) e.ToolTipText = entry.Tooltip;
            };
        }
        void ClearLog()
        {
            Array.Clear(logEntries, 0, logEntries.Length); logHead = logCount = 0;
            logGrid.RowCount = 0; logDirty = true;
        }
    }
}
