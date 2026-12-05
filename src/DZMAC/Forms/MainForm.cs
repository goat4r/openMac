using System;
using System.Collections.Generic;
using System.Configuration;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using BrightIdeasSoftware;
using BrightIdeasSoftware.Implementation;
using Dzmac.Core;
using Dzmac.Core.Presets;
using Dzmac.Core.Reporting;
using Dzmac.DTO;
using Dzmac.Properties;

namespace Dzmac.Forms
{
    internal partial class MainForm : Form
    {
        private const string zeroMacValue = "00-00-00-00-00-00";
        private const int performanceRefreshMs = 1000;
        private const int vendorComboBatchSize = 200;
        private const int vendorComboLoadAheadThreshold = 20;
        private readonly ToolTip _connectionDetailsTooltip;
        private readonly VendorList _vm;
        private readonly AdapterAdminService _adminService;
        private readonly TextNetworkReportBuilder _networkReportBuilder;
        private readonly OpenMacReleaseCheck _releaseCheck;
        private static readonly TrafficHistory EmptyTraffic = new TrafficHistory();
        private readonly Dictionary<string, TrafficHistory> _trafficHistories = new Dictionary<string, TrafficHistory>(StringComparer.OrdinalIgnoreCase);
        private TrafficHistory _visibleTraffic = EmptyTraffic;
        private readonly System.Windows.Forms.Timer _loadingProgressTimer;
        private readonly System.Windows.Forms.Timer _performanceTimer;
        private readonly double[] _receivedPaintBuffer = new double[TrafficHistory.Capacity];
        private readonly double[] _sentPaintBuffer = new double[TrafficHistory.Capacity];
        private bool _isRefreshing;
        private bool _isVendorListLoading;
        private bool _isVendorListReady;
        private bool _isVendorComboLoading;
        private bool _isAppendingVendorBatch;
        private bool _isStartupInitialized;
        private bool _locallyAdministered;
        private bool _persistOriginalMacRecord = true;
        private bool _changingAdapterState;
        private bool _reenableOnChange;
        private CancellationTokenSource? _refreshCancellation;
        private CancellationTokenSource? _vendorRefreshCancellation;
        private NetworkConnection? _selected;
        private List<Vendor>? _vendorComboItems;
        private int _vendorComboLoadedCount;
        private TpfFile _presetFile = new TpfFile();
        private List<TpfPreset> _presets => _presetFile.Presets;
        private string? _currentPresetFilePath;
        private readonly Button _applyPresetIpv6Button;
        private readonly Button _applyPresetProxyButton;
        private readonly ToolStripMenuItem _dhcpv6Menu;
        private bool _changingIpSettings;
        private bool _applyingPreset;
        public MainForm(string? startupPresetPath = null) : this(startupPresetPath, TmacSettings.LocalPath)
        {
        }

        internal MainForm(string? startupPresetPath, string preferencesPath)
        {
            _preferencesPath = preferencesPath;
            _releaseCheck = new OpenMacReleaseCheck(preferencesPath + ".release-cache.json");
            _preferences = LoadPreferences(preferencesPath);
            _vm = new VendorList();
            _adminService = new AdapterAdminService();
            _networkReportBuilder = new TextNetworkReportBuilder();
            _connectionDetailsTooltip = new ToolTip();
            InitializeComponent();
            Icon = AppIconProvider.GetIcon();
            ConfigureNotificationArea();
            _presetOpenTimer = new System.Windows.Forms.Timer(components) { Interval = 100 };
            _presetOpenTimer.Tick += PresetOpenTimer_Tick;
            ConfigureV1Surface();
            ConfigureCompactStatus();
            _dhcpv6Menu = new ToolStripMenuItem("DHCPv6") { Enabled = false };
            _dhcpv6Menu.DropDownItems.Add("Release lease...", null, async (_, _) => await ChangeDhcpv6LeaseAsync(renew: false));
            _dhcpv6Menu.DropDownItems.Add("Renew lease...", null, async (_, _) => await ChangeDhcpv6LeaseAsync(renew: true));
            ActionMenu!.DropDownItems.Add(_dhcpv6Menu);
            ConfigureIpContextMenus();
            ConfigureUpdatePreference();
            ConfigureOptionsMenu();
            _loadingPanel!.BringToFront();
            _loadingPanel.Visible = true;
            _loadingProgressTimer = new System.Windows.Forms.Timer { Interval = 60 };
            _loadingProgressTimer.Tick += LoadingProgressTimer_Tick;
            _loadingProgressTimer.Start();
            _performanceTimer = new System.Windows.Forms.Timer { Interval = performanceRefreshMs };
            _performanceTimer.Tick += PerformanceTimer_Tick;

            InfoTabs!.SelectedIndexChanged += InfoTabs_SelectedIndexChanged;
            Shown += MainForm_ShownAsync;
            ConnectionsGrid!.CheckBoxes = true;
            ConnectionsGrid.BooleanCheckStateGetter = row => ((NetworkConnection)row).DisplayChecked;
            ConnectionsGrid.BooleanCheckStatePutter = OnAdapterChecked;
            ConnectionsGrid.GridLines = true;
            ConnectionsGrid.UseAlternatingBackColors = !SystemInformation.HighContrast;
            ConnectionsGrid.AlternateRowBackColor = SystemColors.Window.GetBrightness() < 0.5f ? Color.FromArgb(28, 28, 28) : Color.FromArgb(240, 240, 240);
            ConnectionsGrid.EmptyListMsg = Resources.StatusNoAdaptersLoaded;
            VendorComboBox!.Enabled = false;
            VendorComboBox.DropDown += VendorComboBox_DropDown;
            VendorComboBox.SelectionChangeCommitted += VendorComboBox_SelectionChangeCommitted;
            VendorComboBox.SelectedIndexChanged += VendorComboBox_SelectedIndexChanged;
            VendorComboBox.MouseWheel += VendorComboBox_MouseWheel;
            VendorComboBox.KeyDown += VendorComboBox_KeyDown;
            PersistentAddressCheckBox!.Checked = true;
            _currentPresetFilePath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "default.tpf");
            _presetListBox!.SelectionMode = SelectionMode.MultiExtended;
            _presetListBox.SelectedIndexChanged += (_, __) => BindSelectedPresetDetails();
            _presetListBox.DoubleClick += PresetEditButton_Click;
            _presetListBox.KeyDown += PresetListBox_KeyDown;
            _presetNewButton!.Click += PresetNewButton_Click;
            _presetEditButton!.Click += PresetEditButton_Click;
            _presetDeleteButton!.Click += PresetDeleteButton_Click;
            _presetApplyButton!.Click += PresetApplyButton_Click;
            _applyPresetIpv6Button = new Button { Text = "Apply IPv6...", AutoSize = true, Height = _presetApplyButton.Height, Enabled = false };
            _applyPresetIpv6Button.Click += ApplyPresetIpv6Button_Click;
            PresetButtonFlowPanel!.Controls.Add(_applyPresetIpv6Button);
            _applyPresetProxyButton = new Button { Text = "Apply proxy...", AutoSize = true, Height = _presetApplyButton.Height, Enabled = false };
            _applyPresetProxyButton.Click += (_, _) =>
            {
                if (GetPresetProxy(GetSelectedPreset()) is { Included: true } proxy)
                {
                    EditWindowsProxy(proxy);
                }
            };
            PresetButtonFlowPanel.Controls.Add(_applyPresetProxyButton);
            ConfigureReferencePalette();
            if (!string.IsNullOrWhiteSpace(startupPresetPath) && LoadPresetFileIfExists(startupPresetPath, mustExist: true))
            {
                InfoTabs.SelectedTab = PresetsPage;
            }
            else
            {
                LoadPresetFileIfExists(_currentPresetFilePath);
            }
            BindPreferences();
            UpdateSelectionState();
        }

        internal List<NetworkConnection>? NetworkConnections { get; set; }

        #region EventHandlers

        private void AboutItem_Click(object sender, EventArgs e) => new AboutBox().Show(this);

        private void AssociateItem_Click(object sender, EventArgs e) => OfferPresetAssociation();

