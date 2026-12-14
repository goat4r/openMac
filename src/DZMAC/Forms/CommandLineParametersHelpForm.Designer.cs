#nullable enable

namespace Dzmac.Forms
{
    internal partial class CommandLineParametersHelpForm
    {
        private System.ComponentModel.IContainer? components = null;

        protected override void Dispose(bool disposing)
        {
            if (disposing && (components is not null))
            {
                components.Dispose();
            }

            base.Dispose(disposing);
        }

        private void InitializeComponent()
        {
            this.HelpTextBox = new System.Windows.Forms.TextBox();
            this.SuspendLayout();
            //
            // HelpTextBox
            //
            this.HelpTextBox.Anchor = System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom
                | System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right;
            this.HelpTextBox.BackColor = System.Drawing.SystemColors.Window;
            this.HelpTextBox.Font = new System.Drawing.Font("Lucida Console", 9.75F);
            this.HelpTextBox.Location = new System.Drawing.Point(5, 5);
            this.HelpTextBox.Multiline = true;
            this.HelpTextBox.Name = "HelpTextBox";
            this.HelpTextBox.ReadOnly = true;
            this.HelpTextBox.ScrollBars = System.Windows.Forms.ScrollBars.Vertical;
            this.HelpTextBox.Size = new System.Drawing.Size(728, 342);
            this.HelpTextBox.TabIndex = 0;
            //
            // CommandLineParametersHelpForm
            //
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.None;
            this.ClientSize = new System.Drawing.Size(737, 350);
            this.Controls.Add(this.HelpTextBox);
            this.Name = "CommandLineParametersHelpForm";
            this.ShowInTaskbar = false;
            this.StartPosition = System.Windows.Forms.FormStartPosition.Manual;
            this.Text = "Command Line Parameters Help - OpenMAC";
            this.ResumeLayout(false);
            this.PerformLayout();
        }

        private System.Windows.Forms.TextBox HelpTextBox;
    }
}
