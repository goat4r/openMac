using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Dzmac.Controls;

namespace Dzmac.Forms
{
    // The application has a single UI thread. Helpers and the console never need a theme.
    internal static class DesktopTheme
    {
        [ThreadStatic] private static bool _preferDark;
        public static bool PreferDark { get => _preferDark; set => _preferDark = value; }
        public static bool IsDark => PreferDark && !SystemInformation.HighContrast;

        // Classic controls copy the Windows colours. Some desktop themes make those dark without turning on high
        // contrast, so light mode then needs its own palette. With ordinary colours the native controls stay untouched.
        public static bool IsLightPalette => !PreferDark && !SystemInformation.HighContrast && WindowsColorsAreDark();
        public static bool IsStyled => IsDark || IsLightPalette;

        /// <summary>Test seam: whether the Windows colours are too dark for light mode.</summary>
        internal static Func<bool> WindowsColorsAreDark { get; set; } = ReadWindowsColors;
        internal static bool ReadWindowsColors()
            => SystemColors.Control.GetBrightness() < 0.5f || SystemColors.Window.GetBrightness() < 0.5f;

        public static Color Surface => Pick(Color.FromArgb(35, 41, 50), Color.FromArgb(240, 240, 240), SystemColors.Control);
        public static Color Field => Pick(Color.FromArgb(23, 29, 37), Color.FromArgb(255, 255, 255), SystemColors.Window);
        public static Color Raised => Pick(Color.FromArgb(53, 64, 78), Color.FromArgb(225, 229, 234), SystemColors.Control);
        public static Color Hover => Pick(Color.FromArgb(64, 82, 102), Color.FromArgb(209, 223, 240), SystemColors.ControlLight);
        public static Color Text => Pick(Color.FromArgb(235, 241, 247), Color.FromArgb(0, 0, 0), SystemColors.ControlText);
        public static Color FieldText => IsStyled ? Text : SystemColors.WindowText;
        public static Color Muted => Pick(Color.FromArgb(170, 185, 202), Color.FromArgb(105, 105, 105), SystemColors.GrayText);
        public static Color Accent => Pick(Color.FromArgb(122, 215, 247), Color.FromArgb(0, 84, 166), SystemColors.HotTrack);
        public static Color Edge => Pick(Color.FromArgb(87, 102, 121), Color.FromArgb(160, 160, 160), SystemColors.ControlDark);
        public static Color Grid => IsDark ? Color.FromArgb(51, 61, 75) : Color.FromArgb(240, 240, 240);
        public static Color Selection => Pick(Color.FromArgb(23, 92, 129), Color.FromArgb(0, 102, 184), SystemColors.Highlight);
        public static Color SelectionText => IsStyled ? Color.FromArgb(255, 255, 255) : SystemColors.HighlightText;

        private static Color Pick(Color dark, Color light, Color windows) => IsDark ? dark : IsLightPalette ? light : windows;

        private enum Palette { Windows, Light, Dark }

        private sealed class Styling
        {
            public Palette Palette;
            public readonly List<Action> Undo = new List<Action>();
        }

        // Preserve the original mix of native styles and owner-drawn controls for a lossless return to them.
        private static readonly ConditionalWeakTable<Form, Styling> Restore = new();

        public static void Apply(Form form)
        {
            var palette = IsDark ? Palette.Dark : IsLightPalette ? Palette.Light : Palette.Windows;
            Restore.TryGetValue(form, out var previous);
            if ((previous?.Palette ?? Palette.Windows) == palette) return;
            form.SuspendLayout();
            try
            {
                if (previous != null)
                {
                    form.HandleCreated -= RefreshCaption;
                    Restore.Remove(form);
                    for (var i = previous.Undo.Count - 1; i >= 0; i--) previous.Undo[i]();
                }

                if (palette != Palette.Windows)
                {
                    var styling = new Styling { Palette = palette };
                    Restore.Add(form, styling);
                    Style(form, styling.Undo);
                    form.HandleCreated += RefreshCaption;
                }

                if (form.IsHandleCreated) RefreshCaption(form, EventArgs.Empty);
            }
            finally
            {
                form.ResumeLayout(false);
                form.Invalidate(true);
            }
        }

