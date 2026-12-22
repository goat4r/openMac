using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Dzmac.Forms
{
    internal partial class MainForm
    {
        private void InitializeDesktopTheme()
        {
            var tabs = InfoTabs!;
            var toggle = new ThemeButton
            {
                Name = "ThemeToggle",
                Bounds = new Rectangle(tabs.Right - 96, tabs.Top, 94, 20),
                TabIndex = tabs.TabIndex + 1,
                Cursor = Cursors.Hand
            };
            Controls.Add(toggle);
            toggle.BringToFront();

            var option = new MenuItem("Dark &mode") { Shortcut = Shortcut.CtrlShiftL };
            foreach (MenuItem item in _tmacMenu!.MenuItems)
            {
                if (!ReferenceEquals(item.Tag, OptionsMenu)) continue;
                item.MenuItems.Add("-");
                item.MenuItems.Add(option);
                break;
            }

            var menu = new ThemedMenu(_tmacMenu);
            void RefreshTheme()
            {
                ApplyDesktopPalette();
                menu.Apply(this);
                var dark = DesktopTheme.IsDark;
                option.Checked = dark;
                toggle.Enabled = option.Enabled = !SystemInformation.HighContrast;
                toggle.Text = dark ? "Light mode" : "Dark mode";
                toggle.AccessibleName = "Switch to " + toggle.Text.ToLowerInvariant();
                _connectionDetailsTooltip.SetToolTip(toggle, toggle.Enabled
                    ? toggle.AccessibleName + " (Ctrl+Shift+L)"
                    : "Windows high contrast controls the colours.");
                toggle.Invalidate();
            }

            void ToggleTheme(object sender, EventArgs e)
            {
                if (SystemInformation.HighContrast) return;
                DesktopTheme.PreferDark = !DesktopTheme.PreferDark;
                RefreshTheme();
                SaveDesktopPreferences();
            }

            toggle.Click += ToggleTheme;
            option.Click += ToggleTheme;
            SystemColorsChanged += (_, _) => RefreshTheme();
            // Notifications joins the Options menu while the window loads, after this constructor code.
            Shown += (_, _) => menu.Apply(this);
            MenuStart += (_, _) => menu.Apply();
            RefreshTheme();
        }

        private void ApplyDesktopPalette()
        {
            var combo = VendorComboBox!;
            if (_vendorComboItems == null || combo.Items.Count == 0)
            {
                DesktopTheme.Apply(this);
                return;
            }

            // WinForms can replay the entire combo when a parent changes its native style.
            // Reuse the cached rows in small batches. Never commit a new address during a theme change.
            var text = combo.Text;
            if (combo.SelectedIndex >= 0) _vendorSelectionToRestore = combo.SelectedIndex;
            combo.BeginUpdate();
            try
            {
                combo.Items.Clear();
                DesktopTheme.Apply(this);
                combo.Text = text;
            }
            finally { combo.EndUpdate(); }
            _ = EnsureVendorComboDataSourceAsync();
        }

        private sealed class ThemeButton : Button
        {
            private bool _hover;
            public ThemeButton()
            {
                FlatStyle = FlatStyle.Flat;
                FlatAppearance.BorderSize = 0;
                SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            }

            protected override void OnMouseEnter(EventArgs e)
            {
                base.OnMouseEnter(e);
                _hover = true;
                Invalidate();
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                base.OnMouseLeave(e);
                _hover = false;
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var dark = DesktopTheme.IsDark;
                var face = Enabled && _hover ? (dark ? DesktopTheme.Raised : DesktopTheme.Hover) : DesktopTheme.Surface;
                var ink = Enabled ? DesktopTheme.Text : DesktopTheme.Muted;
                var g = e.Graphics;
                g.Clear(face);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                if (dark)
                {
                    using var sun = new SolidBrush(Color.FromArgb(255, 210, 114));
                    using var rays = new Pen(sun, 1.4f);
                    g.FillEllipse(sun, 7, 6, 8, 8);
                    for (var i = 0; i < 8; i++)
                    {
                        var x = (float)Math.Cos(i * Math.PI / 4);
                        var y = (float)Math.Sin(i * Math.PI / 4);
                        g.DrawLine(rays, 11 + 5.5f * x, 10 + 5.5f * y, 11 + 7.5f * x, 10 + 7.5f * y);
                    }
                }
                else
                {
                    using var moon = new SolidBrush(SystemInformation.HighContrast ? ink : Color.FromArgb(40, 71, 118));
                    using var cutout = new SolidBrush(face);
                    g.FillEllipse(moon, 4, 3, 14, 14);
                    g.FillEllipse(cutout, 9, 1, 12, 12);
                }
                TextRenderer.DrawText(g, Text, Font, new Rectangle(22, 0, Width - 22, Height), ink,
                    TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                if (Focused && ShowFocusCues)
                    ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -1, -1), ink, face);
            }
        }
    }
}
