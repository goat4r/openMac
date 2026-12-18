using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Dzmac.Forms
{
    /// <summary>
    ///     A secondary TMAC window as VB6 shows it (VM pixels, December 7):
    ///     <list type="bullet">
    ///         <item>a fixed dialog frame without an icon (WS_EX_DLGMODALFRAME);</item>
    ///         <item>centred on the whole primary screen, rounded left (x = (W - w - 1) / 2, y = (H - h) / 2);</item>
    ///         <item>native controls in the raster MS Sans Serif;</item>
    ///         <item>focus rectangles and mnemonic underlines always shown.</item>
    ///     </list>
    ///     Coordinates in subclasses are TMAC's form-data twips divided by 15.
    /// </summary>
    internal class TmacDialogForm : Form
    {
        protected TmacDialogForm(string caption, int clientWidth, int clientHeight)
        {
            Text = caption;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            ShowIcon = false;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            ClientSize = new Size(clientWidth, clientHeight);
        }

        protected override void OnLoad(EventArgs e)
        {
            TmacDialog.Style(this);
            DesktopTheme.Apply(this);
            TmacDialog.CenterOnScreen(this);
            base.OnLoad(e);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            TmacDialog.ShowCues(this);
        }

        /// <summary>
        ///     VB6 forms shown without an owner form belong to the hidden application window, so the main window's taskbar
        ///     button turns inactive; the IP dialogs are shown with the main form as owner and keep it active (VM, December 7).
        /// </summary>
        protected virtual bool OwnedByApplicationWindow => true;

        protected override CreateParams CreateParams => OwnedByApplicationWindow ? TmacDialog.OwnedByApplication(base.CreateParams) : base.CreateParams;

        protected override void SetVisibleCore(bool value)
        {
            if (value && OwnedByApplicationWindow)
            {
                // Before the window is shown and activated: Explorer picks the taskbar button from the owner at activation.
                TmacDialog.OwnByApplication(this);
            }

            base.SetVisibleCore(value);
        }
    }

    internal static class TmacDialog
    {
        /// <summary>A label as VB6 draws it: a native static control, right-aligned when asked, no mnemonics.</summary>
        public static Label Label(string text, int x, int y, int width, int height, bool right = false, Color? back = null)
            => new()
            {
                Text = text,
                Bounds = new Rectangle(x, y, width, height),
                TextAlign = right ? ContentAlignment.TopRight : ContentAlignment.TopLeft,
                BackColor = back ?? SystemColors.Control,
            };

        /// <summary>A white VB6 PictureBox used as the top band of TMAC's small dialogs.</summary>
        public static Panel WhiteBand(int width, int height) => new()
        {
            Bounds = new Rectangle(0, 0, width, height),
            BackColor = SystemInformation.HighContrast ? SystemColors.Window : Color.White,
            ForeColor = SystemColors.WindowText,
        };

        public static Button Button(string text, int x, int y, int width = 81, int height = 25)
            => new() { Text = text, Bounds = new Rectangle(x, y, width, height), UseVisualStyleBackColor = false };

        public static void CenterOnScreen(Form form)
        {
            var screen = Screen.PrimaryScreen.Bounds;
            form.Location = new Point(screen.Left + (screen.Width - form.Width - 1) / 2, screen.Top + (screen.Height - form.Height) / 2);
        }

        /// <summary>
        ///     VB6 CenterOwner on a user control: the IP dialogs open centred on the IP frame's user control, halves rounded
        ///     up (IPv4: 241 x 292 at main client (12,128); IPv6: 349 x 292 at (244,128); VM, December 7).
        /// </summary>
        public static Point CenterOn(Rectangle owner, Size size)
            => new(owner.Left + (int)Math.Ceiling((owner.Width - size.Width) / 2.0),
                owner.Top + (int)Math.Ceiling((owner.Height - size.Height) / 2.0));

        private static NativeWindow? _applicationWindow;

        /// <summary>
        ///     VB6 owns its forms by a hidden application window (ThunderRT6Main), not by the main form, so while one of its
        ///     dialogs is open the main window's taskbar button is drawn inactive (VM, December 7). Modal dialogs still
        ///     disable the main form: Windows Forms disables the thread's windows for ShowDialog.
        /// </summary>
        public static CreateParams OwnedByApplication(CreateParams cp)
        {
            if (_applicationWindow is null)
            {
                _applicationWindow = new NativeWindow();
                _applicationWindow.CreateHandle(new CreateParams { Caption = Dzmac.Core.AppIdentity.AppTitle });
            }

            cp.Parent = _applicationWindow.Handle;
            return cp;
        }

        /// <summary>
        ///     Windows Forms sets the dialog's owner to the main form when it shows it; re-own it by the application window
        ///     afterwards, as VB6 does.
        /// </summary>
        public static void OwnByApplication(Form form)
        {
            if (form.IsHandleCreated && _applicationWindow is not null)
            {
                SetWindowLongPtrW(form.Handle, -8 /* GWL_HWNDPARENT */, _applicationWindow.Handle);
            }
        }

        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern IntPtr SetWindowLongPtrW(IntPtr window, int index, IntPtr value);

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, Control> CenterOwners = new();

        /// <summary>Records the control that dialogs opened from <paramref name="source" /> are centred on.</summary>
        public static void SetCenterOwner(Control source, Control owner)
        {
            CenterOwners.Remove(source);
            CenterOwners.Add(source, owner);
        }

        /// <summary>The screen rectangle of the registered centre owner, if any.</summary>
        public static Rectangle? CenterOwnerOf(Control source)
            => CenterOwners.TryGetValue(source, out var owner) && owner.IsHandleCreated && owner.Parent is { } parent
                ? parent.RectangleToScreen(owner.Bounds)
                : null;

        /// <summary>VB6 windows always show mnemonic underlines and focus rectangles (no keyboard-cue hiding).</summary>
        public static void ShowCues(Control control)
        {
            const int WM_CHANGEUISTATE = 0x0127, UIS_CLEAR = 2, UISF_HIDEFOCUS = 1, UISF_HIDEACCEL = 2;
            if (control.IsHandleCreated)
            {
                SendMessageW(control.Handle, WM_CHANGEUISTATE, new IntPtr(UIS_CLEAR | ((UISF_HIDEFOCUS | UISF_HIDEACCEL) << 16)), IntPtr.Zero);
            }
        }

        /// <summary>Native (FlatStyle.System) labels, buttons, check boxes and frames, all in the raster MS Sans Serif.</summary>
        public static void Style(Control control)
        {
            switch (control)
            {
                case System.Windows.Forms.Label label when label is not LinkLabel:
                    label.FlatStyle = FlatStyle.System;
                    label.UseMnemonic = false;
                    label.AutoSize = false;
                    label.AutoEllipsis = false;
                    break;
                case ButtonBase button:
                    button.FlatStyle = FlatStyle.System;
                    break;
                case GroupBox group:
                    group.FlatStyle = FlatStyle.System;
                    break;
            }

            if (control is not Form && !KeepsFont(control))
            {
                MainForm.ApplyReferenceFont(control);
            }

            foreach (Control child in control.Controls)
            {
                Style(child);
            }
        }

        private static IntPtr _rasterFont;

        /// <summary>A process-wide MS Sans Serif -11 HFONT for painters (list rows, SSTab captions).</summary>
        public static IntPtr RasterFont
            => _rasterFont != IntPtr.Zero ? _rasterFont : _rasterFont = CreateFontW(-11, 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 0, 0, "MS Sans Serif");

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern IntPtr CreateFontW(int height, int width, int escapement, int orientation, int weight,
            uint italic, uint underline, uint strikeOut, uint charSet, uint precision, uint clip, uint quality, uint family, string name);

        /// <summary>Controls tagged with this keep their own font (e.g. Lucida Console, Verdana).</summary>
        public const string OwnFont = "tmac-own-font";

        private static bool KeepsFont(Control control) => Equals(control.Tag, OwnFont);

        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern IntPtr SendMessageW(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    }
}
