using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;
using Dzmac.Cli;
using Dzmac.Cli.Commands;
using Dzmac.Core;
using Dzmac.Forms;
using Dzmac.Properties;

namespace Dzmac
{
    internal static class Program
    {
        private const uint AttachParentProcess = 0xFFFFFFFF;

        [STAThread]
        private static int Main(string[] args)
        {
            AppDomain.CurrentDomain.UnhandledException += UnhandledExceptionHandler;
            Application.ApplicationExit += ApplicationExitHandler;
            ConfigReader.Current.ValidateAndWarn();

            if (TryGetGuiLaunch(args, out var path))
            {
                return RunGui(path);
            }

            Diagnostics.Info("application_start", ("host", "cli"));
            EnsureConsole();
            return CommandRouter.IsCommand(args[0]) || args[0] == "--version" ? CommandRouter.Run(args[0] == "--version" ? new[] { "version" } : args) : CliHandler.Run(args);
        }

        internal static bool TryGetGuiLaunch(string[] args, out string? path)
        {
            path = null;
            if (args.Length == 0
                || (args.Length == 1 && (string.Equals(args[0], "-help", StringComparison.OrdinalIgnoreCase) || args[0] == "/?")))
            {
                return true;
            }

            return (args.Length == 1 && PresetOpenWindow.TryNormalizePath(args[0], out path))
                || (args.Length == 2 && string.Equals(args[0], "-o", StringComparison.OrdinalIgnoreCase)
                    && PresetOpenWindow.TryNormalizePath(args[1], out path));
        }

        private static int RunGui(string? path)
        {
            using var identity = WindowsIdentity.GetCurrent();
            var channel = "OpenMAC.PresetOpen." + identity.User!.Value;
            using var instance = new Mutex(false, @"Local\" + channel);
            var wait = Stopwatch.StartNew();
            do
            {
                if (TryOwnGuiInstance(instance))
                {
                    try
                    {
                        Diagnostics.Info("application_start", ("host", "gui"), ("source", path is null ? "launch" : "file_association"));
                        // No visual styles: the window uses the classic, unthemed controls of TMAC 6.0.7.
                        Application.SetCompatibleTextRenderingDefault(false);

                        // The splash is on screen at once; building the main window can take seconds on a cold start,
                        // so show the splash first and let the main window adopt it.
                        var splash = new SplashForm();
                        splash.Show();
                        splash.Update();
                        MainForm.StartupSplash = splash;
                        using var form = new MainForm(path);
                        using var receiver = new PresetOpenWindow(channel, form.QueuePresetOpen);
                        Application.Run(form);
                        return 0;
                    }
                    finally
                    {
                        instance.ReleaseMutex();
                    }
                }

                var window = PresetOpenWindow.Find(channel);
                if (window != IntPtr.Zero)
                {
                    if (PresetOpenWindow.TrySend(window, path))
                    {
                        return 0;
                    }

                    // If the primary exited during the handoff, the next iteration can take over.
                    if (PresetOpenWindow.Find(channel) != IntPtr.Zero)
                    {
                        break;
                    }
                }

                Thread.Sleep(50);
            }
            while (wait.ElapsedMilliseconds < 5000);

            MessageBox.Show("The existing OpenMAC window could not accept this request.", "OpenMAC", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return 1;
        }

        private static bool TryOwnGuiInstance(Mutex instance)
        {
            try
            {
                return instance.WaitOne(0);
            }
            catch (AbandonedMutexException)
            {
                return true;
            }
        }

        private static void ApplicationExitHandler(object sender, EventArgs e)
        {
            var host = GetConsoleWindow() == IntPtr.Zero ? "gui" : "cli";
            Diagnostics.Info("application_stop", ("host", host));
        }

        private static void EnsureConsole()
        {
            if (GetConsoleWindow() != IntPtr.Zero)
            {
                return;
            }

            if (!AttachConsole(AttachParentProcess))
            {
                _ = AllocConsole();
            }
        }

        // When logging is implemented, write the error to log for diagnostics and exit.
        private static void UnhandledExceptionHandler(object sender, UnhandledExceptionEventArgs args)
        {
            var exception = (Exception)args.ExceptionObject;
            Diagnostics.Error("application_unhandled_exception", exception, "Unhandled exception in host.", ("isTerminating", args.IsTerminating));

            if (GetConsoleWindow() != IntPtr.Zero)
            {
                Console.Error.WriteLine($"Unhandled exception: {exception.Message}");
                return;
            }

            _ = MessageBox.Show($"Unhandled exception caught : {exception.Message}", Resources.UnhandledException_Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AttachConsole(uint dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AllocConsole();

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetConsoleWindow();
    }
}
