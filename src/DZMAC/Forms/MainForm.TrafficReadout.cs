using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Dzmac.Forms
{
    internal partial class MainForm
    {
        // GDI's integer polyline omits its final endpoint. The original chart uses
        // this convention for both series, then paints the axis over zero rates.
        private static void DrawTrafficPolyline(Graphics graphics, Point[] points, Color color)
        {
            var pen = CreatePen(0, 1, ColorTranslator.ToWin32(color));
            if (pen == IntPtr.Zero)
                return;
            var dc = graphics.GetHdc();
            var previous = SelectObject(dc, pen);
            try
            {
                Polyline(dc, points, points.Length);
            }
            finally
            {
                SelectObject(dc, previous);
                graphics.ReleaseHdc(dc);
                DeleteObject(pen);
            }
        }

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreatePen(int style, int width, int color);
        [DllImport("gdi32.dll")]
        private static extern bool Polyline(IntPtr dc, [In] Point[] points, int count);
        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr dc, IntPtr value);
        // Retain the complete label text for accessibility while aligning each value
        // independently of its caption, as the original two-column readout does.
        private sealed class TrafficReadoutLabel : Label
        {
            protected override void OnPaint(PaintEventArgs e)
            {
                var text = Text.TrimStart();
                var split = text.IndexOf("   ", StringComparison.Ordinal);
                if (SystemInformation.HighContrast || split < 0)
                {
                    base.OnPaint(e);
                    return;
                }

                int Px(int value) => (int)Math.Round(value * DeviceDpi / 96d);
                using var rule = new Pen(ReferencePanelColor);
                e.Graphics.DrawLine(rule, Px(53), 0, Px(53), Height);

                var font = CreateFontW(-(int)Math.Round(8.25 * DeviceDpi / 72d), 0, 0, 0, 400,
                    0, 0, 0, 1, 0, 0, 0, 0, "MS Sans Serif");
                if (font == IntPtr.Zero)
                {
                    base.OnPaint(e);
                    return;
                }
                var brush = CreateSolidBrush(ColorTranslator.ToWin32(ForeColor));
                if (brush == IntPtr.Zero)
                {
                    DeleteObject(font);
                    base.OnPaint(e);
                    return;
                }

                var dc = e.Graphics.GetHdc();
                try
                {
                    var caption = text.Substring(0, split);
                    var value = text.Substring(split).TrimStart();
                    PaintColumn(dc, font, brush, caption, caption == "--Speed" ? Px(13) : Px(4), Px(53));
                    PaintColumn(dc, font, brush, value, Px(59), Width);
                }
                finally
                {
                    e.Graphics.ReleaseHdc(dc);
                    DeleteObject(brush);
                    DeleteObject(font);
                }
            }

            private void PaintColumn(IntPtr dc, IntPtr font, IntPtr brush, string text, int left, int right)
            {
                if (right <= left || text.Length == 0)
                    return;

                // Render the raster glyphs as a monochrome mask. The solid brush writes the
                // original RGB value when drawing directly or into a bitmap.
                bool DrawGlyphs(IntPtr mask, IntPtr data, UIntPtr word, int width, int height)
                {
                    var previous = SelectObject(mask, font);
                    var bounds = new TextBounds { Right = width, Bottom = height };
                    const uint flags = 0x20 | 0x800 | 0x8000; // SINGLELINE | NOPREFIX | END_ELLIPSIS
                    DrawTextW(mask, text, text.Length, ref bounds, flags);
                    SelectObject(mask, previous);
                    return true;
                }

                const uint monochrome = 0x80; // DSS_MONO with DST_COMPLEX
                DrawStateW(dc, brush, DrawGlyphs, IntPtr.Zero, UIntPtr.Zero,
                    left, 0, right - left, Height, monochrome);
            }

            [StructLayout(LayoutKind.Sequential)]
            private struct TextBounds
            {
                public int Left, Top, Right, Bottom;
            }

            private delegate bool DrawStateProc(IntPtr dc, IntPtr data, UIntPtr word, int width, int height);
            [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
            private static extern int DrawTextW(IntPtr hdc, string text, int count, ref TextBounds bounds, uint flags);
            [DllImport("gdi32.dll", ExactSpelling = true)]
            private static extern IntPtr CreateSolidBrush(int color);
            [DllImport("user32.dll", ExactSpelling = true)]
            private static extern bool DrawStateW(IntPtr dc, IntPtr brush, DrawStateProc draw, IntPtr data,
                UIntPtr word, int x, int y, int width, int height, uint flags);
        }
    }
}
