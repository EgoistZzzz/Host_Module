using System;
using System.Windows.Forms;

namespace MotorHost
{
    public sealed class ReferenceTextBox : TextBox
    {
        public event EventHandler ApplyRequested;
        protected override bool ProcessCmdKey(ref Message message, Keys keyData)
        {
            if (keyData == Keys.Enter)
            {
                if (ApplyRequested != null) ApplyRequested(this, EventArgs.Empty);
                return true;
            }
            return base.ProcessCmdKey(ref message, keyData);
        }
    }
}
