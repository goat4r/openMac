using System;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Dzmac.Forms
{
    internal static class IpListViewLayout
    {
        public static void ApplyReferenceStyle(ListView list, Color headerColor)
        {
            list.BackColor = Color.White;
            list.ForeColor = Color.Black;
            list.HandleCreated += (_, _) => _ = SetWindowTheme(list.Handle, string.Empty, string.Empty);
            if (list.IsHandleCreated)
            {
                _ = SetWindowTheme(list.Handle, string.Empty, string.Empty);
            }
            list.OwnerDraw = true;
            list.DrawColumnHeader += (_, args) =>
            {
                using var fill = new SolidBrush(headerColor);
                args.Graphics.FillRectangle(fill, args.Bounds);
                ControlPaint.DrawBorder(args.Graphics, args.Bounds, Color.Gray, ButtonBorderStyle.Solid);
                DrawListText(args.Graphics, args.Header.Text, list.Font, args.Bounds, Color.Black);
            };
            list.DrawItem += (_, args) => args.DrawDefault = list.View != View.Details;
            list.DrawSubItem += (_, args) =>
            {
                var selected = args.Item.Selected;
                using var fill = new SolidBrush(selected ? Color.FromArgb(225, 235, 248) : Color.White);
                args.Graphics.FillRectangle(fill, args.Bounds);
                DrawListText(args.Graphics, args.SubItem.Text, list.Font, args.Bounds, list.Enabled ? Color.Black : SystemColors.GrayText);
            };
        }

        private static void DrawListText(Graphics graphics, string text, Font font, Rectangle bounds, Color color)
        {
            bounds.Inflate(-3, 0);
            TextRenderer.DrawText(graphics, text, font, bounds, color,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        }

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int SetWindowTheme(IntPtr window, string application, string classList);

        public static void CopySelection(ListView list)
        {
            if (list.SelectedItems.Count != 1)
            {
                return;
            }

            var cells = list.SelectedItems[0].SubItems.Cast<ListViewItem.ListViewSubItem>().Select(cell => cell.Text);
            try
            {
                Clipboard.SetText(string.Join("\t", cells));
            }
            catch (ExternalException)
            {
                // The clipboard can be temporarily owned by another application.
            }
        }

        public static void FitColumns(ListView list)
        {
            // TMAC's lists keep their designed column widths whatever they hold, and (like any MSCOMCTL list) select
            // their first row when filled: it shows in button-face grey while the list is not focused.
            if (Equals(list.Tag, MainForm.TmacFixedColumns))
            {
                if (list.Items.Count > 0 && list.SelectedIndices.Count == 0)
                {
                    list.Items[0].Selected = true;
                }

                return;
            }

            var widths = new int[list.Columns.Count];
            var occupied = 0;
            for (var index = 0; index < widths.Length; index++)
            {
                var width = TextRenderer.MeasureText(list.Columns[index].Text, list.Font).Width;
                foreach (ListViewItem row in list.Items)
                {
                    if (index < row.SubItems.Count)
                    {
                        width = Math.Max(width, TextRenderer.MeasureText(row.SubItems[index].Text, list.Font).Width);
                    }
                }

                widths[index] = width + 8;
                occupied += widths[index];
            }

            var extra = Math.Max(0, list.ClientSize.Width - occupied);
            for (var index = 0; index < widths.Length; index++)
            {
                var width = widths[index] + (index == 0 ? extra : 0);
                if (list.Columns[index].Width != width)
                {
                    list.Columns[index].Width = width;
                }
            }
        }
    }
}
