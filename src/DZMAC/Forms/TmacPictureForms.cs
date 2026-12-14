using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Windows.Forms;
using Dzmac.Core;

namespace Dzmac.Forms
{
    internal static class TmacPicture
    {
        private static readonly Color VersionColor = Color.FromArgb(190, 210, 225);

        /// <summary>Draws "Version x.y.z" under the subtitle of the splash and About picture.</summary>
        public static void DrawVersion(Graphics graphics, Font font)
            => TextRenderer.DrawText(graphics, "Version " + AppIdentity.VersionText, font, new Point(27, 158), VersionColor,
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);

        /// <summary>
        ///     OpenMAC's 500 x 250 splash and About picture (tools/Make-SplashArt.ps1), decoded with OleLoadPicture as VB6
        ///     decodes form pictures, so it renders like TMAC's picture forms.
        /// </summary>
        public static Image Load()
        {
            using var stream = typeof(TmacPicture).Assembly.GetManifestResourceStream("OpenMAC.Splash.jpg")
                ?? throw new InvalidOperationException("Missing splash picture.");
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            var bytes = memory.ToArray();
            try
            {
                return LoadOle(bytes);
            }
            catch (Exception ex) when (ex is COMException or ExternalException or EntryPointNotFoundException or DllNotFoundException)
            {
                using var image = Image.FromStream(new MemoryStream(bytes));
                return new Bitmap(image);
            }
        }

        private static Image LoadOle(byte[] bytes)
        {
            var stream = SHCreateMemStream(bytes, (uint)bytes.Length) ?? throw new ExternalException("SHCreateMemStream failed.");
            try
            {
                var iid = typeof(IOlePicture).GUID;
                OleLoadPicture(stream, bytes.Length, false, ref iid, out var picture);
                try
                {
                    return Image.FromHbitmap(new IntPtr(picture.Handle));
                }
                finally
                {
                    Marshal.ReleaseComObject(picture);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(stream);
            }
        }

        [ComImport, Guid("7BF80980-BF32-101A-8BBB-00AA00300CAB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IOlePicture
        {
            int Handle { get; }
        }

        [DllImport("shlwapi.dll", EntryPoint = "#12")]
        private static extern IStream? SHCreateMemStream(byte[] data, uint size);

        [DllImport("oleaut32.dll", PreserveSig = false)]
        private static extern void OleLoadPicture(IStream stream, int size, bool runMode, ref Guid iid, out IOlePicture picture);
    }

    /// <summary>
    ///     TMAC's frmSplash (form data at file offset 0x2E028): the borderless picture centred on the whole screen with its
    ///     TMACv6.ProgressBar control at (0,246), 500 x 3. The bar fills pure red from x = 1 in 5 px (1 %) steps about
    ///     every 0.63 s (VM, December 7: 5 px at 1.8 s, 50 px at 7.1 s, 305 px at 39.7 s).
    /// </summary>
    internal sealed class SplashForm : Form
    {
        private static readonly Brush AccentBrush = new SolidBrush(Color.FromArgb(120, 220, 230));
        private readonly Image _picture = TmacPicture.Load();
        private readonly Timer _progressTimer = new Timer { Interval = 50 };
        private readonly Font _versionFont = new Font("Segoe UI", 9f, FontStyle.Regular);
        private int _progress;

        public SplashForm()
        {
            Text = AppIdentity.AppTitle;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            ClientSize = new Size(500, 250);
            DoubleBuffered = true;
            Icon = AppIconProvider.GetIcon();
            _progressTimer.Tick += (_, _) =>
            {
                // TMAC's bar against time since process start (VM, December 7): 5 px at 1.8 s, 20 at 3.5 s, 50 at 7.1 s,
                // 110 at 14.2 s, i.e. one 5 px step every 0.575 s from 1.2 s.
                var elapsed = (DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalSeconds;
                var progress = elapsed < 1.2 ? 0 : Math.Min(100, (int)((elapsed - 1.2) / 0.575));
                if (progress != _progress)
                {
                    _progress = progress;
                    Invalidate(new Rectangle(0, 246, ClientSize.Width, 3));
                }
            };
        }

        protected override void OnLoad(EventArgs e)
        {
            // frmSplash is centred exactly, (1280 - 500) / 2 = 390, where VB6's CenterScreen forms land 1 px further left.
            var screen = Screen.PrimaryScreen.Bounds;
            Location = new Point(screen.Left + (screen.Width - Width) / 2, screen.Top + (screen.Height - Height) / 2);
            base.OnLoad(e);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            _progressTimer.Start();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.DrawImageUnscaled(_picture, Point.Empty);
            TmacPicture.DrawVersion(e.Graphics, _versionFont);
            if (_progress > 0)
            {
                e.Graphics.FillRectangle(AccentBrush, 1, 246, Math.Min(5 * _progress, ClientSize.Width - 1), 3);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _progressTimer.Dispose();
                _versionFont.Dispose();
                _picture.Dispose();
            }

            base.Dispose(disposing);
        }
    }

    /// <summary>TMAC's frmAbout: a fixed picture with the caption "About Technitium MAC Address Changer".</summary>
    internal sealed class AboutBox : Form
    {
        private readonly Image _picture = TmacPicture.Load();
        private readonly Font _contactFont = new Font("Segoe UI", 9f, FontStyle.Regular);

        public AboutBox()
        {
            Text = AppIdentity.AboutCaption;
            FormBorderStyle = FormBorderStyle.None;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            ClientSize = new Size(500, 250);
            DoubleBuffered = true;
            KeyPreview = true;
            Click += (_, _) => Close();
            KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.Escape)
                {
                    Close();
                }
            };
        }

        protected override CreateParams CreateParams => TmacDialog.OwnedByApplication(base.CreateParams);

        protected override void SetVisibleCore(bool value)
        {
            if (value)
            {
                TmacDialog.OwnByApplication(this);
            }

            base.SetVisibleCore(value);
        }

        protected override void OnLoad(EventArgs e)
        {
            TmacDialog.CenterOnScreen(this);
            base.OnLoad(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.DrawImageUnscaled(_picture, Point.Empty);
            TmacPicture.DrawVersion(e.Graphics, _contactFont);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _contactFont.Dispose();
                _picture.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
