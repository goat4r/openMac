using System;
using System.ComponentModel;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Dzmac.Core
{
    /// <summary>OpenMAC's name, window captions and links.</summary>
    internal static class AppIdentity
    {
        public const string AppTitle = "OpenMAC";
        public const string ErrorSource = "OpenMAC";
        public static readonly Version Version = typeof(AppIdentity).Assembly.GetName().Version ?? new Version(1, 3, 0);
        public static string VersionText => $"{Version.Major}.{Version.Minor}.{Version.Build}";
        public static string AppTitleVersion => $"{AppTitle} v{Version.Major}.{Version.Minor}";
        public static string MainWindowTitle => $"{AppTitle} v{VersionText} - MAC address changer";
        public static string ReportHeader => $"{AppTitle} v{VersionText}";
        public static string AboutCaption => "About " + AppTitle;
        public static string RepositoryUrl => "https://github.com/" + OpenMacProject.Repository;
        public static string ReleasesUrl => RepositoryUrl + "/releases";
        public static string IssuesUrl => RepositoryUrl + "/issues";
        public static string WhyUrl => RepositoryUrl + "#wi-fi-adapters";
        public static string UserAgent => $"{AppTitle}/{VersionText} (+{RepositoryUrl})";
    }

    /// <summary>An error OpenMAC reports to the user with a plain description.</summary>
    internal sealed class AppException : Exception
    {
        public AppException(string description, Exception? inner = null)
            : base(description, inner)
        {
        }
    }

    /// <summary>Message-box seam so CLI and GUI decisions can be tested without showing windows.</summary>
    internal interface IUserPrompt
    {
        DialogResult Show(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon,
            MessageBoxDefaultButton defaultButton = MessageBoxDefaultButton.Button1);
    }

    internal sealed class MessageBoxPrompt : IUserPrompt
    {
        private readonly IWin32Window? _owner;

        public MessageBoxPrompt(IWin32Window? owner = null) => _owner = owner;

        public DialogResult Show(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon,
            MessageBoxDefaultButton defaultButton = MessageBoxDefaultButton.Button1)
            => _owner is null
                ? Forms.AppMessageBox.Show(text, caption, buttons, icon, defaultButton)
                : Forms.AppMessageBox.Show(_owner, text, caption, buttons, icon, defaultButton);
    }

    /// <summary>OpenMAC's error dialog: a plain description of what went wrong, logged to the event log.</summary>
    internal static class AppError
    {
        public const string Title = "Error - " + AppIdentity.AppTitle;

        public static string Format(Exception exception) => Describe(exception);

        public static void Show(IUserPrompt prompt, Exception exception)
        {
            Diagnostics.Error("ui_error_shown", exception, "An error was shown to the user.");
            prompt.Show(Format(exception), Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        public static void Show(Exception exception, IWin32Window? owner = null)
            => Show(new MessageBoxPrompt(owner), exception);

        /// <summary>A sentence the user can act on, for the exception or the first one inside it.</summary>
        public static string Describe(Exception exception)
        {
            while (exception is AggregateException { InnerException: { } inner })
            {
                exception = inner;
            }

            if (IsNetworkFailure(exception))
            {
                return "OpenMAC couldn't reach the server. Check your internet connection and try again.";
            }

            return exception switch
            {
                AppException app => app.Message,
                FileNotFoundException file => $"The file was not found: {file.FileName ?? file.Message}",
                DirectoryNotFoundException => "The folder was not found. " + exception.Message,
                UnauthorizedAccessException or SecurityException
                    => "Windows denied access. Run OpenMAC as an administrator and try again.\r\n\r\n" + exception.Message,
                InvalidDataException => "The file is damaged or is not in a format OpenMAC can read.\r\n\r\n" + exception.Message,
                Win32Exception win32 => $"{win32.Message} (Windows error {win32.NativeErrorCode})",
                _ => exception.Message,
            };
        }

        internal static bool IsNetworkFailure(Exception exception)
        {
            for (Exception? current = exception; current is not null; current = current.InnerException)
            {
                if (current is WebException or HttpRequestException or TaskCanceledException)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
