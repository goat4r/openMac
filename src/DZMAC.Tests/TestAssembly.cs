using System.Diagnostics;
using System.Windows.Forms;
using Dzmac.Forms;

namespace Dzmac.Tests;

[TestClass]
public sealed class TestAssembly
{
    private static string? _failure;

    [AssemblyInitialize]
    public static void Initialize(TestContext context)
    {
        // The computer running the tests may itself use dark Windows colours.
        DesktopTheme.WindowsColorsAreDark = () => false;
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        Application.ThreadException += (_, e) => Record(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Record(e.ExceptionObject);
    }

    private static void Record(object exception)
    {
        var message = $"Unhandled exception in test process: {exception}";
        Interlocked.CompareExchange(ref _failure, message, null);
        // A terminating AppDomain won't reach cleanup or flush MSTest's captured output.
        using var error = new StreamWriter(Console.OpenStandardError());
        error.WriteLine(message);
    }

    [AssemblyCleanup]
    public static void Cleanup()
    {
        if (_failure != null) Assert.Fail(_failure);
    }
}

// Both the one-argument exception mode and ThreadException are thread-local on .NET Framework.
// STATestMethod runs initialization, the test and cleanup together on its own STA thread.
public abstract class WinFormsTest
{
    private Exception? _failure;

    [TestInitialize]
    public void WatchUiThread() => Application.ThreadException += Record;

    private void Record(object sender, ThreadExceptionEventArgs e)
    {
        // Throwing through a nested native window callback can abort the process on x64.
        _failure ??= e.Exception;
    }

    [TestCleanup]
    public void CheckUiThread()
    {
        Application.ThreadException -= Record;
        if (_failure != null) Assert.Fail($"Unhandled WinForms exception: {_failure}");
    }
}

[TestClass]
public class WinFormsExceptionTests : WinFormsTest
{
    [STATestMethod]
    public void ThrowingMessageHandlerFailsTheTestWithItsStack()
    {
        const string probe = "DZMAC_TEST_THROW_ON_MESSAGE";
        if (Environment.GetEnvironmentVariable(probe) == "1")
        {
            using var form = new Form();
            _ = form.Handle;
            form.BeginInvoke(new MethodInvoker(ThrowFromMessage));
            Application.DoEvents();
            return;
        }

        // Run only this case in a child so even a modal exception dialog has a hard deadline.
        var type = typeof(WinFormsExceptionTests);
        var test = $"{type.FullName}.{nameof(ThrowingMessageHandlerFailsTheTestWithItsStack)}";
        var start = new ProcessStartInfo(type.Assembly.Location, $"--filter FullyQualifiedName={test} --no-ansi --no-progress")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        start.EnvironmentVariables[probe] = "1";
        using var child = Process.Start(start);
        var output = child.StandardOutput.ReadToEndAsync();
        var error = child.StandardError.ReadToEndAsync();
        // Includes cold launch of the entire test runner on busy build machines.
        const int timeoutSeconds = 30;
        if (!child.WaitForExit(timeoutSeconds * 1000))
        {
            child.Kill();
            Assert.Fail($"The failing WinForms test did not exit within {timeoutSeconds} seconds.");
        }
        var report = output.GetAwaiter().GetResult() + error.GetAwaiter().GetResult();
        Assert.AreEqual(2, child.ExitCode, report);
        StringAssert.Contains(report, "Unhandled WinForms exception: System.InvalidOperationException: UI probe");
        StringAssert.Contains(report, nameof(ThrowFromMessage));
    }

    private static void ThrowFromMessage() => throw new InvalidOperationException("UI probe");
}
