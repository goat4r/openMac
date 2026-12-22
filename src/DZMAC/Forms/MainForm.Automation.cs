using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Dzmac.Core;
using Dzmac.Core.Automation;

namespace Dzmac.Forms
{
    internal partial class MainForm
    {
        private readonly LinkLabel _privateNetworkLink = new LinkLabel
        {
            Name = "PrivateNetworkLink",
            Text = "Use a private address on this network",
            TabStop = true,
            AutoSize = false,
            UseMnemonic = false,
            Enabled = false
        };
        private bool _savingNetworkRule;
        private bool _settingPause;

        private void ShowAutomation(bool showAgent = false)
        {
            try
            {
                if (!Visible || WindowState == FormWindowState.Minimized) _notificationArea.RestoreWindow();
                using var dialog = new AutomationDialog(_selected?.ConfigId, showAgent);
                dialog.ShowDialog(this);
                if (!IsDisposed) _ = RefreshConnectionsBackground();
            }
            catch (Exception ex) { if (!IsDisposed) AppError.Show(ex, this); }
        }

        private void ConfigureAutomationTray()
        {
            var status = new MenuItem { Enabled = false };
            MenuItem Option(string label, PauseMode mode)
                => new MenuItem(label, async (_, _) => await SetTrayPauseAsync(mode)) { Tag = mode };
            var pause = new MenuItem("&Pause automation", new[]
            {
                status, new MenuItem("-"),
                Option("For &1 hour", PauseMode.OneHour),
                Option("Until Windows &restarts", PauseMode.UntilRestart),
                Option("Until I re&sume", PauseMode.UntilResumed),
                new MenuItem("-"), Option("Resume &now", PauseMode.None)
            });
            _notificationArea.AddAutomationCommands(new MenuItem("&Automation...", (_, _) => ShowAutomation()), pause, () =>
            {
                pause.Enabled = !_settingPause;
                PauseMode? current = null;
                try
                {
                    var state = AutomationPause.GetStatus();
                    current = state.Mode;
                    status.Text = state.Description;
                }
                catch (Exception ex)
                {
                    status.Text = "Pause status unavailable";
                    Diagnostics.Warning("tray_pause_status_failed", null, ("exception", ex.GetType().Name));
                }

                foreach (MenuItem entry in pause.MenuItems)
                {
                    if (entry.Tag is not PauseMode mode) continue;
                    entry.Checked = mode != PauseMode.None && mode == current;
                    entry.Enabled = mode != PauseMode.None || current != PauseMode.None;
                }
            });
        }

        private async Task SetTrayPauseAsync(PauseMode mode)
        {
            if (_settingPause) return;
            _settingPause = true;
            try
            {
                var result = await Task.Run(() => AutomationPause.Set(mode));
                if (!IsDisposed) _notificationArea.Notify(result.Description);
            }
            catch (Exception ex) { if (!IsDisposed) AppError.Show(ex, this); }
            finally { _settingPause = false; }
        }

        private async Task SavePrivateNetworkRuleAsync()
        {
            if (_selected == null || !_privateNetworkLink.Enabled || _savingNetworkRule) return;
            var id = _selected.ConfigId;
            _savingNetworkRule = true;
            UpdateSelectionState();
            try
            {
                var adapter = await Task.Run(() => new WindowsAgentHost().Observe().FirstOrDefault(
                    a => string.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase)));
                if (IsDisposed || _selected?.ConfigId != id) return;
                if (adapter == null || !adapter.Connected || adapter.Kind is not (AdapterKind.WiFi or AdapterKind.Ethernet) ||
                    AutomationEditor.CurrentNetwork(adapter) is not { IsSpecific: true } network)
                {
                    AppMessageBox.Show(this, "Connect to Wi-Fi or Ethernet and try again. OpenMAC needs the Wi-Fi name or the router address to identify this network.",
                        "Private address", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                var config = AutomationStore.Load();
                if (PrivateNetworkRule.Conflict(config, adapter, network) is { } existing)
                {
                    if (AppMessageBox.Show(this, $"The rule “{existing.Name}” already covers this network. Open Automation to review it?",
                        "Private address", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                        ShowAutomation();
                    return;
                }

                if (AppMessageBox.Show(this, $"Use the same private address each time {adapter.Name} connects to {network}?\r\n\r\n" +
                    "This saves a rule for this adapter only. If the agent is running, it may restart the connection immediately.",
                    "Private address", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    return;

                // Never silently replace a rule added by the console while confirmation was open.
                await Task.Run(() => AutomationStore.Update(current => PrivateNetworkRule.Add(current, adapter, network)));
                if (IsDisposed) return;
                string note;
                try
                {
                    var state = AutomationPause.GetStatus();
                    var tasks = await Task.Run(AgentTasks.Query);
                    if (IsDisposed) return;
                    if (state.IsPaused) note = state.Description;
                    else if (!tasks.TryGetValue(AgentTasks.ResidentName, out var resident) || !resident.Installed)
                        note = "The agent is not installed.";
                    else if (!resident.Running) note = "The agent is stopped.";
                    else
                    {
                        _notificationArea.Notify("Private address rule saved for " + adapter.Name + ".");
                        return;
                    }
                }
                catch (Exception ex)
                {
                    Diagnostics.Warning("private_rule_status_failed", ex.Message);
                    note = "OpenMAC could not read the agent status.";
                }
                if (!IsDisposed && AppMessageBox.Show(this, "Rule saved. " + note + "\r\n\r\nOpen Automation to manage the agent?",
                    "Private address", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                    ShowAutomation(showAgent: true);
            }
            catch (Exception ex) { if (!IsDisposed) AppError.Show(ex, this); }
            finally
            {
                _savingNetworkRule = false;
                if (!IsDisposed) UpdateSelectionState();
            }
        }
    }

    internal static class PrivateNetworkRule
    {
        // An enabled network-specific match wins over later rules. Also preserve an
        // explicitly disabled rule on this adapter instead of re-enabling it by duplication.
        internal static AddressRule? Conflict(AutomationConfig config, AdapterObservation adapter, NetworkMatch network)
            => config.Rules.FirstOrDefault(rule => rule.Adapter.Matches(adapter) && rule.Match.IsSpecific &&
                rule.Match.Matches(adapter.Identity) && (rule.Enabled || (rule.Adapter.Id.HasValue && rule.Match.Kind == network.Kind)));

        internal static AddressRule Add(AutomationConfig config, AdapterObservation adapter, NetworkMatch network)
        {
            if (!adapter.Connected || adapter.Kind is not (AdapterKind.WiFi or AdapterKind.Ethernet) ||
                !network.IsSpecific || !network.Matches(adapter.Identity))
                throw new AppException("OpenMAC could not identify this network. Refresh the adapter and try again.");
            if (Conflict(config, adapter, network) is { } conflict)
                throw new AppException($"Review the existing rule “{conflict.Name}” in Automation.");
            var stem = "Private " + (network.Kind == MatchKind.Ssid ? "Wi-Fi" : "Ethernet");
            var name = stem;
            for (var index = 2; config.Rules.Any(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase)); index++)
                name = stem + " " + index;
            var rule = new AddressRule
            {
                Name = name, Adapter = AdapterSpec.Parse(adapter.Id), AdapterLabel = adapter.Name,
                Match = network, Policy = RulePolicy.Stable
            };
            config.Rules.Add(rule);
            return rule;
        }
    }
}
