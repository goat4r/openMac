using System;
using System.Runtime.InteropServices;
using System.Drawing;
using System.Windows.Forms;
using BrightIdeasSoftware;
using BrightIdeasSoftware.Rendering;

namespace Dzmac.Forms
{
    internal partial class MainForm
    {
        private static readonly Color ReferencePanelColor = Color.FromArgb(240, 240, 240);
        private static readonly Color TrafficReadoutBackground = Color.FromArgb(248, 248, 248);
        private static readonly Color TrafficReceiveTextColor = Color.FromArgb(192, 0, 0);
        private static Color TrafficSendPlotColor => DesktopTheme.IsDark ? Color.FromArgb(112, 214, 158) : Color.FromArgb(10, 128, 10);
        private static readonly Color TrafficBaselineColor = Color.FromArgb(100, 100, 100);

        // The exact copy draws TMAC's classic controls natively (MainForm.TmacLayout.cs) instead of imitating them.
        private void ConfigureReferencePalette() => ConfigureTmacAppearance();

        private void ConfigureImitatedPalette()
        {
            if (SystemInformation.HighContrast)
            {
                return;
            }

            ApplyReferenceColors(this);
            ApplyReferenceFont(OriginalMacLabel!, bold: true);
            ApplyReferenceFont(ActiveMacLabel!, bold: true);
            ApplyReferenceFont(OriginalMacValueTextbox!, bold: false);
            ApplyReferenceFont(OriginalMacVendorTextbox!, bold: false);
            ApplyReferenceFont(ActiveMacValueTextbox!, bold: false);
            ApplyReferenceFont(ActiveMacVendorTextbox!, bold: false);
            Toolbar!.BackColor = Color.FromArgb(242, 245, 250);
            foreach (ToolStripItem entry in Toolbar.Items)
            {
                entry.ForeColor = Color.Black;
            }

            _presetPropertyListView!.SizeChanged += (_, _) => SizePresetPropertyColumns();
            SizePresetPropertyColumns();
        }

