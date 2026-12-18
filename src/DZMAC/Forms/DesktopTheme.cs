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
        public static Color Surface => IsDark ? Color.FromArgb(35, 41, 50) : SystemColors.Control;
        public static Color Field => IsDark ? Color.FromArgb(23, 29, 37) : SystemColors.Window;
        public static Color Raised => IsDark ? Color.FromArgb(53, 64, 78) : SystemColors.Control;
        public static Color Text => IsDark ? Color.FromArgb(235, 241, 247) : SystemColors.ControlText;
        public static Color Muted => IsDark ? Color.FromArgb(170, 185, 202) : SystemColors.GrayText;
        public static Color Accent => IsDark ? Color.FromArgb(122, 215, 247) : SystemColors.HotTrack;
        public static Color Edge => IsDark ? Color.FromArgb(87, 102, 121) : SystemColors.ControlDark;
        public static Color Grid => IsDark ? Color.FromArgb(51, 61, 75) : Color.FromArgb(240, 240, 240);
        public static Color Selection => IsDark ? Color.FromArgb(23, 92, 129) : SystemColors.Highlight;

        // Preserve the original mix of native styles and owner-drawn controls for a lossless return to light.
        private static readonly ConditionalWeakTable<Form, List<Action>> Restore = new();

        public static void Apply(Form form)
        {
            var dark = IsDark;
            if (Restore.TryGetValue(form, out var previous) == dark) return;
            form.SuspendLayout();
            try
            {
                if (dark)
                {
                    var undo = new List<Action>();
                    Restore.Add(form, undo);
                    Style(form, undo);
                    form.HandleCreated += RefreshCaption;
                }
                else
                {
                    form.HandleCreated -= RefreshCaption;
                    Restore.Remove(form);
                    for (var i = previous!.Count - 1; i >= 0; i--) previous[i]();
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
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        private static void Style(Control control, List<Action> undo)
        {
            // Capture children first. Assigning a parent colour can change inherited colours immediately.
            foreach (Control child in control.Controls) Style(child, undo);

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
                    button.FlatAppearance.MouseOverBackColor = Color.FromArgb(64, 82, 102);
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
                    undo.Add(() => { header.Detach(); list.GridLines = lines; });
                    list.GridLines = false;
                    fill = Field;
                    break;
                case ComboBox combo:
                    var comboStyle = combo.FlatStyle;
                    undo.Add(() => combo.FlatStyle = comboStyle);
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
