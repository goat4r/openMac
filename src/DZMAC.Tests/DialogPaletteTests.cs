using System.Drawing;
using System.Windows.Forms;
using Dzmac.Core;
using Dzmac.Core.Automation;
using Dzmac.Core.Presets;
using Dzmac.Forms;

namespace Dzmac.Tests;

[TestClass, DoNotParallelize]
public class DialogPaletteTests : WinFormsTest
{
    private static IEnumerable<Form> Dialogs()
    {
        const string address = "02-11-22-33-44-55";
        yield return new AboutBox();
        yield return new CommandLineParametersHelpForm();
        yield return new AutomationDialog(null);
        foreach (bool schedule in new[] { false, true })
            yield return new AutomationEntryDialog(new AutomationConfig(), schedule, -1, Array.Empty<AdapterObservation>(), null);
        yield return new HistoryWindow(Array.Empty<ChangeRecord>(), Array.Empty<DesktopAdapter>());
        foreach (IpSetting setting in Enum.GetValues(typeof(IpSetting)))
        foreach (bool v6 in new[] { false, true })
        {
            yield return new IpEntryDialog(setting, v6, "");
            yield return new RemoveIpDialog(setting, v6);
        }
        yield return new WindowsProxyDialog(new WindowsProxySettings.Snapshot(1, ""), false);
        yield return new LegacyCpfPreview("Example.cpf", new LegacyCpfFile(1, Array.Empty<LegacyCpfPreset>()));
        yield return new PresetEditorDialog("Add preset", new TpfPreset(), startBlank: true);
        yield return new PresetSelectionDialog("Select presets", Array.Empty<TpfPreset>());
        yield return new PresetPreviewDialog("Example", "Ethernet", new PresetPreview(Array.Empty<PresetPreviewRow>()));
        yield return new SavedAddressNameDialog(address, null);
        yield return new SavedAddressesDialog(new SavedAddresses(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))), address, null);
        var retry = WifiRetryPlan.Create(new MacOperationResult
        {
            Code = MacResultCodes.NotApplied, Requested = new MacAddress("A8BBCCDDEEFF"), RefusalKind = AdapterKind.WiFi
        })!;
        yield return new WifiRefusedDialog(retry, address);
        yield return new AppMessageBox("Example", "Test", MessageBoxButtons.OKCancel, MessageBoxIcon.None,
            MessageBoxDefaultButton.Button1, SystemFonts.MessageBoxFont, new Size(1024, 768));
    }

    private static IEnumerable<Control> Descendants(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }

    [STATestMethod]
    public void DialogTextRemainsVisibleWithWindowsColorsAndBothPreferences()
    {
        var original = DesktopTheme.PreferDark;
        var windows = DesktopTheme.WindowsColorsAreDark;
        var issues = new List<string>();
        try
        {
            // Exercise the actual Windows palette, including custom dark system colors.
            DesktopTheme.WindowsColorsAreDark = DesktopTheme.ReadWindowsColors;
            foreach (bool dark in new[] { false, true })
            {
                DesktopTheme.PreferDark = dark;
                foreach (var form in Dialogs())
                using (form)
                {
                    _ = form.Handle;
                    if (form is TmacDialogForm) TmacDialog.Style(form);
                    DesktopTheme.Apply(form);
                    form.PerformLayout();
                    foreach (var control in Descendants(form))
                    {
                        if (!(control is TextBoxBase or Label or ComboBox or ListView or ListBox or CheckBox)) continue;
                        if (control.ForeColor.ToArgb() == control.BackColor.ToArgb())
                            issues.Add($"{form.GetType().Name} {form.Text} {control.GetType().Name} {control.Name} '{control.Text}' dark={dark}, {control.ForeColor} on {control.BackColor}");
                    }
                    if (SystemInformation.HighContrast)
                        Assert.IsFalse(DesktopTheme.IsStyled, form.Text);
                }
            }
        }
        finally
        {
            DesktopTheme.PreferDark = original;
            DesktopTheme.WindowsColorsAreDark = windows;
        }
        Assert.AreEqual(0, issues.Count, string.Join(Environment.NewLine, issues));
    }
}
