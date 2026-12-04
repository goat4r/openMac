using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace OpenMac.Setup
{
    internal static class Program
    {
        private const string UpgradeCode = "{B451B145-62D9-4404-898E-61CAE1CECE34}";
        private const string RemoveFile = "OpenMAC.Remove.exe";
        private const string StagePrefix = "OpenMAC.Remover-";
        private const string WorkerSwitch = "--openmac-removal-worker";
        private const uint InstallerMachineContext = 4;
        private const uint NoMoreItems = 259;
        private const int UserCancelled = 1602;
        private static readonly SecurityIdentifier Administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        private static readonly SecurityIdentifier SystemAccount = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);

        [STAThread]
        private static int Main(string[] args)
        {
            var worker = args.Length == 4 && args[0] == WorkerSwitch;
            if ((!worker && args.Length != 1) ||
                !Guid.TryParseExact(args[worker ? 1 : 0], "B", out var product))
            {
                return 87;
            }

            try
            {
                var productCode = product.ToString("B").ToUpperInvariant();
                var executable = Assembly.GetExecutingAssembly().Location;
                var commonFiles = GetCommonFilesDirectory();
                var installed = Path.Combine(commonFiles, "OpenMAC", RemoveFile);
                CheckProduct(productCode);
                if (worker)
                {
                    ValidateStagedWorker(executable, commonFiles);
                    WaitForLauncher(args[2], args[3], installed);
                    CheckProduct(productCode);
                    return WindowsInstallerUi.Remove(productCode);
                }

                ValidateInstalledLauncher(executable, installed);
                if (!IsAdministrator())
                {
                    // Keep the installed launcher out of the removal transaction once the
                    // elevated instance starts. It will hand off to an isolated copy.
                    using var elevated = Process.Start(new ProcessStartInfo(installed, productCode)
                    {
                        UseShellExecute = true,
                        Verb = "runas",
                    }) ?? throw new InvalidOperationException("Unable to start the OpenMAC removal wizard.");
                    return 0;
                }

                StartWorker(commonFiles, installed, productCode);
                return 0;
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                return UserCancelled;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is IOException ||
                ex is UnauthorizedAccessException || ex is InvalidOperationException ||
                ex is System.Security.SecurityException || ex is Win32Exception)
            {
                MessageBoxW(IntPtr.Zero, ex.Message, "OpenMAC Uninstaller", 0x10);
                return 1;
            }
        }

        private static bool IsAdministrator()
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }

        private static string GetCommonFilesDirectory()
        {
            var folder = Environment.Is64BitOperatingSystem
                ? Environment.SpecialFolder.CommonProgramFilesX86
                : Environment.SpecialFolder.CommonProgramFiles;
            var path = Environment.GetFolderPath(folder);
            if (string.IsNullOrEmpty(path))
            {
                throw new InvalidOperationException("Windows could not resolve the Common Files directory.");
            }
            RequireOrdinaryPath(path, true);
            return path;
        }

        private static void ValidateInstalledLauncher(string executable, string expectedPath)
        {
            if (!string.Equals(executable, expectedPath, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Run the removal wizard from the installed OpenMAC entry.");
            }
            RequireOrdinaryPath(Path.GetDirectoryName(expectedPath)!, true);
            RequireOrdinaryPath(expectedPath, false);
        }

        private static void ValidateStagedWorker(string executable, string commonFiles)
        {
            var stage = Path.GetDirectoryName(executable)!;
            var name = Path.GetFileName(stage);
            if (!IsAdministrator() || !string.Equals(Path.GetDirectoryName(stage), commonFiles, StringComparison.OrdinalIgnoreCase) ||
                !name.StartsWith(StagePrefix, StringComparison.Ordinal) ||
                !Guid.TryParseExact(name.Substring(StagePrefix.Length), "N", out _) ||
                !string.Equals(Path.GetFileName(executable), RemoveFile, StringComparison.OrdinalIgnoreCase))
            {
                throw new UnauthorizedAccessException("Windows did not start the removal worker in the protected staging directory.");
            }
            RequireOrdinaryPath(stage, true);
            RequireOrdinaryPath(executable, false);
            var access = Directory.GetAccessControl(stage, AccessControlSections.Access | AccessControlSections.Owner);
            if (!access.AreAccessRulesProtected || !Administrators.Equals(access.GetOwner(typeof(SecurityIdentifier))))
            {
                throw new UnauthorizedAccessException("The removal worker's staging directory does not have protected ownership.");
            }
            foreach (FileSystemAccessRule rule in access.GetAccessRules(true, true, typeof(SecurityIdentifier)))
            {
                if (rule.AccessControlType == AccessControlType.Allow &&
                    !Administrators.Equals(rule.IdentityReference) && !SystemAccount.Equals(rule.IdentityReference))
                {
                    throw new UnauthorizedAccessException("The removal worker's staging directory is accessible to another account.");
                }
            }
        }

        private static void RequireOrdinaryPath(string path, bool directory)
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReparsePoint) != 0 || ((attributes & FileAttributes.Directory) != 0) != directory)
            {
                throw new IOException("The OpenMAC removal path is redirected or has the wrong file type.");
            }
        }

        private static void CheckProduct(string product)
        {
            var possibleProduct = new StringBuilder(39);
            for (uint index = 0; ; index++)
            {
                var status = MsiEnumRelatedProductsW(UpgradeCode, 0, index, possibleProduct);
                if (status == NoMoreItems)
                {
                    break;
                }
                if (status != 0)
                {
                    throw new Win32Exception(unchecked((int)status));
                }
                if (string.Equals(product, possibleProduct.ToString(), StringComparison.OrdinalIgnoreCase))
                {
                    uint count = 0;
                    var registered = MsiGetProductInfoExW(product, null, InstallerMachineContext, "LocalPackage", null, ref count);
                    if (registered == 0 && count > 0)
                    {
                        return;
                    }
                    break;
                }
            }
            throw new InvalidOperationException("This product code is not a registered OpenMAC machine installation.");
        }

        private static void StartWorker(string commonFiles, string installed, string product)
        {
            var stage = Path.Combine(commonFiles, StagePrefix + Guid.NewGuid().ToString("N"));
            var executable = Path.Combine(stage, RemoveFile);
            var access = new DirectorySecurity();
            access.SetAccessRuleProtection(true, false);
            access.SetOwner(Administrators);
            foreach (var account in new[] { Administrators, SystemAccount })
            {
                access.AddAccessRule(new FileSystemAccessRule(account, FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            }
            Directory.CreateDirectory(stage, access);
            Process? worker = null;
            try
            {
                File.Copy(installed, executable, overwrite: false);
                ValidateStagedWorker(executable, commonFiles);
                using var current = Process.GetCurrentProcess();
                var launcherId = current.Id.ToString(CultureInfo.InvariantCulture);
                var launcherStart = current.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture);
                worker = Process.Start(new ProcessStartInfo(executable, $"{WorkerSwitch} {product} {launcherId} {launcherStart}")
                {
                    UseShellExecute = false,
                }) ?? throw new InvalidOperationException("Unable to start the isolated OpenMAC removal worker.");
                RegisterCleanup(worker, executable, stage);
            }
            catch
            {
                if (worker != null && !worker.HasExited)
                {
                    worker.Kill();
                    worker.WaitForExit();
                }
                File.Delete(executable);
                Directory.Delete(stage, recursive: false);
                throw;
            }
            finally
            {
                worker?.Dispose();
            }
        }

        private static void WaitForLauncher(string processId, string startTime, string expectedPath)
        {
            if (!int.TryParse(processId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0 ||
                !long.TryParse(startTime, NumberStyles.None, CultureInfo.InvariantCulture, out var ticks) || ticks <= 0)
            {
                throw new ArgumentException("The removal worker did not receive a valid launcher lifetime.");
            }
            Process launcher;
            try
            {
                launcher = Process.GetProcessById(id);
            }
            catch (ArgumentException)
            {
                return;
            }
            using (launcher)
            {
                try
                {
                    // PID reuse is possible after the installed launcher has already exited.
                    if (launcher.HasExited || launcher.StartTime.ToUniversalTime().Ticks != ticks)
                    {
                        return;
                    }
                    if (!string.Equals(launcher.MainModule?.FileName, expectedPath, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new UnauthorizedAccessException("The removal worker was not started by the installed OpenMAC launcher.");
                    }
                    if (!launcher.WaitForExit(15000))
                    {
                        throw new InvalidOperationException("The OpenMAC removal launcher did not exit.");
                    }
                }
                catch (InvalidOperationException) when (launcher.HasExited) { }
                catch (Win32Exception) when (launcher.HasExited) { }
            }
        }

        private static void RegisterCleanup(Process worker, string executable, string stage)
        {
            // An executable cannot reliably delete its running image on Windows. Ask the
            // system shell to wait for this exact worker and remove only its two staging paths.
            var workerId = worker.Id.ToString(CultureInfo.InvariantCulture);
            var workerStart = worker.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture);
            const string stagedFile = "OPENMAC_REMOVAL_STAGE_FILE";
            const string stagedFolder = "OPENMAC_REMOVAL_STAGE_FOLDER";
            var script = $"try {{ $p = [System.Diagnostics.Process]::GetProcessById({workerId}); " +
                $"if ($p.StartTime.ToUniversalTime().Ticks -eq [long]{workerStart}) {{ $p.WaitForExit() }} " +
                $"}} catch [System.ArgumentException] {{}} finally {{ [System.IO.File]::Delete($env:{stagedFile}); " +
                $"[System.IO.Directory]::Delete($env:{stagedFolder}, $false) }}";
            var shell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
            var start = new ProcessStartInfo(shell, "-NoLogo -NoProfile -NonInteractive -Command -")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
            };
            start.EnvironmentVariables[stagedFile] = executable;
            start.EnvironmentVariables[stagedFolder] = stage;
            using var cleanup = Process.Start(start) ?? throw new InvalidOperationException("Unable to start the OpenMAC removal cleanup.");
            cleanup.StandardInput.WriteLine(script);
            cleanup.StandardInput.Close();
        }

        [DllImport("msi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern uint MsiEnumRelatedProductsW(string upgradeCode, uint reserved, uint index, StringBuilder productCode);

        [DllImport("msi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern uint MsiGetProductInfoExW(string productCode, string? userSid, uint context,
            string property, StringBuilder? value, ref uint characters);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int MessageBoxW(IntPtr owner, string message, string caption, uint type);
    }
}
