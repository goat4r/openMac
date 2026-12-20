using System;
using System.Windows.Forms;
using Dzmac.Core;
using Dzmac.Core.Automation;
using Dzmac.Core.Presets;
using Dzmac.Core.Reporting;
using Dzmac.DTO;
using Microsoft.Win32;

namespace Dzmac.Forms
{
    internal partial class MainForm
    {
        private PresetApplyPlan? ConfirmPreset(TpfPreset preset, NetworkConnection connection)
        {
            try
            {
                var plan = new PresetApplyPlan(preset, CreatePresetMac, AutoStartCheckBox!.Checked,
                    ZeroTwoCheckBox!.Checked, _protectConnection.Checked);
                var snapshot = new PresetSnapshot
                {
                    Current = ToReportEntry(connection),
                    OriginalMac = connection.OriginalMac,
                    StoredMac = connection.Adapter.ActiveMacAddress,
                    Proxy = plan.Network.Proxy is null ? null : WindowsProxySettings.Read(),
                    AutomaticDns4 = plan.Network.Ipv4 is not null && UsesAutomaticDns(connection.ConfigId),
                    AutomaticDns6 = plan.Network.Ipv6 is not null && ReportNetworkSettings.ReadIpv6Dns(connection.ConfigId, false).Count == 0,
                    Ipv6Index = plan.Network.Ipv6 is null ? 0 :
                        connection.Adapter.TrafficInterface.GetIPProperties().GetIPv6Properties()?.Index ?? 0
                };
                var preview = PresetPreviewBuilder.Build(plan, snapshot);
                using var dialog = new PresetPreviewDialog(preset.Name, connection.Name, preview);
                if (dialog.ShowDialog(this) == DialogResult.OK && preview.HasChanges && !ActionInProgress &&
                    ReferenceEquals(connection, _selected) && ReferenceEquals(preset, GetSelectedPreset()))
                    return plan;
            }
            catch (Exception ex)
            {
                AppError.Show(ex, this);
            }
            return null;
        }

        private static bool UsesAutomaticDns(string configId)
        {
            using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\{Guid.Parse(configId):B}");
            return string.IsNullOrWhiteSpace(key?.GetValue("NameServer") as string);
        }

        private (bool Applied, string? Note) ApplyPreset(NetworkConnection connection, PresetApplyPlan plan)
        {
            MacOperationResult? Retry(WifiRetryPlan offer)
            {
                RequireCurrentAdapter(connection);
                var accepted = (bool)Invoke(new Func<bool>(() =>
                {
                    UseWaitCursor = false;
                    try
                    {
                        using var dialog = new WifiRefusedDialog(offer, connection.ActiveMac);
                        return dialog.ShowDialog(this) == DialogResult.Retry;
                    }
                    finally { UseWaitCursor = true; }
                }));
                if (!accepted) return null;

                RequireCurrentAdapter(connection);
                return ConnectionRecovery.Apply(connection.Adapter, offer.Target,
                    WifiRetryPlan.RetryOptions(plan.Options), plan.CheckSeconds, ConfirmChange);
            }

            return plan.Execute(() => ApplyPresetMac(connection, plan), Retry, () => plan.Network.Apply(connection.Adapter));
        }
    }
}
