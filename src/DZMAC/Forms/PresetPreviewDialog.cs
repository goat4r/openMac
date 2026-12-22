using System.Drawing;
using System.Windows.Forms;
using Dzmac.Core.Presets;

namespace Dzmac.Forms
{
    internal sealed class PresetPreviewDialog : Form
    {
        internal PresetPreviewDialog(string preset, string connection, PresetPreview preview)
        {
            SuspendLayout();
            Text = "What will change";
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(664, 398);
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = ShowInTaskbar = ShowIcon = false;
            MinimumSize = SizeFromClientSize(new Size(500, 260));

            var summary = new Label
            {
                Bounds = new Rectangle(12, 12, 640, 40),
                Text = $"{preview.Summary}\r\n{preset} on {connection}",
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                AutoEllipsis = true, UseMnemonic = false
            };
            var table = new DataGridView
            {
                Bounds = new Rectangle(12, 56, 640, 288),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom,
                AccessibleName = "Preset settings",
                AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
                ReadOnly = true, RowHeadersVisible = false, MultiSelect = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize,
                BackgroundColor = DesktopTheme.Field, GridColor = DesktopTheme.Edge,
                EnableHeadersVisualStyles = false,
                ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
                {
                    BackColor = DesktopTheme.Raised, ForeColor = DesktopTheme.Text, Padding = new Padding(4)
                },
                DefaultCellStyle = new DataGridViewCellStyle
                {
                    BackColor = DesktopTheme.Field, ForeColor = DesktopTheme.Text,
                    WrapMode = DataGridViewTriState.True, Padding = new Padding(4)
                }
            };
            foreach (var name in new[] { "Setting", "Now", "After" })
                table.Columns.Add(new DataGridViewTextBoxColumn
                {
                    HeaderText = name, FillWeight = name == "Setting" ? 75 : 110,
                    SortMode = DataGridViewColumnSortMode.NotSortable
                });
            foreach (var row in preview.Rows)
            {
                var index = table.Rows.Add(row.Setting, row.Now, row.After);
                var style = table.Rows[index].DefaultCellStyle;
                style.BackColor = style.SelectionBackColor = row.Changed ? DesktopTheme.Selection : DesktopTheme.Field;
                style.ForeColor = style.SelectionForeColor = row.Changed ? DesktopTheme.SelectionText : DesktopTheme.Text;
            }

            var apply = TmacDialog.Button("&Apply", 444, 356, 100, 30);
            var cancel = TmacDialog.Button("&Cancel", 552, 356, 100, 30);
            apply.Anchor = cancel.Anchor = AnchorStyles.Right | AnchorStyles.Bottom;
            apply.DialogResult = DialogResult.OK;
            apply.Enabled = preview.HasChanges;
            cancel.DialogResult = DialogResult.Cancel;
            Controls.AddRange(new Control[] { summary, table, apply, cancel });
            CancelButton = cancel;
            AcceptButton = apply;
            ActiveControl = cancel;
            DesktopTheme.Apply(this);
            ResumeLayout(true);
        }
    }
}
