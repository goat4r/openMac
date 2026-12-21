using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using Dzmac.Core;

namespace Dzmac.Forms
{
    internal partial class MainForm
    {
        private readonly Label _driverVerdict = new Label
        {
            Name = "DriverVerdict", AccessibleName = "Driver support", TabStop = false,
            AutoSize = false, TextAlign = ContentAlignment.MiddleLeft
        };
        private readonly DriverVerdictCache _verdicts = new DriverVerdictCache();

        private async Task ShowDriverVerdictAsync()
        {
            _driverVerdict.Text = string.Empty;
            _driverVerdict.AccessibleDescription = string.Empty;
            _connectionDetailsTooltip.SetToolTip(_driverVerdict, string.Empty);
            var row = _selected;
            if (row == null || !row.Enabled || row.Adapter.InspectionOnly || row.Adapter.IsDisabledDevice) return;

            var verdict = await _verdicts.GetAsync(row.ConfigId, () => AdapterCapabilities.Probe(row.Adapter));
            if (IsDisposed || Disposing || row != _selected || !row.Enabled || verdict == null) return;
            _driverVerdict.Text = verdict.Label;
            _driverVerdict.AccessibleDescription = verdict.Label + ". " + verdict.Explanation;
            _connectionDetailsTooltip.SetToolTip(_driverVerdict, verdict.Explanation);
        }
    }
}