        private void ApplyReferenceColors(Control control)
        {
            if (control is ReferenceAdapterList adapterList)
            {
                adapterList.UseClassicAppearance(ReferencePanelColor);
                return;
            }

            if (control == _performanceGraphPanel)
            {
                control.BackColor = Color.White;
            }
            else if (control is TextBox { ReadOnly: true } && control.Parent == ConnectionDetailsGroup)
            {
                control.BackColor = ReferencePanelColor;
                control.ForeColor = Color.Black;
            }
            else if (control.Parent == PerformancePanel)
            {
                control.BackColor = TrafficReadoutBackground;
                control.ForeColor = control == _performanceReceivedLabel || control == _performanceReceivedSpeedLabel
                    ? TrafficReceiveTextColor : Color.Green;
            }
            else
            {
                control.BackColor = control is ListView || control is TextBoxBase || control is ComboBox || control == macTextBox
                    ? Color.White
                    : ReferencePanelColor;
                control.ForeColor = Color.Black;
            }

            if (control is TabControl || control is ComboBox)
            {
                UseClassicWindowTheme(control);
            }
            if (control is ListView list)
            {
                IpListViewLayout.ApplyReferenceStyle(list, ReferencePanelColor);
            }
            if (control is ComboBox combo)
            {
                combo.FlatStyle = FlatStyle.Flat;
            }
            if (control is ButtonBase button)
            {
                button.UseVisualStyleBackColor = false;
            }
            if (control is TabControl tabs)
            {
                tabs.DrawMode = TabDrawMode.OwnerDrawFixed;
                tabs.DrawItem += (_, args) =>
                {
                    var selected = args.Index == tabs.SelectedIndex;
                    using var background = new SolidBrush(selected ? ReferencePanelColor : Color.FromArgb(232, 232, 232));
                    args.Graphics.FillRectangle(background, args.Bounds);
                    ControlPaint.DrawBorder(args.Graphics, args.Bounds, Color.Gray, ButtonBorderStyle.Solid);
                    TextRenderer.DrawText(args.Graphics, tabs.TabPages[args.Index].Text, tabs.Font, args.Bounds, Color.Black,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
                };
            }
            if (control is TabPage page)
            {
                page.UseVisualStyleBackColor = false;
            }
            foreach (Control child in control.Controls)
            {
                ApplyReferenceColors(child);
            }
        }

        private void SizePresetPropertyColumns()
        {
            var width = Math.Max(0, _presetPropertyListView!.ClientSize.Width - SystemInformation.VerticalScrollBarWidth);
            var propertyWidth = Math.Min(180, width * 2 / 5);
            PresetPropertyColumnHeader!.Width = propertyWidth;
            PresetValueColumnHeader!.Width = width - propertyWidth;
        }

        internal static void UseClassicWindowTheme(Control control)
        {
            control.HandleCreated += (_, _) => _ = SetWindowTheme(control.Handle, string.Empty, string.Empty);
            if (control.IsHandleCreated)
                _ = SetWindowTheme(control.Handle, string.Empty, string.Empty);
        }

        // GDI+ substitutes Microsoft Sans Serif for the raster face stored in the VB6 form.
        internal static void ApplyReferenceFont(Control control, bool bold = false, bool underline = false)
        {
            var font = IntPtr.Zero;
            void SetFont()
            {
                if (!control.IsHandleCreated)
                    return;
                var height = -(int)Math.Round(8.25 * control.DeviceDpi / 72.0);
                var replacement = CreateFontW(height, 0, 0, 0, bold ? 700 : 400, 0, underline ? 1u : 0u, 0, 1, 0, 0, 0, 0, "MS Sans Serif");
                if (replacement == IntPtr.Zero)
                    return;
                SendMessageW(control.Handle, 0x0030 /* WM_SETFONT */, replacement, new IntPtr(1));
                if (font != IntPtr.Zero)
                    DeleteObject(font);
                font = replacement;
            }
            control.HandleCreated += (_, _) => SetFont();
            control.DpiChangedAfterParent += (_, _) => SetFont();
            control.HandleDestroyed += (_, _) =>
            {
                if (font != IntPtr.Zero)
                {
                    DeleteObject(font);
                    font = IntPtr.Zero;
                }
            };
            SetFont();
        }

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern IntPtr CreateFontW(int height, int width, int escapement, int orientation, int weight,
            uint italic, uint underline, uint strikeOut, uint charSet, uint precision, uint clip, uint quality, uint family, string name);

        [DllImport("gdi32.dll", ExactSpelling = true)]
        private static extern bool DeleteObject(IntPtr handle);

        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern IntPtr SendMessageW(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int SetWindowTheme(IntPtr window, string application, string classList);
    }

    internal sealed class ReferenceAdapterList : DataListView
    {
        private static readonly Color AlternateColor = Color.FromArgb(248, 248, 248);
        private static readonly Color GridLineColor = Color.FromArgb(232, 232, 232);
        private bool _classicAppearance;

        public void UseClassicAppearance(Color headerColor)
        {
            _classicAppearance = true;
            OwnerDraw = true;
            BackColor = Color.White;
            ForeColor = Color.Black;
            GridLines = false;
            RowHeight = Math.Max(17, Font.Height + 3);
            HeaderUsesThemes = false;
            HeaderMaximumHeight = Math.Max(17, Font.Height + 2);
            var headers = new HeaderFormatStyle();
            headers.SetForeColor(Color.Black);
            headers.SetBackColor(headerColor);
            HeaderFormatStyle = headers;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _classicAppearance)
            {
                HeaderFormatStyle?.Dispose();
            }
            base.Dispose(disposing);
        }

        private IntPtr _tmacFont;

        /// <summary>
        ///     TMAC's MSCOMCTL list (VM, December 7): a 1 px border inside the sunken edge, rows drawn in MS Sans Serif with
        ///     a 13 x 13 check box (2 px grey frame, white, the classic tick) at (4,2), text 6 px inside each column
        ///     (20 px in the first), and a button-face highlight when the list is not focused.
        /// </summary>
        public void UseTmacAppearance(IntPtr nativeFont)
        {
            _tmacFont = nativeFont;
            OwnerDraw = true;
            // TMAC's grid lines run along the top of each 17 px row slot (y = 17, 34, ... below the header), one pixel
            // below where the native list puts them, so they are drawn after each paint instead.
            GridLines = false;
            if (IsHandleCreated)
            {
                RecreateHandle();
            }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                if (_tmacFont != IntPtr.Zero)
                {
                    cp.Style |= 0x00800000; // WS_BORDER
                }
                return cp;
            }
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg == 0x000F /* WM_PAINT */ && _tmacFont != IntPtr.Zero && IsHandleCreated)
            {
                DrawTmacGrid();
            }
        }

