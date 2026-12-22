using System;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace Dzmac.Forms
{
    internal sealed class AppMessageBox : Form
    {
        private readonly Icon? _symbol;
        private readonly Rectangle _iconBounds;
        private readonly string _message;

        internal static DialogResult Show(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon,
            MessageBoxDefaultButton defaultButton = MessageBoxDefaultButton.Button1)
            => Show(null, text, caption, buttons, icon, defaultButton);

        internal static DialogResult Show(IWin32Window? owner, string text, string caption,
            MessageBoxButtons buttons = MessageBoxButtons.OK, MessageBoxIcon icon = MessageBoxIcon.None,
            MessageBoxDefaultButton defaultButton = MessageBoxDefaultButton.Button1)
        {
            if (!UseDialog(owner)) return MessageBox.Show(owner, text, caption, buttons, icon, defaultButton);

            var screen = owner == null ? Screen.FromPoint(Cursor.Position) : Screen.FromHandle(owner.Handle);
            using var font = SystemFonts.MessageBoxFont;
            using var box = new AppMessageBox(text, caption, buttons, icon, defaultButton, font, screen.WorkingArea.Size);
            box.StartPosition = owner == null || owner is Form { WindowState: FormWindowState.Minimized }
                ? FormStartPosition.CenterScreen : FormStartPosition.CenterParent;
            MessageBeep((uint)icon);
            return box.ShowDialog(owner);
        }

        // The console, early startup and worker threads have no WinForms message loop.
        internal static bool UseDialog(IWin32Window? owner) => Application.MessageLoop && DesktopTheme.IsStyled &&
            (owner is not Control control || (control.IsHandleCreated && !control.InvokeRequired));

        internal AppMessageBox(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon,
            MessageBoxDefaultButton defaultButton, Font font, Size workArea)
        {
            _message = text;
            Text = AccessibleName = caption;
            AccessibleDescription = text;
            AccessibleRole = AccessibleRole.Alert;
            AutoScaleMode = AutoScaleMode.None;
            Font = font;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = ShowInTaskbar = ShowIcon = false;
            _symbol = icon switch
            {
                MessageBoxIcon.Error => SystemIcons.Error,
                MessageBoxIcon.Warning => SystemIcons.Warning,
                MessageBoxIcon.Information => SystemIcons.Information,
                MessageBoxIcon.Question => SystemIcons.Question,
                _ => null
            };

            var results = buttons switch
            {
                MessageBoxButtons.OK => new[] { DialogResult.OK },
                MessageBoxButtons.OKCancel => new[] { DialogResult.OK, DialogResult.Cancel },
                MessageBoxButtons.YesNo => new[] { DialogResult.Yes, DialogResult.No },
                MessageBoxButtons.YesNoCancel => new[] { DialogResult.Yes, DialogResult.No, DialogResult.Cancel },
                _ => throw new ArgumentOutOfRangeException(nameof(buttons))
            };
            var choices = results.Select(result => new Button { Text = Caption(result), DialogResult = result }).ToArray();
            var gap = Math.Max(8, font.Height / 2);
            var pad = gap * 2;
            var buttonWidth = Math.Max(75, choices.Max(b => TextRenderer.MeasureText(b.Text, font).Width) + 2 * gap);
            var buttonHeight = font.Height + 12;
            var rowWidth = choices.Length * (buttonWidth + gap) - gap;
            var iconSize = _symbol == null ? 0 : Math.Max(32, 2 * font.Height);
            var inset = iconSize == 0 ? 0 : iconSize + gap;
            var maxWidth = Math.Max(rowWidth, Math.Min(font.Height * 36, workArea.Width - 4 * pad));
            using var titleFont = SystemFonts.CaptionFont;
            var minWidth = Math.Min(maxWidth, Math.Max(220, TextRenderer.MeasureText(caption, titleFont).Width + 36));
            var maxHeight = Math.Max(font.Height * 2, workArea.Height * 3 / 4 - 3 * pad - buttonHeight);
            var limit = new Size(maxWidth - inset, int.MaxValue);
            // GDI can report a single empty line for very long strings without word breaks.
            var scroll = text.Length > 8192;
            var size = scroll ? Size.Empty : TextRenderer.MeasureText(text, font, limit,
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl);
            scroll |= size.Height > maxHeight || size.Width > limit.Width;
            var width = scroll ? maxWidth : Math.Max(Math.Max(rowWidth, minWidth), size.Width + inset);
            var height = Math.Max(iconSize, scroll ? maxHeight : Math.Max(size.Height, font.Height));
            ClientSize = new Size(width + 2 * pad, height + 3 * pad + buttonHeight);
            _iconBounds = new Rectangle(pad, pad, iconSize, iconSize);

            // A native read-only edit also breaks uninterrupted paths and supports keyboard scrolling.
            Control body = scroll
                ? new TextBox { Multiline = true, ReadOnly = true, BorderStyle = BorderStyle.None, ScrollBars = ScrollBars.Vertical }
                : new Label { UseMnemonic = false, UseCompatibleTextRendering = false, TextAlign = ContentAlignment.MiddleLeft };
            body.Text = body.AccessibleName = text;
            body.Bounds = new Rectangle(pad + inset, pad, width - inset, height);
            Controls.Add(body);
            var x = ClientSize.Width - pad - rowWidth;
            foreach (var button in choices)
            {
                button.Bounds = new Rectangle(x, height + 2 * pad, buttonWidth, buttonHeight);
                Controls.Add(button);
                x += buttonWidth + gap;
            }

            var index = (int)defaultButton >> 8;
            var initial = choices[index < choices.Length ? index : 0];
            AcceptButton = initial;
            ActiveControl = initial;
            CancelButton = choices.Length == 1 ? initial : choices.FirstOrDefault(b => b.DialogResult == DialogResult.Cancel);
            DesktopTheme.Apply(this);
        }

        private static string Caption(DialogResult result)
        {
            // User32's message box strings start at IDOK (resource 800) and include the local mnemonics.
            var label = new StringBuilder(80);
            if (LoadStringW(GetModuleHandleW("user32.dll"), 799 + (int)result, label, label.Capacity) > 0)
                return label.ToString();
            return result switch
            {
                DialogResult.Yes => "&Yes",
                DialogResult.No => "&No",
                _ => result.ToString()
            };
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                if (CancelButton == null) cp.ClassStyle |= 0x200 /* CS_NOCLOSE */;
                return cp;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0010 /* WM_CLOSE */)
            {
                // Form normally returns Cancel even for a lone OK button.
                if (CancelButton != null) DialogResult = CancelButton.DialogResult;
                return;
            }
            base.WndProc(ref m);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (_symbol != null) e.Graphics.DrawIcon(_symbol, _iconBounds);
        }

        internal string CopyText()
        {
            const string line = "---------------------------\r\n";
            var buttons = string.Join("   ", Controls.OfType<Button>().Select(b => b.Text.Replace("&", "")));
            return line + Text + "\r\n" + line + _message + "\r\n" + line + buttons + "\r\n" + line;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData != (Keys.Control | Keys.C)) return base.ProcessCmdKey(ref msg, keyData);
            try { Clipboard.SetText(CopyText()); }
            catch (ExternalException) { /* Another application has the clipboard open. */ }
            return true;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern IntPtr GetModuleHandleW(string module);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int LoadStringW(IntPtr module, int id, StringBuilder text, int size);

        [DllImport("user32.dll")]
        private static extern bool MessageBeep(uint type);
    }
}