        private static void RefreshCaption(object sender, EventArgs e)
        {
            var window = ((Form)sender).Handle;
            var dark = IsDark ? 1 : 0;
            // DWMWA_USE_IMMERSIVE_DARK_MODE was 19 on the first Windows 10 versions to support it.
            if (DwmSetWindowAttribute(window, 20, ref dark, sizeof(int)) != 0)
                DwmSetWindowAttribute(window, 19, ref dark, sizeof(int));

            // Windows 11 can also colour the caption itself. -1 returns it to the Windows default.
            var caption = IsLightPalette ? ColorTranslator.ToWin32(Color.White) : -1;
            var title = IsLightPalette ? ColorTranslator.ToWin32(Color.Black) : -1;
            DwmSetWindowAttribute(window, 35, ref caption, sizeof(int));
            DwmSetWindowAttribute(window, 36, ref title, sizeof(int));

            // Windows 10 keeps the old caption until the window is next activated, so ask for both states now.
            if (!((Form)sender).Visible) return;
            var active = GetForegroundWindow() == window;
            SendMessageW(window, 0x0086 /* WM_NCACTIVATE */, new IntPtr(active ? 0 : 1), IntPtr.Zero);
            SendMessageW(window, 0x0086, new IntPtr(active ? 1 : 0), IntPtr.Zero);
        }

        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern IntPtr SendMessageW(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        private static void Style(Control control, List<Action> undo)
        {
            // Capture children first. Assigning a parent colour can change inherited colours immediately.
            foreach (Control child in control.Controls) Style(child, undo);

            if (control is ListView or ScrollBar or TextBox { Multiline: true, ScrollBars: not ScrollBars.None })
                undo.Add(new ThemedScrollBar(control).Detach);

            var back = control.BackColor;
            var fore = control.ForeColor;
            var fill = Surface;
            var ink = fore == Color.Blue ? Accent : Text;
            switch (control)
            {
                case LinkLabel link:
                    var normal = link.LinkColor;
                    var active = link.ActiveLinkColor;
                    var visited = link.VisitedLinkColor;
                    var disabled = link.DisabledLinkColor;
                    undo.Add(() =>
                    {
                        link.LinkColor = normal;
                        link.ActiveLinkColor = active;
                        link.VisitedLinkColor = visited;
                        link.DisabledLinkColor = disabled;
                    });
                    link.LinkColor = link.VisitedLinkColor = Accent;
                    link.ActiveLinkColor = Text;
                    link.DisabledLinkColor = Muted;
                    break;
                case ButtonBase button:
                    var style = button.FlatStyle;
                    var visual = button.UseVisualStyleBackColor;
                    var border = button.FlatAppearance.BorderColor;
                    var hover = button.FlatAppearance.MouseOverBackColor;
                    undo.Add(() =>
                    {
                        button.Paint -= PaintCaption;
                        button.FlatStyle = style;
                        button.UseVisualStyleBackColor = visual;
                        button.FlatAppearance.BorderColor = border;
                        button.FlatAppearance.MouseOverBackColor = hover;
                    });
                    button.FlatStyle = FlatStyle.Flat;
                    button.Paint += PaintCaption;
                    button.UseVisualStyleBackColor = false;
                    button.FlatAppearance.BorderColor = Edge;
                    button.FlatAppearance.MouseOverBackColor = Hover;
                    if (button is Button) fill = Raised;
                    break;
                case GroupBox box:
                    var groupStyle = box.FlatStyle;
                    undo.Add(() => box.FlatStyle = groupStyle);
                    box.FlatStyle = FlatStyle.Flat;
                    break;
                case TabPage page:
                    var visualPage = page.UseVisualStyleBackColor;
                    undo.Add(() => page.UseVisualStyleBackColor = visualPage);
                    page.UseVisualStyleBackColor = false;
                    break;
                case TabControl _:
                    // TmacTabPainter paints the tab strip and frame.
                    return;
                case ListView list:
                    var lines = list.GridLines;
                    var header = new DarkHeader(list);
                    var rows = list.OwnerDraw ? null : new ThemedSelection(list);
                    undo.Add(() => { rows?.Detach(); header.Detach(); list.GridLines = lines; });
                    list.GridLines = false;
                    fill = Field;
                    break;
                case ComboBox combo:
                    var comboStyle = combo.FlatStyle;
                    var arrow = new ThemedDropButton(combo);
                    undo.Add(() => { arrow.Detach(); combo.FlatStyle = comboStyle; });
                    combo.FlatStyle = FlatStyle.Flat;
                    fill = Field;
                    break;
                case TextBoxBase { ReadOnly: true, BorderStyle: BorderStyle.None }:
                    break;
                case TextBoxBase _:
                case ListBox _:
                case UpDownBase _:
                case MacTextBox _:
                case TmacIpAddressBox _:
                    fill = control.Enabled ? Field : Surface;
                    break;
                case Label _ when control.Parent is MacTextBox:
                    fill = control.Enabled ? Field : Surface;
                    break;
                case Panel _ when back == SystemColors.Window:
                    fill = Field;
                    break;
            }

            undo.Add(() => { control.BackColor = back; control.ForeColor = fore; });
            control.BackColor = fill;
            control.ForeColor = ink;
        }

        // Classic FlatStyle buttons otherwise draw disabled captions almost black on a dark face.
        // Compact legacy check boxes also need their text centred without the usual vertical padding.
        private static void PaintCaption(object sender, PaintEventArgs e)
        {
            var button = (ButtonBase)sender;
            var option = button is CheckBox or RadioButton;
            if (button.Enabled && (!option || button.Height >= 17)) return;
            if (button.Image != null || button.Text.Length == 0) return;
            var area = button.ClientRectangle;
            if (option)
            {
                area.X += 16;
                area.Width -= 16;
            }
            else area.Inflate(-1, -1);
            if (area.Width < 1 || area.Height < 1) return;
            using var face = new SolidBrush(button.BackColor);
            e.Graphics.FillRectangle(face, area);
            var flags = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
                (option ? TextFormatFlags.Left | TextFormatFlags.NoPadding : TextFormatFlags.HorizontalCenter);
            if (!button.UseMnemonic) flags |= TextFormatFlags.NoPrefix;
            TextRenderer.DrawText(e.Graphics, button.Text, button.Font, area, button.Enabled ? Text : Muted, flags);
            if (button.Focused) ControlPaint.DrawFocusRectangle(e.Graphics, area, Text, button.BackColor);
        }
    }
}