        private void DrawTmacGrid()
        {
            const int rowHeight = 17;
            var top = Items.Count > 0 ? GetItemRect(0).Top : rowHeight;
            using var g = CreateGraphics();
            using var pen = new Pen(DesktopTheme.Grid);
            var width = ClientSize.Width;
            var height = ClientSize.Height;
            var columnsRight = 0;
            foreach (ColumnHeader column in Columns)
            {
                columnsRight += column.Width;
            }

            // TMAC's focus rectangle: XOR dots on odd x + y, from x = 18 to the last column, over the 17 px row slot;
            // its top edge lies under the grid line drawn next.
            if (Focused && FocusedItem is { } focusedItem)
            {
                var rowTop = GetItemRect(focusedItem.Index).Top;
                var hdc = g.GetHdc();
                try
                {
                    TmacFocus.Draw(hdc, 18, rowTop, columnsRight - 1, rowTop + rowHeight - 1);
                }
                finally
                {
                    g.ReleaseHdc(hdc);
                }
            }

            for (var y = top; y < height; y += rowHeight)
            {
                g.DrawLine(pen, 0, y, width - 1, y);
            }

            var x = 0;
            foreach (ColumnHeader column in Columns)
            {
                x += column.Width;
                g.DrawLine(pen, x, top, x, height - 1);
            }
        }

        private static readonly string[] TickRows = { "      #", "     ##", "#   ###", "## ###", "#####", " ###", "  #" };

