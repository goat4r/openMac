using System;
using System.Drawing;
using System.Windows.Forms;

namespace Dzmac.Core
{
    internal static class AppIconProvider
    {
        private static readonly Icon? CachedIcon = TryExtractIcon();

        public static Icon? GetIcon() => CachedIcon;

        private static readonly Icon? CachedLargeIcon = TryLoadLargeIcon();

        /// <summary>
        ///     The 32 x 32 high-colour image: TMAC's big (taskbar, Alt+Tab) icon is the pale 8-bit one, while its title bar
        ///     shows the 16-colour 16 x 16 image (VM, December 7).
        /// </summary>
        public static Icon? GetLargeIcon() => CachedLargeIcon;

        /// <summary>Sends TMAC's big icon to a window after Windows Forms has set its own.</summary>
        public static void ApplyLargeIcon(Form form)
        {
            if (CachedLargeIcon is not null && form.IsHandleCreated)
            {
                SendMessageW(form.Handle, 0x0080 /* WM_SETICON */, new IntPtr(1) /* ICON_BIG */, CachedLargeIcon.Handle);
            }
        }

        private static Icon? TryLoadLargeIcon()
        {
            try
            {
                using var stream = typeof(AppIconProvider).Assembly.GetManifestResourceStream("OpenMAC.app.ico");
                return stream is null ? null : new Icon(stream, 32, 32);
            }
            catch
            {
                return null;
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", ExactSpelling = true)]
        private static extern IntPtr SendMessageW(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

        public static Bitmap? GetBitmap(Size size)
        {
            if (CachedIcon is null)
            {
                return null;
            }

            using var source = CachedIcon.ToBitmap();
            return new Bitmap(source, size);
        }

        /// <summary>
        ///     Keeps only the 16-colour images of an .ico: TMAC's title bar shows the 4-bit 16 x 16 image (pure blue, VM
        ///     December 7) where Windows Forms would pick the 8-bit one. Returns the file unchanged if it has none.
        /// </summary>
        internal static byte[] SixteenColourImages(byte[] ico)
        {
            var count = BitConverter.ToUInt16(ico, 4);
            var kept = new System.Collections.Generic.List<int>();
            for (var i = 0; i < count; i++)
            {
                var entry = 6 + 16 * i;
                if (ico[entry + 2] == 16 || BitConverter.ToUInt16(ico, entry + 6) == 4)
                {
                    kept.Add(entry);
                }
            }

            if (kept.Count == 0)
            {
                return ico;
            }

            using var result = new System.IO.MemoryStream();
            using var writer = new System.IO.BinaryWriter(result);
            writer.Write((ushort)0);
            writer.Write((ushort)1);
            writer.Write((ushort)kept.Count);
            var offset = 6 + 16 * kept.Count;
            foreach (var entry in kept)
            {
                writer.Write(ico, entry, 8);
                var size = BitConverter.ToInt32(ico, entry + 8);
                writer.Write(size);
                writer.Write(offset);
                offset += size;
            }

            foreach (var entry in kept)
            {
                writer.Write(ico, BitConverter.ToInt32(ico, entry + 12), BitConverter.ToInt32(ico, entry + 8));
            }

            writer.Flush();
            return result.ToArray();
        }

        private static Icon? TryExtractIcon()
        {
            try
            {
                // The full app.ico, so title bars use its own 16 x 16 image as TMAC's does; ExtractAssociatedIcon only
                // returns the 32 x 32 image, which Windows scales down into a paler icon.
                using var stream = typeof(AppIconProvider).Assembly.GetManifestResourceStream("OpenMAC.app.ico");
                if (stream is null)
                {
                    return Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                }

                using var buffer = new System.IO.MemoryStream();
                stream.CopyTo(buffer);
                return new Icon(new System.IO.MemoryStream(SixteenColourImages(buffer.ToArray())));
            }
            catch
            {
                return null;
            }
        }
    }
}
