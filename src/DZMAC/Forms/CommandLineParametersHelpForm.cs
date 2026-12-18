using System;
using System.IO;
using System.Text;
using System.Windows.Forms;
using Dzmac.Cli;
using Dzmac.Core;

namespace Dzmac.Forms
{
    /// <summary>The command line help window: the embedded CLIHelp.txt in Lucida Console, laid out like TMAC's frmCLIHelp.</summary>
    internal partial class CommandLineParametersHelpForm : Form
    {
        public static string Caption => "Command Line Parameters Help - " + AppIdentity.AppTitleVersion;

        public CommandLineParametersHelpForm()
        {
            InitializeComponent();
            Icon = AppIconProvider.GetIcon();
            Text = Caption;
            HelpTextBox!.Text = CommandLineHelpContent.Text;
        }

        internal static string ReadHelp(string path)
            => string.Join("\r\n", File.ReadAllLines(path, Encoding.Default));

        protected override CreateParams CreateParams => TmacDialog.OwnedByApplication(base.CreateParams);

        protected override void SetVisibleCore(bool value)
        {
            if (value)
            {
                TmacDialog.OwnByApplication(this);
            }

            base.SetVisibleCore(value);
        }

        protected override void OnLoad(System.EventArgs e)
        {
            TmacDialog.CenterOnScreen(this);
            DesktopTheme.Apply(this);
            base.OnLoad(e);
        }
    }
}
