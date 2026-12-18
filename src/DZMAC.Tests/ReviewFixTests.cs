using System.Net;
using System.Net.Http;
using Dzmac.Cli.Commands;
using Dzmac.Core;

namespace Dzmac.Tests;

[TestClass]
[DoNotParallelize]
public class ReviewFixTests
{
    private sealed class Handler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;

        public Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(_respond(request));
    }

    private static async Task<string> DownloadAsync(byte[] payload)
    {
        var setup = new Uri("https://github.com/goat4r/openMac/releases/download/v9.9.9/OpenMAC.Setup.exe");
        var hash = OpenMacUpdater.Sha256Hex(payload);
        using var client = new HttpClient(new Handler(request => request.RequestUri == OpenMacUpdater.ChecksumsUrlFor(setup)
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(hash + "  OpenMAC.Setup.exe\n") }
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) }));
        return await OpenMacUpdater.DownloadVerifiedSetupAsync(client, setup, new Version(9, 9, 9));
    }

    [TestMethod]
    public async Task UpdaterRunsOnlyTheFileItVerifiedAndHoldsItWhileStarting()
    {
        var started = new List<string>();
        var original = OpenMacUpdater.StartProcess;
        OpenMacUpdater.StartProcess = path =>
        {
            // While the setup is being started nobody may replace or delete it.
            Assert.ThrowsException<IOException>(() => File.WriteAllText(path, "swapped"));
            Assert.ThrowsException<IOException>(() => File.Delete(path));
            started.Add(path);
        };
        try
        {
            var unknown = Path.Combine(Path.GetTempPath(), "openmac-not-downloaded.exe");
            Assert.ThrowsException<InvalidDataException>(() => OpenMacUpdater.RunSetup(unknown));

            var good = await DownloadAsync(new byte[] { 1, 2, 3, 4 });
            var swapped = await DownloadAsync(new byte[] { 5, 6, 7, 8 });
            try
            {
                OpenMacUpdater.RunSetup(good);
                CollectionAssert.AreEqual(new[] { Path.GetFullPath(good) }, started);

                File.WriteAllBytes(swapped, new byte[] { 9, 9, 9, 9 });
                var ex = Assert.ThrowsException<InvalidDataException>(() => OpenMacUpdater.RunSetup(swapped));
                StringAssert.Contains(ex.Message, "changed after it was verified");
                Assert.AreEqual(1, started.Count);
            }
            finally
            {
                File.Delete(good);
                File.Delete(swapped);
            }
        }
        finally
        {
            OpenMacUpdater.StartProcess = original;
        }
    }

    [TestMethod]
    public void PresetAddressesNeedARealPrefixAndAUsableFirstOctet()
    {
        foreach (var bad in new[] { "192.0.2.10/0", "192.0.2.10/0.0.0.0" })
        {
            Assert.ThrowsException<UsageException>(() => PresetEditor.Entries(bad, false, true), bad);
        }

        Assert.ThrowsException<UsageException>(() => PresetEditor.Entries("2001:db8::10/0", true, true));
        Assert.ThrowsException<UsageException>(() => PresetEditor.ParseIp("0.1.2.3", false));
        Assert.ThrowsException<UsageException>(() => PresetEditor.Entries("0.1.2.3/24", false, true));

        Assert.AreEqual(24, PresetEditor.Entries("192.0.2.10/255.255.255.0", false, true).Single().Value);
        Assert.AreEqual(64, PresetEditor.Entries("2001:db8::10/64", true, true).Single().Value);
        Assert.AreEqual(0, PresetEditor.Entries("192.0.2.1/0", false, false).Single().Value, "a gateway metric of 0 means automatic");
    }

    [TestMethod]
    public void ResultFileIsStillRefusedForUnelevatedCallers()
    {
        var elevated = CliContext.IsElevatedCheck;
        CliContext.IsElevatedCheck = () => false;
        try
        {
            using var output = new StringWriter();
            using var error = new StringWriter();
            var name = Path.Combine(Path.GetTempPath(), "openmac-" + Guid.NewGuid().ToString("N") + ".txt");
            Assert.AreEqual(ExitCodes.Usage, CommandRouter.Run(new[] { "version", "--result-file", name }, output, error));
            Assert.IsFalse(File.Exists(name));
        }
        finally
        {
            CliContext.IsElevatedCheck = elevated;
        }
    }

    [TestMethod]
    public void DryRunPreviewsKeepTheirCapitals()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.AreEqual(0, CommandRouter.Run(new[] { "rule", "add", "home", "--adapter", "kind:wifi", "--ssid", "Home Net", "--stable", "--dry-run" }, output, error));
        StringAssert.Contains(output.ToString(), "\"Home Net\"");
    }
}
