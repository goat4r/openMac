using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Dzmac.Forms;

namespace Dzmac.Controls
{
    /// <summary>
    ///     TMAC's IPAddress user control (form data at file offset 0x20600; VM pixels, December 7): a 131 x 22 white field
    ///     with a sunken border drawn by line controls, four borderless Arial 9 pt boxes of 25 x 16 at x = 4, 36, 68, 100
    ///     (y = 4), and a white Arial Bold 9.75 pt label "       .       .       ." behind them for the dots.
    /// </summary>
    internal sealed class TmacIpAddressBox : UserControl
    {
        private const string Dots = "       .       .       .";
        private static readonly Color Light = Color.FromArgb(227, 227, 227);
        private static readonly Color Shadow = Color.FromArgb(160, 160, 160);
        private static readonly Color Dark = Color.FromArgb(105, 105, 105);
        private readonly TextBox[] _octets;
        private readonly Font _boxFont = new("Arial", 9f);
        private readonly Font _dotFont = new("Arial", 9.75f, FontStyle.Bold);

        public TmacIpAddressBox()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            // High contrast supplies the text colour, so it has to supply the background too.
            var paper = SystemInformation.HighContrast ? SystemColors.Window : Color.White;
            BackColor = paper;
            Size = new Size(131, 22);
            Tag = Forms.TmacDialog.OwnFont;
            _octets = new[] { 4, 36, 68, 100 }.Select((left, index) => new TextBox
            {
                BorderStyle = BorderStyle.None,
                AutoSize = false,
                Bounds = new Rectangle(left, 4, 25, 16),
                TextAlign = HorizontalAlignment.Center,
                MaxLength = 3,
                Font = _boxFont,
                BackColor = paper,
                TabIndex = index,
                Tag = Forms.TmacDialog.OwnFont,
            }).ToArray();
            for (var i = 0; i < _octets.Length; i++)
            {
                var index = i;
                var box = _octets[i];
                box.KeyPress += (_, e) => OnOctetKeyPress(index, e);
                box.TextChanged += (_, e) => OnTextChanged(e);
                box.Enter += (_, _) => box.SelectAll();
            }

            Controls.AddRange(_octets);
        }

        /// <summary>"a.b.c.d", or empty when every box is empty.</summary>
        public override string Text
        {
            get => _octets.All(box => box.TextLength == 0) ? string.Empty : string.Join(".", _octets.Select(box => box.Text));
            set
            {
                var parts = (value ?? string.Empty).Split('.');
                for (var i = 0; i < _octets.Length; i++)
                {
                    _octets[i].Text = i < parts.Length ? parts[i] : string.Empty;
                }
            }
        }

        public void FocusFirstEmpty()
        {
            var box = _octets.FirstOrDefault(o => o.TextLength < 3) ?? _octets[0];
            box.Focus();
            box.SelectionStart = box.TextLength;
            box.SelectionLength = 0;
        }

        private void OnOctetKeyPress(int index, KeyPressEventArgs e)
        {
            var box = _octets[index];
            if (e.KeyChar == '.' || e.KeyChar == ' ')
            {
                e.Handled = true;
                if (box.TextLength > 0 && index < _octets.Length - 1)
                {
                    _octets[index + 1].Focus();
                }

                return;
            }

            if (e.KeyChar == '\b')
            {
                if (box.TextLength == 0 && index > 0)
                {
                    e.Handled = true;
                    var previous = _octets[index - 1];
                    previous.Focus();
                    previous.SelectionStart = previous.TextLength;
                }

                return;
            }

            if (e.KeyChar < '0' || e.KeyChar > '9')
            {
                e.Handled = true;
                return;
            }

            if (box.SelectionLength == 0 && box.TextLength == 2 && index < _octets.Length - 1)
            {
                BeginInvoke(new Action(() => _octets[index + 1].Focus()));
            }
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            // The dots sit 2 px right of and below the label origin in TMAC (VM pixels, December 7).
            TextRenderer.DrawText(g, Dots, _dotFont, new Point(2, 2), Enabled ? ForeColor : DesktopTheme.Muted, BackColor,
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            using var shadow = new Pen(Shadow);
            using var dark = new Pen(Dark);
            using var light = new Pen(DesktopTheme.IsDark ? DesktopTheme.Edge : Light);
            g.DrawLine(shadow, 0, 0, 0, 20);
            g.DrawLine(shadow, 0, 0, 129, 0);
            g.DrawLine(dark, 1, 1, 1, 19);
            g.DrawLine(dark, 1, 1, 128, 1);
            g.DrawLine(light, 129, 1, 129, 20);
            g.DrawLine(light, 1, 20, 129, 20);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _boxFont.Dispose();
                _dotFont.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