        private void OfferPresetAssociation()
        {
            var executablePath = Application.ExecutablePath;
            var approvalResult = MessageBox.Show(
                this,
                Resources.TpfAssociationApprovalMessage,
                Resources.TpfAssociationApproval_Title,
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (approvalResult != DialogResult.Yes)
            {
                return;
            }

            try
            {
                TpfFileAssociationService.AssociateWithCurrentUser(executablePath);
                var message = TpfFileAssociationService.IsAssociatedWith(executablePath)
                    ? "Successfully associated .tpf files with OpenMAC."
                    : "OpenMAC is registered for .tpf files. Select OpenMAC in Windows Default apps to change the current handler.";
                MainStatusBar!.Text = message;
                _ = MessageBox.Show(this, message, Resources.Success_Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MainStatusBar!.Text = "Failed to associate .tpf files.";
                _ = MessageBox.Show(ex.Message, Resources.Failure_Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void AutoStartCheckBox_CheckedChanged(object sender, EventArgs e) => _reenableOnChange = AutoStartCheckBox!.Checked;

        private async void ChangeMacButton_Click(object sender, EventArgs e)
        {
            if (_selected is null)
            {
                return;
            }

            var targetMac = macTextBox!.Text.Replace("-", string.Empty).Replace(":", string.Empty);

            // Ignore default value to prevend accidents
            if (targetMac.Equals(zeroMacValue))
            {
                return;
            }

            if (!MacAddress.IsValidMac(targetMac))
            {
                _ = MessageBox.Show(Resources.MacAddressInvalid, Resources.MacAddressChange_Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var target = new MacAddress(targetMac);
            var progress = new Progress<string>(status => MainStatusBar!.Text = status);
            ChangeMacButton!.Enabled = false;
            RestoreMacButton!.Enabled = false;
            MainStatusBar!.Text = $"Applying MAC address for {_selected.Name}...";
            await Task.Yield();

            try
            {
                var updateResult = await Task.Run(() => MacRotationService.TryRotateMac(_selected.Adapter, target, _persistOriginalMacRecord, progress, allowCompatiblePrefixRetry: ZeroTwoCheckBox!.Checked));
                if (updateResult.Success)
                {
                    var successMessage = updateResult.Message == "OK"
                        ? Resources.MacAddressUpdateSuccess
                        : $"{Resources.MacAddressUpdateSuccess}{Environment.NewLine}{Environment.NewLine}{updateResult.Message}";
                    _ = MessageBox.Show(successMessage, Resources.MacAddressChange_Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    _ = RefreshConnectionsBackground();
                }
                else
                {
                    _ = MessageBox.Show(updateResult.Message, Resources.MacAddressChange_Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            catch (Exception ex)
            {
                MainStatusBar!.Text = Resources.Failure_Title;
                _ = MessageBox.Show(ex.Message, Resources.MacAddressChange_Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                UpdateSelectionState();
            }
        }

        private async void CheckUpdateItem_Click(object sender, EventArgs e) => await CheckForReleaseAsync(manual: true);

        private async Task CheckForReleaseAsync(bool manual)
        {
            const string title = "OpenMAC updates";
            if (!CheckUpdateItem!.Enabled || IsDisposed)
            {
                return;
            }

            var feed = OpenMacProject.LatestReleaseApi(OpenMacProject.Repository);
            CheckUpdateItem.Enabled = false;
            var installed = OpenMacReleaseCheck.InstalledVersion;
            try
            {
                var result = await _releaseCheck.CheckAsync(feed, installed, revalidate: !manual);
                if (IsDisposed || (!manual && !_preferences.AutomaticUpdatesEnabled))
                {
                    return;
                }

                SaveNextUpdateCheck(DateTime.Now);
                if (result.Update is { } update)
                {
                    var action = update.Setup is null ? "Open the release page?" : "Open the setup download in your browser?";
                    if (MessageBox.Show(this, $"OpenMAC {update.Version} is available. {action}", title,
                        MessageBoxButtons.YesNo, MessageBoxIcon.Information, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                    {
                        VisitUrl((update.Setup ?? update.Page).AbsoluteUri);
                    }
                }
                else if (manual)
                {
                    var message = result.ReleaseAvailable
                        ? $"OpenMAC {installed} is up to date."
                        : "No public OpenMAC release is available from the configured update feed. Check the project's release page or try again later.";
                    MessageBox.Show(this, message, title, MessageBoxButtons.OK,
                        result.ReleaseAvailable ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
                }
            }
            catch (Exception ex) when (ex is System.Net.Http.HttpRequestException || ex is System.IO.InvalidDataException
                || ex is OperationCanceledException)
            {
                if (manual && !IsDisposed)
                {
                    var message = ex is System.IO.InvalidDataException
                        ? ex.Message
                        : "OpenMAC couldn't check for updates. Check your internet connection and try again.";
                    MessageBox.Show(this, message, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            finally
            {
                if (!IsDisposed)
                {
                    CheckUpdateItem.Enabled = true;
                }
            }
        }

        private void CliParamsHelpItem_Click(object sender, EventArgs e) => new CommandLineParametersHelpForm().Show(this);

        private void ConnectionsGrid_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_isRefreshing)
            {
                return;
            }

            if (ConnectionsGrid?.SelectedItem is not null)
            {
                // The event is triggered twice:
                // First one is a reset event where index is 0xffffff (-1),
                // and the second is the actual value.
                if (ConnectionsGrid.SelectedItem.Index != -1)
                {
                    var row = ConnectionsGrid.SelectedItem.RowObject as NetworkConnection;
                    _selected = row;
                    BindSelection();
                }
            }
            else
            {
                _selected = null;
                BindSelection();
            }
        }

        private void DeleteItem_Click(object sender, EventArgs e)
        {
            if (_selected is null)
            {
                return;
            }

            var selectedAdapterName = _selected.Name;
            Diagnostics.Info("adapter_registry_delete_requested", ("adapter", selectedAdapterName));
            var confirmResult = MessageBox.Show(
                $"Are you sure you want to delete '{selectedAdapterName}' from the registry?\n\nThis can make Windows reinstall the adapter after a reboot or hardware re-scan.",
                Resources.ConfirmRegistryDelete_Title,
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);

            if (confirmResult != DialogResult.Yes)
            {
                MainStatusBar!.Text = $"Registry delete canceled for {selectedAdapterName}.";
                Diagnostics.Info("adapter_registry_delete_cancelled", ("adapter", selectedAdapterName));
                return;
            }

            MainStatusBar!.Text = $"Deleting {selectedAdapterName} from registry...";
            var result = _adminService.DeleteAdapterFromRegistry(_selected.Adapter);
            if (result.IsSuccess)
            {
                MainStatusBar!.Text = $"Deleted {selectedAdapterName} from registry.";
                Diagnostics.Info("adapter_registry_delete_succeeded", ("adapter", selectedAdapterName));
                _ = MessageBox.Show(Resources.AdapterRegistryDeleteSuccess, Resources.DeleteAdapter_Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                _ = RefreshConnectionsBackground();
                return;
            }

            MainStatusBar.Text = $"Failed to delete {selectedAdapterName} from registry.";
            Diagnostics.Warning("adapter_registry_delete_failed", result.Message, ("adapter", selectedAdapterName), ("operationCode", result.Code.ToString()));
            _ = MessageBox.Show(
                $"Failed to delete network adapter from registry.\n\n{result.Message}",
                Resources.DeleteAdapterFailed_Title,
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }

        private void Dhcp4EnabledItem_Click(object sender, EventArgs e)
        {
            if (_selected is null)
            {
                return;
            }

            if (DhcpEnabledItem!.Checked)
            {
                if (_adminService.SetDhcpEnabled(_selected.Adapter, false).IsSuccess)
                {
                    DhcpEnabledItem!.Checked = false;
                }
            }
            else
            {
                if (_adminService.SetDhcpEnabled(_selected.Adapter, true).IsSuccess)
                {
                    DhcpEnabledItem.Checked = true;
                }
            }

            _ = RefreshConnectionsBackground();
        }

        private async void DhcpReleaseIpItem_Click(object sender, EventArgs e)
        {
            if (_selected is null)
            {
                return;
            }

            var selectedDetail = _selected;
            await RunDhcpActionAsync(
                selectedDetail,
                actionName: "release IP",
                inProgressText: "Releasing the IP for",
                successText: "Released the IP for",
                failureText: "Failed to release the IP for",
                action: () => _adminService.ReleaseDhcpLease(selectedDetail.Adapter));
        }

        private async void DhcpRenewIpItem_Click(object sender, EventArgs e)
        {
            if (_selected is null)
            {
                return;
            }

            var selectedDetail = _selected;
            await RunDhcpActionAsync(
                selectedDetail,
                actionName: "renew IP",
                inProgressText: "Renewing the IP for",
                successText: "Renewed the IP for",
                failureText: "Failed to renew the IP for",
                action: () => _adminService.RenewDhcpLease(selectedDetail.Adapter));
        }

        private void ExitItem_Click(object sender, EventArgs e) => Close();

        private void ConfigureNotificationArea()
        {
            components ??= new System.ComponentModel.Container();
            var trayCommands = new ToolStripItem[]
            {
                new ToolStripSeparator(),
                new ToolStripMenuItem("Check For Software &Updates", null, CheckUpdateItem_Click),
                new ToolStripSeparator(),
                new ToolStripMenuItem("OpenMAC &Issues", null, ProjectIssuesItem_Click),
                new ToolStripMenuItem("OpenMAC &Website", null, ProjectWebsiteItem_Click),
                new ToolStripSeparator(),
                new ToolStripMenuItem("&Help Topics", null, HelpTopicsItem_Click),
                new ToolStripMenuItem("&About OpenMAC", null, AboutItem_Click),
                new ToolStripSeparator(),
            };
            _notificationArea = new NotificationArea(this, _preferences.ShowTrayIcon, _preferences.AnimateTrayIcon, trayCommands);
            components.Add(_notificationArea);

            _showTrayIconItem = new ToolStripMenuItem("System Tray &Icon")
            {
                CheckOnClick = true
            };
            _showTrayIconItem.CheckedChanged += (_, _) =>
            {
                SavePreferencesFromMenu();
                _notificationArea.SetShowIcon(_showTrayIconItem.Checked);
            };

            _animateTrayIconItem = new ToolStripMenuItem("System Tray &Animation")
            {
                CheckOnClick = true
            };
            _animateTrayIconItem.CheckedChanged += (_, _) =>
            {
                SavePreferencesFromMenu();
                _notificationArea.SetAnimateIcon(_animateTrayIconItem.Checked);
            };
        }

        private void ConfigureUpdatePreference()
        {
            _automaticUpdateTimer = new System.Windows.Forms.Timer(components) { Interval = 10_000 };
            _automaticUpdateTimer.Tick += AutomaticUpdateTimer_Tick;
            _automaticUpdatesItem = new ToolStripMenuItem("Automatic &Updates Enabled")
            {
                CheckOnClick = true,
            };
            _automaticUpdatesItem.CheckedChanged += (_, _) =>
            {
                if (!_bindingPreferences)
                {
                    SavePreferencesFromMenu();
                    ResetAutomaticUpdateTimer();
                }
            };
        }

        private void EditWindowsProxy(TpfProxySettings? preset = null)
        {
            try
            {
                using var dialog = new WindowsProxyDialog(WindowsProxySettings.Read(), WindowsProxySettings.IsManaged(), preset);
                dialog.ShowDialog(this);
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is UnauthorizedAccessException
                || ex is System.Security.SecurityException)
            {
                MessageBox.Show(this, ex.Message, "Windows proxy", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void ExportPresetItem_Click(object sender, EventArgs e)
        {
            if (_presets.Count == 0)
            {
                MessageBox.Show("There are no presets to export.", Resources.Information_Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using var picker = new PresetSelectionDialog("Export Presets", _presets);
            if (picker.ShowDialog(this) != DialogResult.OK || picker.SelectedIndices.Count == 0)
            {
                return;
            }

            using var saveDialog = new SaveFileDialog
            {
                Filter = "TPF Preset Files (*.tpf)|*.tpf|All Files (*.*)|*.*",
                DefaultExt = "tpf",
                AddExtension = true,
                FileName = System.IO.Path.GetFileName(_currentPresetFilePath)
            };

            if (saveDialog.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }

            var exportFile = new TpfFile();
            foreach (var selectedIndex in picker.SelectedIndices)
            {
                exportFile.Presets.Add(ClonePreset(_presets[selectedIndex]));
            }

            try
            {
                if (!ConfirmPresetSave(exportFile, "Export Presets"))
                {
                    return;
                }

                TpfSerializer.Save(saveDialog.FileName, exportFile);
                MainStatusBar!.Text = $"Exported {exportFile.Presets.Count} preset(s) to {saveDialog.FileName}.";
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Export Presets", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void ExportReportItem_Click(object sender, EventArgs e)
        {
            if (NetworkConnections is null || NetworkConnections.Count == 0)
            {
                _ = MessageBox.Show(Resources.NoAdaptersToExport, Resources.ExportTextReport_Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using var dialog = new SaveFileDialog();
            dialog.Title = "Save Text Report As";
            dialog.Filter = "Text File (*.txt)|*.txt";
            dialog.DefaultExt = "txt";

            if (dialog.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }

            try
            {
                var report = BuildTextReport();
                TextNetworkReportBuilder.WriteFile(dialog.FileName, report);
                MainStatusBar!.Text = $"Report exported: {dialog.FileName}";
            }
            catch (Exception ex)
            {
                MainStatusBar!.Text = Resources.ExportFailed;
                _ = MessageBox.Show(ex.Message, Resources.ExportTextReport_Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (string.Equals(System.IO.Path.GetExtension(dialog.FileName), ".txt", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    using var viewer = Process.Start(new ProcessStartInfo(dialog.FileName) { UseShellExecute = true, Verb = "open" });
                }
                catch (System.ComponentModel.Win32Exception ex)
                {
                    MainStatusBar!.Text = $"Report saved. The text viewer could not open it. {ex.Message}";
                }
            }
        }

        // TMAC's Blog and Website slots now open the project's GitHub issues and repository pages.
        private void ProjectIssuesItem_Click(object sender, EventArgs e) => VisitUrl(OpenMacProject.IssuesPage(OpenMacProject.Repository).AbsoluteUri);

        private void ProjectWebsiteItem_Click(object sender, EventArgs e) => VisitUrl(OpenMacProject.HomePage(OpenMacProject.Repository).AbsoluteUri);

        private void HelpTopicsItem_Click(object sender, EventArgs e)
        {
            var help = System.IO.Path.Combine(AppContext.BaseDirectory, "help.html");
            VisitUrl(System.IO.File.Exists(help) ? help : OpenMacProject.HomePage(OpenMacProject.Repository).AbsoluteUri);
        }

        private void ImportPresetItem_Click(object sender, EventArgs e)
        {
            using var openDialog = new OpenFileDialog
            {
                Filter = "Preset files (*.tpf;*.cpf)|*.tpf;*.cpf|TPF preset files (*.tpf)|*.tpf|Legacy CPF presets (*.cpf)|*.cpf|All files (*.*)|*.*",
                DefaultExt = "tpf",
                CheckFileExists = true
            };

            if (openDialog.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }

            bool legacyFile;
            TpfFile imported;
            try
            {
                imported = LegacyCpfImporter.LoadForImport(openDialog.FileName, out legacyFile);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Import Preset", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (imported.Presets.Count == 0)
            {
                MessageBox.Show("The selected file does not contain importable presets.", "Import Preset", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var importTitle = legacyFile ? "Import Legacy Network Settings" : "Import Presets";
            using var picker = new PresetSelectionDialog(importTitle, imported.Presets);
            if (picker.ShowDialog(this) != DialogResult.OK || picker.SelectedIndices.Count == 0)
            {
                return;
            }

            var firstImportedIndex = _presets.Count;
            var importedCount = 0;
            var duplicatePresetNames = new List<string>();
            foreach (var selectedIndex in picker.SelectedIndices)
            {
                var importedPreset = imported.Presets[selectedIndex];
                if (IsDuplicatePresetName(importedPreset.Name))
                {
                    duplicatePresetNames.Add(importedPreset.Name);
                    continue;
                }

                _presets.Add(ClonePreset(importedPreset));
                importedCount++;
            }

            if (duplicatePresetNames.Count > 0)
            {
                var duplicateList = string.Join(Environment.NewLine, duplicatePresetNames.Distinct(StringComparer.OrdinalIgnoreCase).Select(name => $"- {name}"));
                MessageBox.Show(
                    $"Cannot import presets with duplicate names:{Environment.NewLine}{duplicateList}",
                    "Import Preset",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }

            if (importedCount == 0)
            {
                MainStatusBar!.Text = "No presets were imported due to duplicate names.";
                return;
            }

            BindPresetList();
            _presetListBox!.SelectedIndex = firstImportedIndex;
            MainStatusBar!.Text = $"Imported {importedCount} preset(s) from {openDialog.FileName}.";
        }

        private void MainForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing && (_changingIpSettings || _applyingPreset))
            {
                e.Cancel = true;
                return;
            }

            _refreshCancellation?.Cancel();
            _refreshCancellation?.Dispose();
            _vendorRefreshCancellation?.Cancel();
            _vendorRefreshCancellation?.Dispose();
            _performanceTimer.Stop();
            _performanceTimer.Dispose();
            _loadingProgressTimer?.Stop();
            _loadingProgressTimer?.Dispose();
            _selected?.Dispose();
            DisposeConnections(NetworkConnections);
            _connectionDetailsTooltip?.Dispose();
            _vm?.Dispose();
        }

        private void MainForm_LoadAsync(object sender, EventArgs e)
        {
            ShowAllAdaptersItem!.Checked = Settings.Default.ShowAllAdapters;
        }

        private void MainForm_ShownAsync(object sender, EventArgs e)
        {
            if (_isStartupInitialized)
            {
                return;
            }

            _isStartupInitialized = true;
            Application.Idle += MainForm_InitializeStartupOnIdleAsync;
        }

        private async void MainForm_InitializeStartupOnIdleAsync(object sender, EventArgs e)
        {
            Application.Idle -= MainForm_InitializeStartupOnIdleAsync;
            await InitializeStartupAsync();
        }

        private async Task InitializeStartupAsync()
        {
            try
            {
                // Like TMAC's main window, record missing original addresses before the connections are shown.
                _ = await Task.Run(() => NetworkAdapterFactory.RecordMissingOriginalAddresses());
                var refreshTask = RefreshConnectionsBackground(clearListWhileLoading: true);
                _ = LoadVendorsInBackground();
                ResetAutomaticUpdateTimer();
                if (_preferences.CheckFileAssociation && !TpfFileAssociationService.IsAssociatedWith(Application.ExecutablePath))
                {
                    OfferPresetAssociation();
                }
                await refreshTask;
            }
            catch (Exception ex)
            {
                if (!IsDisposed)
                {
                    MainStatusBar!.Text = Resources.StartupFailed;
                    _ = MessageBox.Show(ex.Message, Resources.InitializationError_Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        private async Task RunDhcpActionAsync(NetworkConnection selectedDetail, string actionName, string inProgressText, string successText, string failureText, Func<AdapterAdminResult> action)
        {
            var selectedAdapterName = selectedDetail.Name;
            MainStatusBar!.Text = $"{inProgressText} {selectedAdapterName}...";

            var operationResult = await Task.Run(() => action());
            var operationMessage = operationResult.Message;

            if (operationResult.IsSuccess)
            {
                MainStatusBar.Text = $"{successText} {selectedAdapterName}.";
                MessageBox.Show(operationMessage, Resources.Success_Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            MainStatusBar.Text = $"{failureText} {selectedAdapterName}.";
            var failureDetail = $"{operationMessage} (Code: {operationResult.Code})";
            MessageBox.Show(failureDetail, Resources.Failure_Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            Diagnostics.Warning("dhcp_action_failed", $"Could not {actionName} for '{selectedAdapterName}'. {operationMessage}", ("operationCode", operationResult.Code.ToString()));
        }

        private void MainForm_Resize(object sender, EventArgs e) => SizeConnectionColumns();

        private void SizeConnectionColumns()
        {
            if (ConnectionsGrid is null)
            {
                return;
            }

            var scale = DeviceDpi / 96.0;
            foreach (OLVColumn column in ConnectionsGrid.Columns)
            {
                var width = column.AspectName switch
                {
                    nameof(NetworkConnection.ConnectionName) => 197,
                    nameof(NetworkConnection.Changed) => 63,
                    nameof(NetworkConnection.MacAddress) => 116,
                    nameof(NetworkConnection.LinkStatus) => 130,
                    nameof(NetworkConnection.Speed) => 62,
                    _ => column.Width,
                };
                column.Width = (int)Math.Round(width * scale);
                column.TextAlign = column.AspectName == nameof(NetworkConnection.ConnectionName) ? HorizontalAlignment.Left : HorizontalAlignment.Center;
            }
        }

        private void LoadingProgressTimer_Tick(object sender, EventArgs e)
        {
            if (_loadingProgressBar is null || IsDisposed)
            {
                return;
            }

            var nextValue = _loadingProgressBar.Value + 3;
            _loadingProgressBar.Value = nextValue > _loadingProgressBar.Maximum ? _loadingProgressBar.Minimum : nextValue;
        }

        private void NetworkConnectionsItem_Click(object sender, EventArgs e) => OpenNetworkConnections();

        private void SetConnectionDetailValue(Control? field, string? value)
        {
            if (field is null)
            {
                return;
            }
            var displayValue = string.IsNullOrWhiteSpace(value) ? "..." : value;
            field.Text = displayValue;
            _connectionDetailsTooltip.SetToolTip(field, displayValue == "..." ? string.Empty : displayValue);
        }

        private void InfoTabs_SelectedIndexChanged(object sender, EventArgs e) => ShowSelectedTraffic();

        private void OpenPresetItem_Click(object sender, EventArgs e)
        {
            using var openDialog = new OpenFileDialog
            {
                Filter = "Preset files (*.tpf;*.cpf)|*.tpf;*.cpf|TPF preset files (*.tpf)|*.tpf|Legacy CPF presets (*.cpf)|*.cpf|All files (*.*)|*.*",
                DefaultExt = "tpf",
                CheckFileExists = true
            };

            if (openDialog.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }

            var path = openDialog.FileName;
            if (string.Equals(System.IO.Path.GetExtension(path), ".cpf", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    using var preview = new LegacyCpfPreview(path, LegacyCpfReader.Load(path));
                    preview.ShowDialog(this);
                }
                catch (Exception ex) when (ex is System.IO.IOException || ex is System.IO.InvalidDataException || ex is UnauthorizedAccessException)
                {
                    MessageBox.Show(this, ex.Message, "Open Legacy Preset", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }

                return;
            }

            LoadPresetFileIfExists(path, mustExist: true);
        }

        private void PersistentAddressCheckBox_CheckedChanged(object sender, EventArgs e) => _persistOriginalMacRecord = PersistentAddressCheckBox?.Checked ?? false;

        private void RandomMacButton_Click(object sender, EventArgs e)
        {
            if (_selected is null)
            {
                return;
            }

            if (!_isVendorListReady)
            {
                _ = MessageBox.Show(Resources.VendorListStillLoading, Resources.VendorListLoading_Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            Vendor randomVendor;
            try
            {
                randomVendor = _vm.GetRandom();
            }
            catch (DzmacException ex)
            {
                _ = MessageBox.Show(ex.Message, Resources.VendorListUnavailable_Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var randomMac = _selected.GetRandom(randomVendor.Oui);

            var matchedVendor = _vm.FindByMac(randomMac, _locallyAdministered);
            var vendorDisplayName = matchedVendor?.VendorName ?? randomVendor.VendorName;
            VendorComboBox!.SelectedItem = null;
            VendorComboBox.Text = vendorDisplayName;

            if (_locallyAdministered)
            {
                randomMac = randomMac.AsLocallyAdministered();
            }

            macTextBox!.Text = randomMac.ToString(MacAddress.MacDelimiter.Colon);
        }

        private async void RefreshItem_Click(object sender, EventArgs e) => await RefreshConnectionsBackground();

        private async void VendorComboBox_DropDown(object sender, EventArgs e) => await EnsureVendorComboDataSourceAsync();

        private void VendorComboBox_SelectionChangeCommitted(object sender, EventArgs e)
        {
            if (VendorComboBox!.SelectedItem is not Vendor selectedVendor)
            {
                return;
            }

            var selectedVendorName = selectedVendor.VendorName;
            BeginInvoke(new Action(() => {
                if (IsDisposed)
                {
                    return;
                }

                ResetVendorComboData(selectedVendorName);
            }));
        }

        private async void VendorComboBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Down || e.KeyCode == Keys.PageDown || e.KeyCode == Keys.End)
            {
                await TryLoadNextVendorBatchIfNeededAsync();
            }
        }

        private async void VendorComboBox_MouseWheel(object sender, MouseEventArgs e) => await TryLoadNextVendorBatchIfNeededAsync();

        private async void VendorComboBox_SelectedIndexChanged(object sender, EventArgs e) => await TryLoadNextVendorBatchIfNeededAsync();

        private async void RestoreMacButton_Click(object sender, EventArgs e)
        {
            if (_selected is null)
            {
                return;
            }

            var selected = _selected;
            if (!selected.Adapter.Changed)
            {
                return;
            }

            ChangeMacButton!.Enabled = false;
            RestoreMacButton!.Enabled = false;
            MainStatusBar!.Text = $"Restoring original MAC address for {selected.Name}...";
            await Task.Yield();

            try
            {
                var removedOverride = selected.Adapter.ActiveMacAddress;
                var resetResult = await Task.Run(() => _adminService.ResetRegistryMac(selected.Adapter));
                if (resetResult.IsSuccess)
                {
                    if (_reenableOnChange)
                    {
                        _ = await Task.Run(() => _adminService.SetAdapterEnabled(selected.Adapter, false));
                        _ = await Task.Run(() => _adminService.SetAdapterEnabled(selected.Adapter, true));
                    }

                    // Report what the connection actually uses, not what the registry write or restart call returned.
                    MainStatusBar.Text = $"Checking the MAC address of {selected.Name}...";
                    var (outcome, liveAddress) = await Task.Run(() =>
                        LinkAddressVerification.WaitForRestore(removedOverride, selected.Adapter.GetLiveLinkAddress));
                    switch (outcome)
                    {
                        case RestoreOutcome.Restored:
                            MainStatusBar.Text = $"Restored original MAC address for {selected.Name}.";
                            _ = MessageBox.Show(Resources.MacAddressRestoreSuccess, Resources.MacAddressRestore_Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                            break;
                        case RestoreOutcome.StillChanged:
                            MainStatusBar.Text = $"{selected.Name} is still using {liveAddress!.ToString(MacAddress.MacDelimiter.Dash)}.";
                            _ = MessageBox.Show(string.Format(Resources.MacAddressRestoreNotApplied, selected.Name, liveAddress.ToString(MacAddress.MacDelimiter.Dash)),
                                Resources.MacAddressRestore_Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            break;
                        default:
                            MainStatusBar.Text = $"Removed the MAC address override for {selected.Name}.";
                            _ = MessageBox.Show(string.Format(Resources.MacAddressRestoreUnconfirmed, selected.Name),
                                Resources.MacAddressRestore_Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                            break;
                    }

                    _ = RefreshConnectionsBackground();
                }
                else
                {
                    MainStatusBar.Text = $"Failed to restore original MAC address for {selected.Name}.";
                    _ = MessageBox.Show(Resources.MacAddressRestoreFailed, Resources.MacAddressRestore_Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            catch (Exception ex)
            {
                MainStatusBar!.Text = Resources.Failure_Title;
                _ = MessageBox.Show(ex.Message, Resources.MacAddressRestore_Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                UpdateSelectionState();
            }
        }

        private void SavePresetAsItem_Click(object sender, EventArgs e)
        {
            using var saveDialog = new SaveFileDialog
            {
                Filter = "TPF Preset Files (*.tpf)|*.tpf|All Files (*.*)|*.*",
                DefaultExt = "tpf",
                AddExtension = true,
                FileName = System.IO.Path.GetFileName(_currentPresetFilePath)
            };

            if (saveDialog.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }

            SavePresetsToCurrentPath(saveDialog.FileName);
        }

        private void SavePresetItem_Click(object sender, EventArgs e) => SavePresetsToCurrentPath();

        private void ShowSpeedInKBytesPerSecItem_CheckedChanged(object sender, EventArgs e) => SavePreferencesFromMenu();

        private async void ShowAllAdaptersItem_CheckedChanged(object sender, EventArgs e)
        {
            if (!_isStartupInitialized)
            {
                return;
            }

            Settings.Default.ShowAllAdapters = ShowAllAdaptersItem!.Checked;
            Settings.Default.Save();
            await RefreshConnectionsBackground();
        }

        private async void ToggleAdapterEnabledItem_Click(object sender, EventArgs e)
        {
            if (ConnectionsGrid?.SelectedObject is not NetworkConnection selectedConnection)
            {
                return;
            }

            await ToggleAdapterEnabledAsync(selectedConnection);
        }

        private async void UpdateOuiItem_ClickAsync(object sender, EventArgs e)
        {
            var result = MessageBox.Show(Resources.OuiDownloadConfirmMessage, Resources.UpdateOui_Title, MessageBoxButtons.YesNo);

            if (result != DialogResult.Yes)
            {
                return;
            }

            MainStatusBar!.Text = Resources.StatusDownloadingOui;
            _vendorRefreshCancellation?.Cancel();
            _vendorRefreshCancellation?.Dispose();
            _vendorRefreshCancellation = new CancellationTokenSource();

            try
            {
                var changed = await _vm.RefreshAsync(_vendorRefreshCancellation.Token);
                _ = MessageBox.Show(changed ? Resources.VendorListUpdated : Resources.VendorListAlreadyCurrent,
                    Resources.UpdateOui_Title, MessageBoxButtons.OK);
                if (changed)
                {
                    ResetVendorComboData();
                    await RefreshConnectionsBackground();
                }
                MainStatusBar.Text = Resources.StatusReady;
            }
            catch (OperationCanceledException)
            {
                MainStatusBar.Text = Resources.StatusVendorListUpdateCancelled;
            }
            catch (Exception ex)
            {
                MainStatusBar.Text = Resources.StatusVendorListUpdateFailed;
                _ = MessageBox.Show(ex.Message, Resources.UpdateOui_Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void WikiLink_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
        {
            WikiLink!.LinkVisited = true;
            VisitUrl("https://github.com/DeltaZulu-OU/dzmac/wiki/Help#why-does-setting-the-first-octet-to-02-help-with-some-wi-fi-mac-changes");
        }

        private void ZeroTwoCheckBox_CheckedChanged(object sender, EventArgs e) => _locallyAdministered = ZeroTwoCheckBox!.Checked;
        #endregion EventHandlers

        #region Private Methods

        private static void DisposeConnections(List<NetworkConnection>? connections)
        {
            if (connections is null)
            {
                return;
            }

            foreach (var networkConnection in connections)
            {
                networkConnection.Dispose();
            }
        }

        private static void DisposeConnections(List<NetworkConnection>? connections, ISet<NetworkConnection> excludedConnections)
        {
            if (connections is null)
            {
                return;
            }

            foreach (var networkConnection in connections)
            {
                if (excludedConnections is not null && excludedConnections.Contains(networkConnection))
                {
                    continue;
                }

                networkConnection.Dispose();
            }
        }

        /// <summary>
        ///     A placeholder method for events not implemented.
        /// </summary>
        private static void NotImplemented() => _ = MessageBox.Show(Resources.NotImplemented, Resources.Information_Title, MessageBoxButtons.OK, MessageBoxIcon.Information);

        private static void OpenNetworkConnections()
        {
            try
            {
                _ = Process.Start(new ProcessStartInfo
                {
                    FileName = "ncpa.cpl",
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                _ = MessageBox.Show($"Unable to open Network Connections.{Environment.NewLine}{Environment.NewLine}{ex.Message}", Resources.NetworkConnections_Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private static void PopulateSingleValueRows(ListView? listView, IEnumerable<string> values, string fallback)
        {
            if (listView is null)
            {
                return;
            }

            listView.BeginUpdate();
            listView.Items.Clear();

            foreach (var value in values)
            {
                listView.Items.Add(new ListViewItem(value));
            }

            if (listView.Items.Count == 0)
            {
                listView.Items.Add(new ListViewItem(fallback));
            }

            IpListViewLayout.FitColumns(listView);
            listView.EndUpdate();
        }

        private static void VisitUrl(string url)
        {
            try
            {
                _ = Process.Start(url);
            }
            catch
            {
                // ignore
            }
        }

        private void BindIpAddressDetails()
        {
            if (Ipv4AddressListView is null)
            {
                return;
            }

            PopulateIpv4AddressRows(_selected?.Ipv4Addresses ?? Array.Empty<AdapterIpv4Address>());
            PopulateSingleValueRows(Ipv4GatewayListView, _selected?.Ipv4Gateways ?? Array.Empty<string>(), Resources.FallbackNoIpv4Gateway);
            PopulateSingleValueRows(Ipv4DnsListView, _selected?.Ipv4DnsServers ?? Array.Empty<string>(), Resources.FallbackNoIpv4DnsServer);

            PopulateIpv6AddressRows(_selected?.Ipv6Addresses ?? Array.Empty<AdapterIpv6Address>());
            PopulateSingleValueRows(Ipv6GatewayListView, _selected?.Ipv6Gateways ?? Array.Empty<string>(), Resources.FallbackNoIpv6Gateway);
            PopulateSingleValueRows(Ipv6DnsListView, _selected?.Ipv6DnsServers ?? Array.Empty<string>(), Resources.FallbackNoIpv6DnsServer);
        }

        private void BindSelection()
        {
            var hasSelection = _selected is not null;
            if (!hasSelection)
            {
                SetConnectionDetailValue(ConnectionValueTextbox, null);
                SetConnectionDetailValue(DeviceValueTextbox, null);
                SetConnectionDetailValue(HardwareIdValueTextbox, null);
                SetConnectionDetailValue(ConfigIdValueTextbox, null);
                SetConnectionDetailValue(Ipv4ValueTextbox, null);
                SetConnectionDetailValue(Ipv6ValueTextbox, null);
                SetConnectionDetailValue(OriginalMacValueTextbox, null);
                SetConnectionDetailValue(OriginalMacVendorTextbox, null);
                SetConnectionDetailValue(ActiveMacValueTextbox, null);
                SetConnectionDetailValue(ActiveMacVendorTextbox, null);
                DhcpEnabledItem!.Checked = false;
                BindIpAddressDetails();
                ShowSelectedTraffic();
                UpdateSelectionState();
                return;
            }

            var selected = _selected!;
            SetConnectionDetailValue(ConnectionValueTextbox, selected.Name);
            SetConnectionDetailValue(DeviceValueTextbox, selected.Device);
            SetConnectionDetailValue(HardwareIdValueTextbox, ReportNetworkSettings.ReadHardwareId(selected.HardwareId));
            SetConnectionDetailValue(ConfigIdValueTextbox, selected.ConfigId.ToUpperInvariant());
            SetConnectionDetailValue(Ipv4ValueTextbox, selected.IPv4Status);
            SetConnectionDetailValue(Ipv6ValueTextbox, selected.IPv6Status);

            SetConnectionDetailValue(OriginalMacValueTextbox, selected.OriginalMac);
            SetConnectionDetailValue(OriginalMacVendorTextbox, selected.OriginalVendorDetails ?? "Unknown Vendor");
            SetConnectionDetailValue(ActiveMacValueTextbox, selected.DisplayMac);
            SetConnectionDetailValue(ActiveMacVendorTextbox, selected.ActiveVendorDetails ?? "Unknown Vendor");
            DhcpEnabledItem!.Checked = selected.IsDhcpEnabled;
            BindIpAddressDetails();
            ShowSelectedTraffic();
            UpdateSelectionState();
        }

        private void ConfigureCompactStatus()
        {
            MainStatusBar!.Visible = false;
            var status = new ToolStripLabel
            {
                Alignment = ToolStripItemAlignment.Right,
                AccessibleName = "OpenMAC status",
                AutoSize = false,
                Size = new Size(365, 19),
                TextAlign = ContentAlignment.MiddleRight,
            };
            Toolbar!.ShowItemToolTips = true;
            Toolbar.AutoSize = false;
            Toolbar.Height = Math.Max(Toolbar.Font.Height + 6, status.Height + 2);
            Toolbar.Items.Add(status);
            MainStatusBar.TextChanged += (_, _) =>
            {
                var text = MainStatusBar.Text;
                status.Text = text == "Ready" ? string.Empty : text;
                status.ToolTipText = text;
            };
        }

        private void ConfigureV1Surface()
        {
            // Keep v1 UI surface aligned with implemented feature set.
            ExportReportItem!.Visible = true;
            toolStripSeparator1!.Visible = true;
            OpenPresetItem!.Visible = true;
            SavePresetItem!.Visible = true;
            SavePresetAsItem!.Visible = true;
            toolStripSeparator2!.Visible = true;
            ImportPresetItem!.Visible = true;
            ExportPresetItem!.Visible = true;
            AssociateItem!.Visible = true;
            toolStripSeparator7!.Visible = false;
            CliParamsHelpItem!.Visible = true;
            toolStripSeparator6!.Visible = true;
            CheckUpdateItem!.Visible = true;

            PersistentAddressCheckBox!.Visible = true;
        }

        private void PresetNewButton_Click(object sender, EventArgs e)
        {
            var draft = new TpfPreset
            {
                Name = string.Empty,
                MacMode = TpfMacMode.Excluded,
                CustomMac = string.Empty,
                Ipv4 = null
            };
            using var dialog = new PresetEditorDialog("Create New Preset", draft, startBlank: true);
            if (dialog.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }

            if (IsDuplicatePresetName(dialog.Preset.Name))
            {
                MessageBox.Show(
                    $"A preset named '{dialog.Preset.Name}' already exists. Please choose a different name.",
                    "Create New Preset",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            _presets.Add(dialog.Preset);
            BindPresetList();
            _presetListBox!.SelectedIndex = _presets.Count - 1;
        }

        private void PresetEditButton_Click(object sender, EventArgs e)
        {
            var selectedIndex = _presetListBox!.SelectedIndex;
            var selected = GetSelectedPreset();
            if (selected is null)
            {
                return;
            }

            using var dialog = new PresetEditorDialog("Edit Preset", selected);
            if (dialog.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }

            if (IsDuplicatePresetName(dialog.Preset.Name, selectedIndex))
            {
                MessageBox.Show(
                    $"A preset named '{dialog.Preset.Name}' already exists. Please choose a different name.",
                    "Edit Preset",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            _presets[selectedIndex] = dialog.Preset;
            BindPresetList();
            _presetListBox.SelectedIndex = selectedIndex;
        }

        private void PresetListBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Delete)
            {
                e.SuppressKeyPress = true;
                PresetDeleteButton_Click(sender, e);
            }
        }

        private void PresetDeleteButton_Click(object sender, EventArgs e)
        {
            var indices = _presetListBox!.SelectedIndices.Cast<int>().OrderByDescending(index => index).ToArray();
            if (indices.Length == 0)
            {
                return;
            }

            var message = indices.Length == 1
                ? $"Delete preset '{_presets[indices[0]].Name}'?"
                : $"Delete the {indices.Length} selected presets?";
            var confirmDelete = MessageBox.Show(this, message, "Delete Preset",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (confirmDelete != DialogResult.Yes)
            {
                return;
            }

            foreach (var index in indices)
            {
                _presets.RemoveAt(index);
            }

            BindPresetList();
        }

        private static TpfIpv6Settings? GetPresetIpv6(TpfPreset? preset)
        {
            return preset?.NativeRecord is TmacTpfSourceRecord record ? preset.EditedIpv6 ?? TmacTpfLayout.ReadIpv6(record) : null;
        }

        private static TpfProxySettings? GetPresetProxy(TpfPreset? preset)
        {
            return preset?.NativeRecord is TmacTpfSourceRecord record ? preset.EditedProxy ?? TmacTpfLayout.ReadProxy(record) : null;
        }

        private void UpdatePresetNetworkActions()
        {
            var preset = GetSelectedPreset();
            var canChangeIpv6 = CanEditLiveIp;
            _presetApplyButton!.Enabled = canChangeIpv6 && preset is not null;
            _applyPresetIpv6Button.Enabled = canChangeIpv6 && GetPresetIpv6(preset) is { Included: true };
            _dhcpv6Menu.Enabled = canChangeIpv6;
            _applyPresetProxyButton.Enabled = GetPresetProxy(preset) is { Included: true };
        }

        private async Task ChangeDhcpv6LeaseAsync(bool renew)
        {
            var connection = _selected;
            if (connection is null || !CanEditLiveIp)
            {
                return;
            }

            var action = renew ? "Renew" : "Release";
            var title = $"{action} DHCPv6 lease";
            if (MessageBox.Show(this, $"{action} the DHCPv6 lease on '{connection.Name}'?", title,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            {
                return;
            }

            _changingIpSettings = true;
            _presetApplyButton!.Enabled = false;
            UpdatePresetNetworkActions();
            try
            {
                MainStatusBar!.Text = $"{title} on '{connection.Name}'...";
                await Task.Run(() => Ipv6PresetPlan.ChangeDhcpLeaseAsync(connection.ConfigId, renew));
                MainStatusBar.Text = $"DHCPv6 lease {(renew ? "renewed" : "released")} on '{connection.Name}'.";
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is NetworkInformationException
                || ex is System.ComponentModel.Win32Exception || ex is TimeoutException)
            {
                MainStatusBar!.Text = $"DHCPv6 lease action failed on '{connection.Name}'.";
                MessageBox.Show(this, ex.Message, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                _changingIpSettings = false;
                _ = RefreshConnectionsBackground();
                UpdatePresetNetworkActions();
            }
        }

        private async void ApplyPresetIpv6Button_Click(object sender, EventArgs e)
        {
            var preset = GetSelectedPreset();
            var connection = _selected;
            var settings = GetPresetIpv6(preset);
            if (preset is null || connection is null || settings is not { Included: true } || !CanEditLiveIp)
            {
                return;
            }

            _changingIpSettings = true;
            _presetApplyButton!.Enabled = false;
            UpdatePresetNetworkActions();
            try
            {
                var plan = await Task.Run(() => Ipv6PresetPlan.ReadAdapterAndPlan(connection.ConfigId, settings));
                if (plan.Count == 0)
                {
                    MainStatusBar!.Text = "The preset has no pending IPv6 changes for this adapter.";
                    return;
                }

                var message = $"Apply {plan.Count} IPv6 setting change(s) from '{preset.Name}' to '{connection.Name}'?"
                    + $"{Environment.NewLine}{Environment.NewLine}This adds missing static addresses and default routes or enables automatic addressing. If the preset specifies DNS, it updates the adapter's IPv6 DNS settings.";
                if (MessageBox.Show(this, message, "Apply IPv6 Settings", MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                {
                    return;
                }

                MainStatusBar!.Text = $"Applying IPv6 settings to '{connection.Name}'...";
                try
                {
                    await Task.Run(plan.ApplyAsync);
                    MainStatusBar.Text = $"Applied IPv6 settings to '{connection.Name}'.";
                }
                finally
                {
                    _ = RefreshConnectionsBackground();
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is System.IO.InvalidDataException
                || ex is ManagementException || ex is NetworkInformationException
                || ex is System.ComponentModel.Win32Exception || ex is UnauthorizedAccessException)
            {
                MainStatusBar!.Text = $"IPv6 settings could not be applied to '{connection.Name}'.";
                MessageBox.Show(this, ex.Message, "Apply IPv6 Settings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                _changingIpSettings = false;
                UpdatePresetNetworkActions();
            }
        }

        private async void PresetApplyButton_Click(object sender, EventArgs e)
        {
            var selectedPreset = GetSelectedPreset();
            var selectedConnection = _selected;
            if (selectedPreset is null || selectedConnection is null || !CanEditLiveIp)
            {
                return;
            }

            if (selectedPreset.MacMode == TpfMacMode.Excluded)
            {
                await ApplyNetworkOnlyPresetAsync(selectedPreset, selectedConnection);
                return;
            }

            if (selectedPreset.EditedNativeIpv4 is not null)
            {
                MessageBox.Show(this, "Save and reopen this preset file to load the edited IPv4 settings before applying the preset.",
                    "Apply Preset", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var applyPrompt = $"Apply preset '{selectedPreset.Name}' to '{selectedConnection.Name}'?";
            if (selectedPreset.NativeRecord is TmacTpfSourceRecord record
                && ((selectedPreset.EditedIpv6 ?? TmacTpfLayout.ReadIpv6(record)).Included
                    || (selectedPreset.EditedProxy ?? TmacTpfLayout.ReadProxy(record)).Included
                    || (!record.Layout.CanReadIpv4 && TmacTpfLayout.ReadIpv4(record).Included)))
            {
                applyPrompt += $"{Environment.NewLine}{Environment.NewLine}This applies the preset's MAC and supported IPv4 settings.";
            }

            var confirmApply = MessageBox.Show(
                applyPrompt,
                "Apply Preset",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (confirmApply != DialogResult.Yes)
            {
                return;
            }

            _applyingPreset = true;
            UpdatePresetNetworkActions();
            try
            {
                var progress = new Progress<string>(status => MainStatusBar!.Text = status);
                MainStatusBar!.Text = $"Applying preset '{selectedPreset.Name}' to '{selectedConnection.Name}'...";
                await Task.Yield();

                var (macApplied, macError) = await Task.Run(() => {
                    var success = TryApplyPresetMac(selectedPreset, selectedConnection, progress, out var error);
                    return (success, error);
                });

                if (!macApplied)
                {
                    MessageBox.Show(macError, "Apply Preset", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    MainStatusBar.Text = $"Failed to apply preset '{selectedPreset.Name}' to '{selectedConnection.Name}'.";
                    return;
                }

                var (ipv4Applied, ipv4Error) = await Task.Run(() => {
                    var success = TryApplyPresetIpv4(selectedPreset.Ipv4, selectedConnection, out var error);
                    return (success, error);
                });

                if (!ipv4Applied)
                {
                    MessageBox.Show(ipv4Error, "Apply Preset", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    MainStatusBar.Text = $"Failed to apply preset '{selectedPreset.Name}' to '{selectedConnection.Name}'.";
                    return;
                }

                MainStatusBar.Text = $"Applied preset '{selectedPreset.Name}' successfully.";
            }
            finally
            {
                _applyingPreset = false;
                UpdatePresetNetworkActions();
                _ = RefreshConnectionsBackground();
            }
        }

        private async Task ApplyNetworkOnlyPresetAsync(TpfPreset preset, NetworkConnection connection)
        {
            const string title = "Apply Preset";
            var refreshAdapter = false;
            try
            {
                var settings = NetworkPresetSettings.FromPreset(preset);
                var groups = new List<string>();
                if (settings.Ipv4 is not null)
                {
                    groups.Add("IPv4");
                }
                if (settings.Ipv6 is not null)
                {
                    groups.Add("IPv6");
                }
                if (settings.Proxy is not null)
                {
                    groups.Add("Windows proxy");
                }

                var prompt = $"Apply {string.Join(", ", groups)} settings from '{preset.Name}' to '{connection.Name}'?";
                if (settings.Proxy is not null)
                {
                    prompt += $"{Environment.NewLine}{Environment.NewLine}Proxy settings apply to your Windows account.";
                }
                if (MessageBox.Show(this, prompt, title, MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                        MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                {
                    return;
                }

                refreshAdapter = true;
                _applyingPreset = true;
                UpdatePresetNetworkActions();
                MainStatusBar!.Text = $"Applying preset '{preset.Name}' to '{connection.Name}'...";
                var proxyNotified = await Task.Run(() => settings.Apply(connection.Adapter));
                MainStatusBar.Text = $"Applied preset '{preset.Name}'.";
                if (!proxyNotified)
                {
                    MessageBox.Show(this, "Windows saved the proxy, but other WinINet applications could not be notified.",
                        title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            catch (Exception error)
            {
                MainStatusBar!.Text = $"Failed to apply preset '{preset.Name}'.";
                MessageBox.Show(this, error.Message, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                _applyingPreset = false;
                UpdatePresetNetworkActions();
                if (refreshAdapter)
                {
                    _ = RefreshConnectionsBackground();
                }
            }
        }

        private bool TryApplyPresetMac(TpfPreset preset, NetworkConnection selectedConnection, IProgress<string> progress, out string? error)
        {
            error = string.Empty;

            switch (preset.MacMode)
            {
                case TpfMacMode.Excluded:
                    return true;
                case TpfMacMode.Original:
                    var resetResult = _adminService.ResetRegistryMac(selectedConnection.Adapter);
                    if (!resetResult.IsSuccess)
                    {
                        error = $"Failed to restore original MAC address: {resetResult.Message}";
                        return false;
                    }

                    return true;
                case TpfMacMode.Custom:
                    var normalized = (preset.CustomMac ?? string.Empty).Replace("-", string.Empty).Replace(":", string.Empty);
                    if (!MacAddress.IsValidMac(normalized))
                    {
                        error = $"Invalid custom MAC in preset '{preset.Name}'.";
                        return false;
                    }

                    return TryRotateMac(selectedConnection, new MacAddress(normalized), progress, out error, allowCompatiblePrefixRetry: false);
                case TpfMacMode.Random:
                    return TryApplyRandomMac(selectedConnection, useLocallyAdministeredFirstOctet: false, progress, out error);
                case TpfMacMode.RandomWith02:
                    return TryApplyRandomMac(selectedConnection, useLocallyAdministeredFirstOctet: true, progress, out error);
                default:
                    error = $"Unsupported MAC mode: 0x{(byte)preset.MacMode:X2}";
                    return false;
            }
        }

        private bool TryApplyRandomMac(NetworkConnection selectedConnection, bool useLocallyAdministeredFirstOctet, IProgress<string> progress, out string? error)
        {
            Vendor randomVendor;
            try
            {
                randomVendor = _vm.GetRandom();
            }
            catch (Exception ex)
            {
                error = $"Failed to generate random MAC: {ex.Message}";
                return false;
            }

            var randomMac = selectedConnection.GetRandom(randomVendor.Oui);
            if (useLocallyAdministeredFirstOctet)
            {
                randomMac = randomMac.AsLocallyAdministered();
            }

            return TryRotateMac(selectedConnection, randomMac, progress, out error, allowCompatiblePrefixRetry: useLocallyAdministeredFirstOctet);
        }

        private bool TryRotateMac(NetworkConnection selectedConnection, MacAddress targetMac, IProgress<string> progress, out string error, bool allowCompatiblePrefixRetry)
        {
            error = string.Empty;
            var operation = MacRotationService.TryRotateMac(selectedConnection.Adapter, targetMac, _persistOriginalMacRecord, progress, allowCompatiblePrefixRetry);
            if (operation.Success)
            {
                return true;
            }

            error = operation.Message;
            return false;
        }

        private bool TryApplyPresetIpv4(TpfIpv4Settings? ipv4, NetworkConnection selectedConnection, out string error)
        {
            error = string.Empty;
            if (ipv4 is null || !ipv4.Enabled)
            {
                return true;
            }

            if (!ipv4.IsStatic)
            {
                var dhcpEnableResult = _adminService.SetDhcpEnabled(selectedConnection.Adapter, true);
                if (!dhcpEnableResult.IsSuccess)
                {
                    error = $"Failed to enable DHCPv4: {dhcpEnableResult.Message}";
                    return false;
                }

                return true;
            }

            if (!IpAddressValidator.TryValidateIpv4Address(ipv4.Address, out var normalizedAddress))
            {
                error = $"Invalid IPv4 address '{ipv4.Address}'.";
                return false;
            }

            if (!IpAddressValidator.TryValidateIpv4SubnetMask(ipv4.SubnetMask, out var normalizedSubnet))
            {
                error = $"Invalid IPv4 subnet mask '{ipv4.SubnetMask}'.";
                return false;
            }

            if (!selectedConnection.Adapter.TrySetIPv4Addresses(new[] { normalizedAddress }, new[] { normalizedSubnet }))
            {
                error = "Failed to set static IPv4 address.";
                return false;
            }

            if (ipv4.GatewayEnabled && !string.IsNullOrWhiteSpace(ipv4.DefaultGateway))
            {
                if (!IpAddressValidator.TryValidateIpv4Address(ipv4.DefaultGateway, out var normalizedGateway))
                {
                    error = $"Invalid IPv4 gateway '{ipv4.DefaultGateway}'.";
                    return false;
                }

                if (!selectedConnection.Adapter.TrySetIPv4Gateways(new[] { normalizedGateway }, new[] { ipv4.GatewayMetric }))
                {
                    error = "Failed to set IPv4 default gateway.";
                    return false;
                }
            }

            if (ipv4.DnsEnabled)
            {
                if (!IpAddressValidator.TryValidateIpv4Address(ipv4.PrimaryDnsServer, out var normalizedDns))
                {
                    error = $"Invalid IPv4 DNS server '{ipv4.PrimaryDnsServer}'.";
                    return false;
                }

                if (!selectedConnection.Adapter.TrySetIPv4DnsServers(new[] { normalizedDns }))
                {
                    error = "Failed to set IPv4 DNS server.";
                    return false;
                }
            }

            return true;
        }

        private void BindPresetList()
        {
            _presetListBox!.BeginUpdate();
            _presetListBox.Items.Clear();
            foreach (var preset in _presets)
            {
                _presetListBox.Items.Add(preset.Name);
            }

            _presetListBox.EndUpdate();
            BindSelectedPresetDetails();
        }

        private void BindSelectedPresetDetails()
        {
            _presetPropertyListView!.BeginUpdate();
            _presetPropertyListView.Items.Clear();

            var selected = GetSelectedPreset();
            _presetEditButton!.Enabled = selected is not null;
            _presetDeleteButton!.Enabled = _presetListBox!.SelectedIndices.Count > 0;
            UpdatePresetNetworkActions();
            if (selected is not null)
            {
                foreach (var pair in TpfPresetFormatter.ToProperties(selected))
                {
                    _presetPropertyListView.Items.Add(new ListViewItem(new[] { pair.Key, pair.Value }));
                }
            }

            _presetPropertyListView.EndUpdate();
        }

        private TpfPreset? GetSelectedPreset()
        {
            var index = _presetListBox!.SelectedIndex;
            if (_presetListBox.SelectedIndices.Count != 1 || index < 0 || index >= _presets.Count)
            {
                return null;
            }

            return _presets[index];
        }

        private static TpfPreset ClonePreset(TpfPreset preset) => new TpfPreset
        {
            Name = preset.Name,
            MacMode = preset.MacMode,
            CustomMac = preset.CustomMac,
            NativeRecord = preset.NativeRecord,
            EditedNativeIpv4 = preset.EditedNativeIpv4,
            EditedIpv6 = preset.EditedIpv6,
            EditedProxy = preset.EditedProxy,
            Ipv4 = preset.Ipv4 is null
                    ? null
                    : new TpfIpv4Settings
                    {
                        Enabled = preset.Ipv4.Enabled,
                        IsStatic = preset.Ipv4.IsStatic,
                        Address = preset.Ipv4.Address,
                        SubnetMask = preset.Ipv4.SubnetMask,
                        GatewayEnabled = preset.Ipv4.GatewayEnabled,
                        DefaultGateway = preset.Ipv4.DefaultGateway,
                        GatewayMetric = preset.Ipv4.GatewayMetric,
                        DnsEnabled = preset.Ipv4.DnsEnabled,
                        PrimaryDnsServer = preset.Ipv4.PrimaryDnsServer
                    }
        };

        private bool IsDuplicatePresetName(string presetName, int excludeIndex = -1)
        {
            var normalizedName = (presetName ?? string.Empty).Trim();
            for (var i = 0; i < _presets.Count; i++)
            {
                if (i == excludeIndex)
                {
                    continue;
                }

                if (string.Equals((_presets[i].Name ?? string.Empty).Trim(), normalizedName, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private bool LoadPresetFileIfExists(string? path, bool mustExist = false)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                if (mustExist)
                {
                    MessageBox.Show(this, "Preset file path is empty.", "Open Preset", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                return false;
            }

            if (!System.IO.File.Exists(path))
            {
                if (mustExist)
                {
                    MessageBox.Show(this, $"Preset file not found: {path}", "Open Preset", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }

                _currentPresetFilePath = path;
                _presetFile = TpfDefaults.CreateDefaultFile();
                BindPresetList();

                if (_presets.Count > 0)
                {
                    _presetListBox!.SelectedIndex = _presetFile.SelectedPresetIndex;
                }

                SavePresetsToCurrentPath();
                MainStatusBar!.Text = $"Created default preset file at {path}.";
                return true;
            }

            try
            {
                _presetFile = TpfSerializer.Load(path!);
                _currentPresetFilePath = path;
                BindPresetList();
                if (_presets.Count > 0)
                {
                    _presetListBox!.SelectedIndex = _presetFile.SelectedPresetIndex;
                }

                MainStatusBar!.Text = $"Loaded {_presets.Count} preset(s) from {path}.";
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Open Preset", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
        }

        private void SavePresetsToCurrentPath(string? saveAsPath = null)
        {
            try
            {
                if (_presetListBox!.SelectedIndex >= 0 && _presetListBox.SelectedIndex < _presets.Count)
                {
                    _presetFile.SelectedPresetIndex = (byte)_presetListBox.SelectedIndex;
                }

                if (!ConfirmPresetSave(_presetFile, "Save Preset"))
                {
                    return;
                }

                var path = saveAsPath ?? _currentPresetFilePath;
                TpfSerializer.Save(path!, _presetFile);
                BindSelectedPresetDetails();
                _currentPresetFilePath = path;
                MainStatusBar!.Text = $"Saved {_presets.Count} preset(s) to {_currentPresetFilePath}.";
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Save Preset", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private bool ConfirmPresetSave(TpfFile file, string title) =>
            !TpfSerializer.WouldDiscardSourceData(file)
            || MessageBox.Show(this,
                "This operation will discard some TMAC preset data. Continue with the supported settings only?",
                title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

        private string BuildTextReport()
        {
            var entries = CreateReportEntries(NetworkConnections!);
            return _networkReportBuilder.BuildReport(entries, DateTime.Now, OpenMacReleaseCheck.InstalledVersion.ToString());
        }

        private static IReadOnlyList<NetworkReportEntry> CreateReportEntries(IEnumerable<NetworkConnection> connections)
        {
            var order = ReportNetworkSettings.ReadDeviceOrder();
            var entries = new List<NetworkReportEntry>();
            foreach (var connection in connections)
            {
                var entry = ToReportEntry(connection);
                if (order.TryGetValue(connection.HardwareId, out var index))
                    entry.DriverOrder = index;
                entries.Add(entry);
            }
            return entries;
        }

        private static NetworkReportEntry ToReportEntry(NetworkConnection connection)
        {
            if (connection is null)
            {
                throw new ArgumentNullException(nameof(connection));
            }

            var dhcpv6 = ReportNetworkSettings.ReadDhcpv6(connection.ConfigId);
            return new NetworkReportEntry
            {
                Name = connection.Name,
                Device = connection.Device,
                DeviceManufacturer = connection.DeviceManufacturer,
                HardwareId = ReportNetworkSettings.ReadHardwareId(connection.HardwareId),
                ConfigId = connection.ConfigId,
                ActiveMac = connection.ActiveMac,
                ActiveVendor = connection.ActiveVendor,
                Speed = connection.Adapter.Speed,
                LinkStatus = connection.LinkStatus,
                Ipv4Enabled = connection.Adapter.IsIPv4Enabled,
                Ipv6Enabled = connection.Adapter.IsIPv6Enabled,
                Dhcpv4Enabled = ReportNetworkSettings.ReadDhcpv4(connection.ConfigId, connection.IsDhcpEnabled),
                Dhcpv6Enabled = dhcpv6,
                Ipv4Addresses = connection.Ipv4Addresses,
                Ipv6Addresses = ReportNetworkSettings.ReadIpv6Addresses(connection.ConfigId, connection.Ipv6Addresses),
                Ipv4Gateways = ReportNetworkSettings.ReadGateways(connection.ConfigId, connection.Ipv4Gateways, false, connection.Enabled),
                Ipv6Gateways = ReportNetworkSettings.ReadGateways(connection.ConfigId, connection.Ipv6Gateways, true, connection.Enabled),
                Ipv4DnsServers = connection.Ipv4DnsServers,
                Ipv6DnsServers = ReportNetworkSettings.ReadIpv6Dns(connection.ConfigId, dhcpv6)
            };
        }

        private async Task LoadVendorsInBackground()
        {
            if (_isVendorListLoading || _isVendorListReady)
            {
                return;
            }

            _isVendorListLoading = true;
            if (!IsDisposed)
            {
                MainStatusBar!.Text = Resources.StatusLoadingVendorList;
            }

            try
            {
                await Task.Run(() => {
                    _ = _vm.Count;
                });
                if (IsDisposed)
                {
                    return;
                }

                BeginInvoke(new Action(() => {
                    if (IsDisposed)
                    {
                        return;
                    }

                    VendorComboBox!.Enabled = true;
                    _isVendorListReady = true;
                    UpdateSelectionState();

                    if (MainStatusBar!.Text == Resources.StatusLoadingVendorList)
                    {
                        MainStatusBar.Text = Resources.StatusReady;
                    }
                }));
            }
            catch (Exception ex)
            {
                if (!IsDisposed)
                {
                    BeginInvoke(new Action(() => {
                        if (IsDisposed)
                        {
                            return;
                        }

                        MainStatusBar!.Text = Resources.StatusVendorListFailed;
                        _ = MessageBox.Show(ex.Message, Resources.VendorListFailed_Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }));
                }
            }
            finally
            {
                _isVendorListLoading = false;
            }
        }

        private async Task EnsureVendorComboDataSourceAsync()
        {
            if (!_isVendorListReady || _isVendorComboLoading || IsDisposed)
            {
                return;
            }

            _isVendorComboLoading = true;
            var existingStatus = MainStatusBar!.Text;
            MainStatusBar.Text = Resources.StatusPreparingVendorList;

            try
            {
                _vendorComboItems ??= await Task.Run(() => _vm
                        .OrderBy(v => v.Oui, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(v => v.VendorName, StringComparer.Ordinal)
                        .ToList());

                if (IsDisposed)
                {
                    return;
                }

                if (VendorComboBox!.Items.Count == 0)
                {
                    VendorComboBox.BeginUpdate();
                    try
                    {
                        VendorComboBox.Items.Clear();
                        VendorComboBox.Items.AddRange(_vendorComboItems.Cast<object>().ToArray());
                    }
                    finally
                    {
                        VendorComboBox.EndUpdate();
                    }
                }
            }
            catch (Exception ex)
            {
                if (!IsDisposed)
                {
                    _ = MessageBox.Show(ex.Message, Resources.VendorListFailed_Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            finally
            {
                if (!IsDisposed && MainStatusBar.Text == Resources.StatusPreparingVendorList)
                {
                    MainStatusBar.Text = string.IsNullOrWhiteSpace(existingStatus) ? Resources.StatusReady : existingStatus;
                }

                _isVendorComboLoading = false;
            }
        }

        private async Task AppendNextVendorBatchAsync()
        {
            if (_isAppendingVendorBatch || _vendorComboItems is null || _vendorComboLoadedCount >= _vendorComboItems.Count || IsDisposed)
            {
                return;
            }

            _isAppendingVendorBatch = true;
            try
            {
                var startIndex = _vendorComboLoadedCount;
                var batch = await Task.Run(() => _vendorComboItems
                    .Skip(startIndex)
                    .Take(vendorComboBatchSize)
                    .ToArray());
                if (batch.Length == 0)
                {
                    return;
                }

                VendorComboBox!.BeginUpdate();
                try
                {
                    VendorComboBox.Items.AddRange(batch.Cast<object>().ToArray());
                }
                finally
                {
                    VendorComboBox.EndUpdate();
                }

                _vendorComboLoadedCount += batch.Length;
                await Task.Yield();
            }
            finally
            {
                _isAppendingVendorBatch = false;
            }
        }

        private async Task TryLoadNextVendorBatchIfNeededAsync()
        {
            if (!VendorComboBox!.DroppedDown || _vendorComboItems is null || _vendorComboLoadedCount >= _vendorComboItems.Count)
            {
                return;
            }

            var selectedIndex = VendorComboBox.SelectedIndex;
            if (selectedIndex < 0)
            {
                return;
            }

            var thresholdIndex = VendorComboBox.Items.Count - vendorComboLoadAheadThreshold;
            if (selectedIndex >= thresholdIndex)
            {
                await AppendNextVendorBatchAsync();
            }
        }

        private void ResetVendorComboData(string? preserveText = null)
        {
            _vendorComboItems = null;
            _vendorComboLoadedCount = 0;
            _isAppendingVendorBatch = false;
            VendorComboBox!.BeginUpdate();
            try
            {
                VendorComboBox.DataSource = null;
                VendorComboBox.Items.Clear();
                VendorComboBox.SelectedItem = null;
                if (!string.IsNullOrWhiteSpace(preserveText))
                {
                    VendorComboBox.Text = preserveText;
                }
            }
            finally
            {
                VendorComboBox.EndUpdate();
            }
        }

        private void PopulateIpv4AddressRows(IEnumerable<AdapterIpv4Address> addresses)
        {
            Ipv4AddressListView!.BeginUpdate();
            Ipv4AddressListView.Items.Clear();

            foreach (var entry in addresses)
            {
                Ipv4AddressListView.Items.Add(new ListViewItem(new[] { entry.Address, entry.SubnetMask }));
            }

            if (Ipv4AddressListView.Items.Count == 0)
            {
                Ipv4AddressListView.Items.Add(new ListViewItem(new[] { Resources.FallbackNoIpv4Address, string.Empty }));
            }

            IpListViewLayout.FitColumns(Ipv4AddressListView);
            Ipv4AddressListView.EndUpdate();
        }

        private void PopulateIpv6AddressRows(IEnumerable<AdapterIpv6Address> addresses)
        {
            Ipv6AddressListView!.BeginUpdate();
            Ipv6AddressListView.Items.Clear();

            foreach (var entry in addresses)
            {
                Ipv6AddressListView.Items.Add(new ListViewItem(new[] { entry.Address, entry.PrefixLength.ToString() }));
            }

            if (Ipv6AddressListView.Items.Count == 0)
            {
                Ipv6AddressListView.Items.Add(new ListViewItem(new[] { Resources.FallbackNoIpv6Address, string.Empty }));
            }

            IpListViewLayout.FitColumns(Ipv6AddressListView);
            Ipv6AddressListView.EndUpdate();
        }

        private async Task RefreshConnectionsBackground(bool clearListWhileLoading = false)
        {
            if (_isRefreshing || _applyingPreset)
            {
                return;
            }

            _refreshCancellation?.Cancel();
            _refreshCancellation?.Dispose();
            _refreshCancellation = new CancellationTokenSource();
            var cancellationToken = _refreshCancellation.Token;
            var selectedConfigId = _selected?.ConfigId;

            SetLoadingState(true, clearListWhileLoading);

            try
            {
                var physicalOnly = !ShowAllAdaptersItem!.Checked;
                var updatedConnections = await Task.Run(() => {
                    cancellationToken.ThrowIfCancellationRequested();

                    var deviceOrder = physicalOnly ? null : ReportNetworkSettings.ReadDeviceOrder();
                    var adapters = NetworkAdapterFactory
                        .GetNetworkAdapters(_vm, physicalOnly, windowsConnectionsOnly: !physicalOnly)
                        .OrderBy(adapter => deviceOrder != null && deviceOrder.TryGetValue(adapter.HardwareId, out var index) ? index : int.MaxValue)
                        .ThenByDescending(adapter => adapter.Enabled)
                        .ThenBy(adapter => adapter.Name, StringComparer.CurrentCultureIgnoreCase)
                        .ToList();
                    cancellationToken.ThrowIfCancellationRequested();

                    return adapters.Select(adapter => new NetworkConnection(adapter, _adminService)).ToList();
                }, cancellationToken);

                if (cancellationToken.IsCancellationRequested || IsDisposed)
                {
                    DisposeConnections(updatedConnections);
                    return;
                }

                RunOnUiThread(() => {
                    if (IsDisposed)
                    {
                        DisposeConnections(updatedConnections);
                        return;
                    }

                    var retainedDisabledConnections = GetRetainedDisabledConnections(updatedConnections, physicalOnly);
                    if (retainedDisabledConnections.Count > 0)
                    {
                        updatedConnections.AddRange(retainedDisabledConnections);
                        updatedConnections = updatedConnections
                            .OrderByDescending(connection => connection.Enabled)
                            .ThenBy(connection => connection.Name, StringComparer.CurrentCultureIgnoreCase)
                            .ToList();
                    }

                    ConnectionsGrid!.BeginUpdate();
                    DisposeConnections(NetworkConnections, new HashSet<NetworkConnection>(retainedDisabledConnections));
                    NetworkConnections = updatedConnections;
                    RefreshTrafficScope(updatedConnections);
                    ConnectionsGrid.DataSource = NetworkConnections;
                    ConnectionsGrid.EndUpdate();
                    SizeConnectionColumns();
                    RestoreSelection(selectedConfigId);
                    BindSelection();
                    MainStatusBar!.Text = $"Loaded {NetworkConnections.Count} adapters.";
                });
            }
            catch (OperationCanceledException)
            {
                if (!IsDisposed)
                {
                    MainStatusBar!.Text = Resources.StatusAdapterLoadCancelled;
                }
            }
            catch (Exception ex)
            {
                if (!IsDisposed)
                {
                    MainStatusBar!.Text = Resources.StatusFailedLoadAdapters;
                    _ = MessageBox.Show(ex.Message, Resources.AdapterDiscoveryFailed_Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            finally
            {
                if (!IsDisposed)
                {
                    RunOnUiThread(() => {
                        if (!IsDisposed)
                        {
                            SetLoadingState(false, false);
                        }
                    });
                }
            }
        }

        private void SetLoadingState(bool isLoading, bool clearListWhileLoading)
        {
            _isRefreshing = isLoading;
            RefreshItem!.Enabled = !isLoading;
            ConnectionsGrid!.Enabled = !isLoading;
            if (isLoading)
            {
                _loadingPanel!.Visible = true;
                _loadingProgressBar!.Value = _loadingProgressBar.Minimum;
                if (_loadingProgressTimer is not null && !_loadingProgressTimer.Enabled)
                {
                    _loadingProgressTimer.Start();
                }

                if (clearListWhileLoading)
                {
                    ConnectionsGrid.EmptyListMsg = Resources.StatusLoadingAdapters;
                    ConnectionsGrid.DataSource = Array.Empty<NetworkConnection>();
                    _selected = null;
                    BindSelection();
                }
            }
            else
            {
                _loadingPanel!.Visible = false;
                if (_loadingProgressTimer is not null && _loadingProgressTimer.Enabled)
                {
                    _loadingProgressTimer.Stop();
                }
                _loadingProgressBar!.Value = _loadingProgressBar.Minimum;
                ConnectionsGrid.EmptyListMsg = Resources.StatusNoAdaptersLoaded;
            }

            UpdateSelectionState();
        }

        private void RestoreSelection(string? selectedConfigId)
        {
            if (string.IsNullOrWhiteSpace(selectedConfigId) || NetworkConnections is null || NetworkConnections.Count == 0)
            {
                ConnectionsGrid!.SelectedItem = ConnectionsGrid.GetItem(0);
                _selected = ConnectionsGrid.SelectedItem?.RowObject as NetworkConnection;
                return;
            }

            foreach (OLVListItem item in ConnectionsGrid!.Items)
            {
                if (item.RowObject is not NetworkConnection row)
                {
                    continue;
                }

                if (string.Equals(row.ConfigId, selectedConfigId, StringComparison.OrdinalIgnoreCase))
                {
                    ConnectionsGrid.SelectedItem = item;
                    _selected = row;
                    return;
                }
            }

            ConnectionsGrid.SelectedItem = ConnectionsGrid.GetItem(0);
            _selected = ConnectionsGrid.SelectedItem?.RowObject as NetworkConnection;
        }

        private void RunOnUiThread(Action? action)
        {
            if (IsDisposed || action is null)
            {
                return;
            }

            if (InvokeRequired)
            {
                BeginInvoke(action);
                return;
            }

            action();
        }

        private void UpdateSelectionState()
        {
            var hasSelection = _selected is not null;
            var enableActions = _selected?.CanConfigure == true && !_isRefreshing;
            UpdatePresetNetworkActions();

            ChangeMacButton!.Enabled = enableActions;
            RestoreMacButton!.Enabled = enableActions;
            RandomMacButton!.Enabled = enableActions && _isVendorListReady;
            DhcpEnabledItem!.Enabled = enableActions;
            DhcpRenewIpItem!.Enabled = enableActions && _selected is not null && _selected.IsDhcpEnabled;
            DhcpReleaseIpItem!.Enabled = enableActions && _selected is not null && _selected.IsDhcpEnabled;
            DeleteItem!.Enabled = enableActions;
            ToggleAdapterEnabledItem!.Enabled = enableActions;
            ToggleAdapterEnabledItem.Text = !hasSelection || ConnectionsGrid?.SelectedObject is not NetworkConnection selectedConnection || selectedConnection.Enabled ? Resources.ToggleDisableAdapter : Resources.ToggleEnableAdapter;
        }

        private List<NetworkConnection> GetRetainedDisabledConnections(IReadOnlyCollection<NetworkConnection> refreshedConnections, bool physicalOnly)
        {
            if (NetworkConnections is null || NetworkConnections.Count == 0)
            {
                return new List<NetworkConnection>();
            }

            var refreshedConfigIds = new HashSet<string>(
                refreshedConnections.Select(connection => connection.ConfigId),
                StringComparer.OrdinalIgnoreCase);

            var retainedConnections = NetworkConnections
                .Where(connection => connection.CanConfigure && !connection.Enabled
                                  && !refreshedConfigIds.Contains(connection.ConfigId)
                                  && (!physicalOnly || connection.Adapter.IsPhysicalAdapter))
                .ToList();

            if (retainedConnections.Count > 0)
            {
                Diagnostics.Info(
                    "adapter_discovery_retained_disabled",
                    ("retainedCount", retainedConnections.Count),
                    ("retainedAdapters", string.Join(", ", retainedConnections.Select(connection => $"{connection.Name}[{connection.ConfigId}]"))));
            }

            return retainedConnections;
        }

        private bool OnAdapterChecked(object row, bool requestedState)
        {
            var connection = (NetworkConnection)row;
            if (connection.CanConfigure && requestedState != connection.Enabled && !_isRefreshing && !_changingAdapterState)
            {
                BeginInvoke(new Action(() =>
                {
                    if (NetworkConnections?.Contains(connection) == true && requestedState != connection.Enabled)
                    {
                        _ = ToggleAdapterEnabledAsync(connection);
                    }
                }));
            }
            return connection.DisplayChecked;
        }

        private async Task ToggleAdapterEnabledAsync(NetworkConnection connection)
        {
            if (!connection.CanConfigure || _isRefreshing || _changingAdapterState || _changingIpSettings || _applyingPreset)
            {
                return;
            }

            _changingAdapterState = true;
            try
            {
                var shouldEnable = !connection.Enabled;
                var selectedAdapterName = connection.Name;
                var targetState = shouldEnable ? "enable" : "disable";
                Diagnostics.Info("adapter_toggle_requested", ("adapter", selectedAdapterName), ("targetState", targetState));

                var approvalResult = MessageBox.Show(
                    $"Are you sure you want to {targetState} '{selectedAdapterName}'?",
                    Resources.ConfirmAdapterStateChange_Title,
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);

                if (approvalResult != DialogResult.Yes)
                {
                    MainStatusBar!.Text = $"Adapter {targetState} canceled for {selectedAdapterName}.";
                    Diagnostics.Info("adapter_toggle_cancelled", ("adapter", selectedAdapterName), ("targetState", targetState));
                    return;
                }

                MainStatusBar!.Text = $"{(shouldEnable ? "Enabling" : "Disabling")} {selectedAdapterName}...";

                var operationResult = await Task.Run(() => connection.TrySetEnabled(shouldEnable));
                if (operationResult.IsSuccess)
                {
                    MainStatusBar!.Text = $"{(shouldEnable ? "Enabled" : "Disabled")} {selectedAdapterName}.";
                    Diagnostics.Info("adapter_toggle_succeeded", ("adapter", selectedAdapterName), ("targetState", targetState));
                    _selected = connection;
                    UpdateSelectionState();
                    ConnectionsGrid!.RefreshObject(connection);
                    _ = RefreshConnectionsBackground();
                    return;
                }

                MainStatusBar.Text = $"Failed to {targetState} {selectedAdapterName}.";
                Diagnostics.Warning(
                    "adapter_toggle_failed",
                    operationResult.Message,
                    ("adapter", selectedAdapterName),
                    ("targetState", targetState),
                    ("operationCode", operationResult.Code.ToString()));
                _ = MessageBox.Show(
                    $"{operationResult.Message} (Code: {operationResult.Code})",
                    Resources.AdapterStateChangeFailed_Title,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                ConnectionsGrid!.RefreshObject(connection);
            }
            finally
            {
                _changingAdapterState = false;
            }
        }

        private bool ShouldMonitorPerformance() =>
            InfoTabs!.SelectedTab == InformationPage;

        private static void DrawSampleSeries(Graphics graphics, Rectangle plot, double[] samples, double maxSample, Color color)
        {
            // At the compact size the original distributes its 120 sample centres
            // over 225.75 pixels. The last centre rounds to panel coordinate 227.
            var step = (plot.Width - 1.25d) / (samples.Length - 1);
            var right = plot.Right - 1.16d;
            // The native plot keeps fractional vertical coordinates until rasterizing each sample.
            var baseline = plot.Bottom - 7d / 30d;
            var height = plot.Height + 0.60d;
            var points = new Point[samples.Length];
            for (var i = 0; i < samples.Length; i++)
            {
                var x = right - (samples.Length - 1 - i) * step;
                var y = baseline - height * samples[i] / maxSample;
                points[i] = new Point((int)Math.Round(x), (int)Math.Round(y));
            }

            DrawTrafficPolyline(graphics, points, color);
        }

        private void PerformancePanel_Paint(object sender, PaintEventArgs e)
        {
            var bounds = PerformancePanel!.ClientRectangle;
            if (bounds.Width < 2 || bounds.Height < 2)
                return;

            using var border = new Pen(SystemInformation.HighContrast ? SystemColors.WindowText : TrafficBaselineColor);
            e.Graphics.DrawRectangle(border, 0, 0, bounds.Width - 1, bounds.Height - 1);
        }

        private void PerformanceGraphPanel_Paint(object sender, PaintEventArgs e)
        {
            var panel = _performanceGraphPanel!;
            var bounds = panel.ClientRectangle;
            e.Graphics.Clear(panel.BackColor);
            if (bounds.Width < 4 || bounds.Height < 4)
            {
                return;
            }

            var maxSample = _visibleTraffic.CopyPlot(_receivedPaintBuffer, _sentPaintBuffer);

            var plot = Rectangle.Inflate(bounds, -1, -1);
            var highContrast = SystemInformation.HighContrast;
            var scaleMax = TrafficDisplay.ComputeAutoScaleMax(maxSample, plot.Height);
            DrawSampleSeries(e.Graphics, plot, _sentPaintBuffer, scaleMax, highContrast ? SystemColors.Highlight : TrafficSendPlotColor);
            DrawSampleSeries(e.Graphics, plot, _receivedPaintBuffer, scaleMax, highContrast ? SystemColors.WindowText : Color.Red);
            using var border = new Pen(highContrast ? SystemColors.WindowText : Color.Black);
            e.Graphics.DrawRectangle(border, bounds.Left, bounds.Top, bounds.Width - 1, bounds.Height - 1);
            using var baseline = new Pen(highContrast ? SystemColors.WindowText : TrafficBaselineColor);
            e.Graphics.DrawLine(baseline, bounds.Left, bounds.Bottom - 1, bounds.Right - 1, bounds.Bottom - 1);
        }

        private void RefreshTrafficScope(List<NetworkConnection> connections)
        {
            var activeIds = new HashSet<string>(connections
                .Where(connection => connection.Adapter.TrafficInterface.OperationalStatus == OperationalStatus.Up)
                .Select(connection => connection.ConfigId), StringComparer.OrdinalIgnoreCase);
            foreach (var removed in _trafficHistories.Keys.Where(id => !activeIds.Contains(id)).ToArray())
                _trafficHistories.Remove(removed);

            _performanceTimer.Enabled = activeIds.Count > 0;
        }

        private void PerformanceTimer_Tick(object? sender, EventArgs e)
        {
            if (NetworkConnections is null)
                return;

            foreach (var connection in NetworkConnections)
            {
                var networkInterface = connection.Adapter.TrafficInterface;
                if (networkInterface.OperationalStatus != OperationalStatus.Up)
                {
                    _trafficHistories.Remove(connection.ConfigId);
                    continue;
                }

                TrafficHistory.RecordReading(_trafficHistories, connection.ConfigId,
                    () => TrafficCounters.Read(networkInterface));
            }

            if (_selected != null && _selected.Adapter.InventoryInterface is null)
                ShowSelectedTraffic();
        }

        private void UpdatePerformanceDisplay(long receivedBytes, long sentBytes, long receivedBitsPerSecond,
            long sentBitsPerSecond, long receivedDelta, long sentDelta)
        {
            var inBytes = ShowSpeedInKBytesPerSecItem!.Checked;
            _performanceReceivedLabel!.Text = $"Received   {TrafficDisplay.FormatTotal(receivedBytes)}";
            _performanceReceivedSpeedLabel!.Text = $"   --Speed   {TrafficDisplay.FormatRate(receivedBitsPerSecond, receivedDelta, inBytes)}";
            _performanceSentLabel!.Text = $"Sent           {TrafficDisplay.FormatTotal(sentBytes)}";
            _performanceSentSpeedLabel!.Text = $"   --Speed   {TrafficDisplay.FormatRate(sentBitsPerSecond, sentDelta, inBytes)}";
            _performanceGraphPanel!.Invalidate();
        }

        private void ShowSelectedTraffic()
        {
            if (!ShouldMonitorPerformance())
                return;

            _visibleTraffic = EmptyTraffic;
            if (_selected is null)
            {
                UpdatePerformanceDisplay(0, 0, 0, 0, 0, 0);
                return;
            }

            if (_trafficHistories.TryGetValue(_selected.ConfigId, out var history))
            {
                _visibleTraffic = history;
                UpdatePerformanceDisplay(history.ReceivedBytes, history.SentBytes, history.ReceivedDelta * 8,
                    history.SentDelta * 8, history.ReceivedDelta, history.SentDelta);
                return;
            }

            if (_selected.Adapter.InventoryInterface is { } inventory)
            {
                try
                {
                    var counters = TrafficCounters.Read(inventory);
                    UpdatePerformanceDisplay(counters.Received, counters.Sent, 0, 0, 0, 0);
                }
                catch (NetworkInformationException)
                {
                    // TMAC raises no traffic event for a failed GetIfEntry; the readout keeps its values.
                }
                return;
            }

            if (_selected.Adapter.TrafficInterface.OperationalStatus != OperationalStatus.Up)
            {
                UpdatePerformanceDisplay(0, 0, 0, 0, 0, 0);
                return;
            }

            _performanceReceivedLabel!.Text = Resources.PerfReceivedWaiting;
            _performanceSentLabel!.Text = Resources.PerfSentWaiting;
            _performanceReceivedSpeedLabel!.Text = _performanceSentSpeedLabel!.Text = Resources.PerfSpeedWaiting;
            _performanceGraphPanel!.Invalidate();
        }

        #endregion Private Methods
    }
}
