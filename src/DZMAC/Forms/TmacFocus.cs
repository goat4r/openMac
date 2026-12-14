using System;
using System.Runtime.InteropServices;

namespace Dzmac.Forms
{
    /// <summary>
    ///     The dotted focus rectangle of TMAC's MSCOMCTL lists (VM pixels, December 7): every pixel on the rectangle's
    ///     edge whose x + y is odd is XORed with (240,240,240), so blue (0,120,215) becomes (240,136,39) and button face becomes black.
    /// </summary>
    internal static class TmacFocus
    {
        /// <summary>Inverts the odd-parity pixels on the edges of the rectangle with inclusive corners.</summary>
        public static void Draw(IntPtr hdc, int left, int top, int right, int bottom)
        {
            void Invert(int x, int y)
            {
                if (((x + y) & 1) == 1)
                {
                    var color = GetPixel(hdc, x, y);
                    if (color != 0xFFFFFFFF)
                    {
                        SetPixel(hdc, x, y, color ^ 0x00F0F0F0);
                    }
                }
            }

            for (var x = left; x <= right; x++)
            {
                Invert(x, top);
                if (bottom != top)
                {
                    Invert(x, bottom);
                }
            }

            for (var y = top + 1; y < bottom; y++)
            {
                Invert(left, y);
                if (right != left)
                {
                    Invert(right, y);
                }
            }
        }

        [DllImport("gdi32.dll")]
        private static extern uint GetPixel(IntPtr hdc, int x, int y);

        [DllImport("gdi32.dll")]
        private static extern uint SetPixel(IntPtr hdc, int x, int y, uint color);
    }
}