        private void DrawTmacSubItem(DrawListViewSubItemEventArgs args)
        {
            var area = args.Bounds;
            area.Width = Math.Min(area.Width, args.Header.Width);
            if (area.Width <= 0 || area.Height <= 0)
            {
                return;
            }

            var selected = args.Item.Selected;
            var focused = selected && Focused;
            var background = focused ? DesktopTheme.Selection : selected ? DesktopTheme.Raised : DesktopTheme.Field;
            var foreground = focused ? SystemColors.HighlightText : DesktopTheme.IsDark ? DesktopTheme.Text : SystemColors.WindowText;
            using (var fill = new SolidBrush(background))
            {
                args.Graphics.FillRectangle(fill, area);
            }

            // TMAC leaves the check box area of a selected row white; the highlight starts 18 px into the first column.
            if (args.ColumnIndex == 0 && selected)
            {
                using var gutter = new SolidBrush(DesktopTheme.Field);
                args.Graphics.FillRectangle(gutter, area.Left, area.Top, 18, area.Height);
            }

            var textLeft = area.Left + 6;
            if (args.ColumnIndex == 0)
            {
                var box = new Rectangle(area.Left + 4, area.Top + 2, 13, 13);
                using (var frame = new Pen(Color.FromArgb(128, 128, 128)))
                {
                    using var boxFill = new SolidBrush(DesktopTheme.IsDark ? DesktopTheme.Raised : Color.White);
                    args.Graphics.FillRectangle(boxFill, box);
                    args.Graphics.DrawRectangle(frame, box.X, box.Y, 12, 12);
                    args.Graphics.DrawRectangle(frame, box.X + 1, box.Y + 1, 10, 10);
                }

                if (args.Item.Checked)
                {
                    using var tick = new SolidBrush(DesktopTheme.IsDark ? DesktopTheme.Accent : Color.Black);
                    for (var row = 0; row < TickRows.Length; row++)
                    {
                        for (var col = 0; col < TickRows[row].Length; col++)
                        {
                            if (TickRows[row][col] == '#')
                            {
                                args.Graphics.FillRectangle(tick, box.X + 3 + col, box.Y + 3 + row, 1, 1);
                            }
                        }
                    }
                }

                textLeft = area.Left + 20;
            }

            var hdc = args.Graphics.GetHdc();
            try
            {
                var old = SelectObject(hdc, _tmacFont);
                SetBkMode(hdc, 1);
                SetTextColor(hdc, ColorTranslator.ToWin32(foreground));
                var rect = new RECT { left = textLeft, top = area.Top, right = area.Right - 6, bottom = area.Bottom };
                var align = args.Header.TextAlign switch
                {
                    HorizontalAlignment.Right => 0x2u,
                    HorizontalAlignment.Center => 0x1u,
                    _ => 0x0u,
                };
                if (Columns.ContainsKey(nameof(DTO.NetworkConnection.RuleSummary)) && args.Header is OLVColumn
                    { AspectName: nameof(DTO.NetworkConnection.RuleSummary) or nameof(DTO.NetworkConnection.LinkStatus)
                        or nameof(DTO.NetworkConnection.ConnectionName) })
                    align |= 0x8000 /* DT_END_ELLIPSIS */;
                DrawTextW(hdc, args.SubItem.Text, -1, ref rect, align | 0x4 /* VCENTER */ | 0x20 /* SINGLELINE */ | 0x800 /* NOPREFIX */);
                SelectObject(hdc, old);
            }
            finally
            {
                args.Graphics.ReleaseHdc(hdc);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int left, top, right, bottom;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int DrawTextW(IntPtr hdc, string text, int count, ref RECT rect, uint format);

        [DllImport("gdi32.dll", ExactSpelling = true)]
        private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);

        [DllImport("gdi32.dll", ExactSpelling = true)]
        private static extern int SetBkMode(IntPtr hdc, int mode);

        [DllImport("gdi32.dll", ExactSpelling = true)]
        private static extern int SetTextColor(IntPtr hdc, int color);

        protected override void OnDrawSubItem(DrawListViewSubItemEventArgs args)
        {
            if (_tmacFont != IntPtr.Zero)
            {
                DrawTmacSubItem(args);
                return;
            }

            if (!_classicAppearance)
            {
                base.OnDrawSubItem(args);
                return;
            }

            var area = args.Bounds;
            area.Width = Math.Min(area.Width, args.Header.Width);
            if (area.Width <= 0 || area.Height <= 0)
            {
                return;
            }

            var selected = args.Item.Selected;
            var background = selected ? SystemColors.Highlight : args.ItemIndex % 2 == 0 ? Color.White : AlternateColor;
            using var fill = new SolidBrush(background);
            args.Graphics.FillRectangle(fill, area);
            if (!selected)
            {
                using var gridLine = new Pen(GridLineColor);
                args.Graphics.DrawLine(gridLine, area.Left, area.Bottom - 1, area.Right - 1, area.Bottom - 1);
                args.Graphics.DrawLine(gridLine, area.Right - 1, area.Top, area.Right - 1, area.Bottom - 1);
            }

            var textArea = Rectangle.Inflate(area, -3, 0);
            if (args.ColumnIndex == 0)
            {
                var checkSize = Math.Min(area.Height - 2, Font.Height);
                var check = new Rectangle(area.Left + 2, area.Top + (area.Height - checkSize) / 2, checkSize, checkSize);
                ControlPaint.DrawCheckBox(args.Graphics, check, args.Item.Checked ? ButtonState.Checked : ButtonState.Normal);
                textArea.X += checkSize + 1;
                textArea.Width -= checkSize + 1;
            }

            var alignment = args.Header.TextAlign == HorizontalAlignment.Left ? TextFormatFlags.Left : TextFormatFlags.HorizontalCenter;
            TextRenderer.DrawText(args.Graphics, args.SubItem.Text, Font, textArea,
                selected ? SystemColors.HighlightText : Color.Black,
                alignment | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        }
    }
}
