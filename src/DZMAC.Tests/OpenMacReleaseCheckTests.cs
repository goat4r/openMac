using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using Dzmac.Core;

namespace Dzmac.Tests;

[TestClass]
public class OpenMacReleaseCheckTests
{
    private static readonly Uri Latest = new Uri("https://api.github.com/repos/goat4r/openMac/releases/latest");
    private static readonly Version Installed = new Version(1, 2, 0, 0);
    private const string Page = "https://github.com/goat4r/openMac/releases/tag/v1.3.0";
    private const string Setup = "https://github.com/goat4r/openMac/releases/download/v1.3.0/OpenMAC.Setup.exe";
    private readonly OpenMacReleaseCheck _check = new OpenMacReleaseCheck();

    private static string Release(string tag = "v1.3.0", string? setup = Setup, string page = Page, string assetName = "OpenMAC.Setup.exe")
    {
        var assets = setup is null ? "[]"
            : $"[{{\"name\":\"OpenMAC.msi\",\"browser_download_url\":\"https://github.com/goat4r/openMac/releases/download/{tag}/OpenMAC.msi\"}},"
              + $"{{\"name\":\"{assetName}\",\"browser_download_url\":\"{setup}\"}}]";
        return $"{{\"tag_name\":\"{tag}\",\"name\":\"OpenMAC {tag}\",\"draft\":false,\"prerelease\":false,"
            + $"\"html_url\":\"{page}\",\"body\":\"Notes\",\"assets\":{assets}}}";
    }

    [TestMethod]
    public void Project_DerivesEveryDestinationFromTheRepository()
    {
        const string repo = OpenMacProject.DefaultRepository;
        Assert.AreEqual("goat4r/openMac", repo);
        Assert.AreEqual("https://github.com/goat4r/openMac", OpenMacProject.HomePage(repo).AbsoluteUri);
        Assert.AreEqual("https://github.com/goat4r/openMac/releases", OpenMacProject.ReleasesPage(repo).AbsoluteUri);
        Assert.AreEqual("https://github.com/goat4r/openMac/issues", OpenMacProject.IssuesPage(repo).AbsoluteUri);
        Assert.AreEqual(Latest, OpenMacProject.LatestReleaseApi(repo));
        Assert.AreEqual(repo, OpenMacProject.Repository);
        Assert.IsFalse(OpenMacProject.IsValidRepository("goat4r/openMac/extra"));
        Assert.IsFalse(OpenMacProject.IsValidRepository("https://github.com/goat4r/openMac"));
        Assert.IsFalse(OpenMacProject.IsValidRepository("goat4r/.."));
    }

    [TestMethod]
    public async Task CheckAsync_ReportsNewerReleaseWithPageAndSetupAsset()
    {
        using var client = new HttpClient(new RequestHandler(request =>
        {
            Assert.AreEqual(Latest, request.RequestUri);
            Assert.AreEqual("application/vnd.github+json", request.Headers.Accept.Single().MediaType);
            Assert.AreEqual($"OpenMAC/{OpenMacReleaseCheck.InstalledVersion}", request.Headers.UserAgent.ToString());
            Assert.IsNull(request.Headers.CacheControl);
            return Ok(Release());
        }));
        var result = await _check.CheckAsync(client, Latest, Installed);
        Assert.IsTrue(result.ReleaseAvailable);
        var release = result.Update;
        Assert.IsNotNull(release);
        Assert.AreEqual(new Version(1, 3, 0, 0), release.Value.Version);
        Assert.AreEqual(Page, release.Value.Page.AbsoluteUri);
        Assert.AreEqual(Setup, release.Value.Setup?.AbsoluteUri);
    }

    [TestMethod]
    public async Task CheckAsync_ReturnsNoUpdateForTheSameVersion()
    {
        var installed = OpenMacReleaseCheck.InstalledVersion;
        var metadata = System.Diagnostics.FileVersionInfo.GetVersionInfo(typeof(OpenMacReleaseCheck).Assembly.Location);
        Assert.AreEqual(new Version(metadata.FileMajorPart, metadata.FileMinorPart,
            metadata.FileBuildPart, metadata.FilePrivatePart), installed);
        using var client = new HttpClient(new RequestHandler(_ => Ok(Release($"v{installed}"))));
        var result = await _check.CheckAsync(client, Latest, installed);
        Assert.IsTrue(result.ReleaseAvailable);
        Assert.IsNull(result.Update);
        using var shortTag = new HttpClient(new RequestHandler(_ => Ok(Release("1.2.0"))));
        Assert.IsNull((await _check.CheckAsync(shortTag, Latest, Installed)).Update);
    }

    [TestMethod]
    public async Task CheckAsync_ReturnsNoUpdateForAnOlderRelease()
    {
        using var client = new HttpClient(new RequestHandler(_ => Ok(Release("v1.1.9"))));
        var result = await _check.CheckAsync(client, Latest, Installed);
        Assert.IsTrue(result.ReleaseAvailable);
        Assert.IsNull(result.Update);
    }

    [DataTestMethod]
    [DataRow("v1.3.0", "1.3.0.0")]
    [DataRow("V1.3", "1.3.0.0")]
    [DataRow("1.3.0.7", "1.3.0.7")]
    [DataRow("v2.0.1.4", "2.0.1.4")]
    public async Task CheckAsync_AcceptsVersionTagsWithOrWithoutLeadingV(string tag, string expected)
    {
        using var client = new HttpClient(new RequestHandler(_ => Ok(Release(tag, setup: null))));
        var release = (await _check.CheckAsync(client, Latest, Installed)).Update;
        Assert.AreEqual(Version.Parse(expected), release?.Version);
    }

    [DataTestMethod]
    [DataRow("release-1.3")]
    [DataRow("v1.3.0-beta")]
    [DataRow("v1")]
    [DataRow("")]
    public async Task CheckAsync_RejectsTagsThatAreNotVersions(string tag)
    {
        using var client = new HttpClient(new RequestHandler(_ => Ok(Release(tag))));
        await Assert.ThrowsExceptionAsync<InvalidDataException>(() => _check.CheckAsync(client, Latest, Installed));
    }

    [TestMethod]
    public async Task CheckAsync_ReportsMissingRepositoryOrReleaseAsUnavailable()
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var cache = Path.Combine(directory, "release-cache.json");
        try
        {
            using var first = new HttpClient(new RequestHandler(_ => Ok(Release(), etag: "\"a\"")));
            var check = new OpenMacReleaseCheck(cache);
            Assert.IsNotNull((await check.CheckAsync(first, Latest, Installed)).Update);
            Assert.IsTrue(File.Exists(cache));

            using var missing = new HttpClient(new RequestHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)
                { Content = new StringContent("{\"message\":\"Not Found\"}") }));
            var automatic = await check.CheckAsync(missing, Latest, Installed);
            Assert.IsFalse(automatic.ReleaseAvailable);
            Assert.IsNull(automatic.Update);
            var manual = await check.CheckAsync(missing, Latest, Installed, revalidate: false);
            Assert.IsFalse(manual.ReleaseAvailable);
            Assert.IsNull(manual.Update);
            Assert.IsFalse(File.Exists(cache));
        }
        finally
        {
            File.Delete(cache);
            if (Directory.Exists(directory)) Directory.Delete(directory);
        }
    }

    [TestMethod]
    public async Task CheckAsync_FallsBackToReleasePageWhenSetupAssetIsMissing()
    {
        using var client = new HttpClient(new RequestHandler(_ => Ok(Release(assetName: "OpenMAC-portable.zip"))));
        var release = (await _check.CheckAsync(client, Latest, Installed)).Update;
        Assert.IsNotNull(release);
        Assert.IsNull(release.Value.Setup);
        Assert.AreEqual(Page, release.Value.Page.AbsoluteUri);
    }

    [DataTestMethod]
    [DataRow("http://github.com/goat4r/openMac/releases/download/v1.3.0/OpenMAC.Setup.exe")]
    [DataRow("https://example.com/goat4r/openMac/releases/download/v1.3.0/OpenMAC.Setup.exe")]
    [DataRow("https://github.com:8443/goat4r/openMac/releases/download/v1.3.0/OpenMAC.Setup.exe")]
    [DataRow("https://github.com/goat4r/openMac/releases/download/v1.3.0/setup.cmd")]
    [DataRow("https://user@objects.githubusercontent.com/OpenMAC.Setup.exe")]
    public async Task CheckAsync_RejectsUnexpectedSetupAssetUrl(string setup)
    {
        using var client = new HttpClient(new RequestHandler(_ => Ok(Release(setup: setup))));
        await Assert.ThrowsExceptionAsync<InvalidDataException>(() => _check.CheckAsync(client, Latest, Installed));
    }

    [TestMethod]
    public async Task CheckAsync_AcceptsGitHubAssetStorageHost()
    {
        const string storage = "https://objects.githubusercontent.com/github-production-release-asset/1/OpenMAC.Setup.exe";
        using var client = new HttpClient(new RequestHandler(_ => Ok(Release(setup: storage))));
        Assert.AreEqual(storage, (await _check.CheckAsync(client, Latest, Installed)).Update?.Setup?.AbsoluteUri);
    }

    [DataTestMethod]
    [DataRow("http://github.com/goat4r/openMac/releases/tag/v1.3.0")]
    [DataRow("https://example.com/goat4r/openMac/releases/tag/v1.3.0")]
    public async Task CheckAsync_RejectsReleasePageOutsideGitHub(string page)
    {
        using var client = new HttpClient(new RequestHandler(_ => Ok(Release(page: page))));
        await Assert.ThrowsExceptionAsync<InvalidDataException>(() => _check.CheckAsync(client, Latest, Installed));
    }

    [DataTestMethod]
    [DataRow("http://api.github.com/repos/goat4r/openMac/releases/latest")]
    [DataRow("https://example.com/repos/goat4r/openMac/releases/latest")]
    [DataRow("https://api.github.com/repos/goat4r/openMac/releases")]
    [DataRow("https://api.github.com/repos/goat4r/openMac/releases/latest?per_page=1")]
    public async Task CheckAsync_RejectsReleaseSourceOtherThanGitHubLatestRelease(string source)
    {
        using var client = new HttpClient(new RequestHandler(_ => throw new AssertFailedException("No request expected.")));
        await Assert.ThrowsExceptionAsync<InvalidDataException>(() => _check.CheckAsync(client, new Uri(source), Installed));
    }

    [TestMethod]
    public async Task CheckAsync_RejectsRedirectAndRateLimitResponses()
    {
        using var redirect = new HttpClient(new RequestHandler(_ => new HttpResponseMessage(HttpStatusCode.MovedPermanently)));
        await Assert.ThrowsExceptionAsync<HttpRequestException>(() => _check.CheckAsync(redirect, Latest, Installed));
        using var limited = new HttpClient(new RequestHandler(_ => new HttpResponseMessage(HttpStatusCode.Forbidden)));
        await Assert.ThrowsExceptionAsync<HttpRequestException>(() => _check.CheckAsync(limited, Latest, Installed));
    }

    [DataTestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task CheckAsync_AutomaticCheckReusesCachedReleaseOn304(bool useTag)
    {
        var date = new DateTimeOffset(2026, 12, 1, 11, 0, 0, TimeSpan.Zero);
        int calls = 0;
        using var client = new HttpClient(new RequestHandler(request =>
        {
            Assert.AreEqual(Latest, request.RequestUri);
            if (++calls == 1)
            {
                Assert.IsNull(request.Headers.IfModifiedSince);
                Assert.AreEqual(0, request.Headers.IfNoneMatch.Count);
                var response = Ok(Release());
                response.Content.Headers.LastModified = date;
                if (useTag) response.Headers.ETag = new EntityTagHeaderValue("\"release-1\"", true);
                response.Headers.Vary.Add("Accept");
                response.Headers.Vary.Add("Accept-Encoding");
                return response;
            }
            if (useTag) Assert.AreEqual("\"release-1\"", request.Headers.IfNoneMatch.Single().Tag);
            else Assert.AreEqual(date, request.Headers.IfModifiedSince);
            return new HttpResponseMessage(HttpStatusCode.NotModified);
        }));
        var first = await _check.CheckAsync(client, Latest, Installed);
        var second = await _check.CheckAsync(client, Latest, Installed);
        Assert.AreEqual(Setup, first.Update?.Setup?.AbsoluteUri);
        Assert.AreEqual(first.Update, second.Update);
        var current = await _check.CheckAsync(client, Latest, new Version(1, 3, 0, 0));
        Assert.IsTrue(current.ReleaseAvailable);
        Assert.IsNull(current.Update);
        Assert.AreEqual(3, calls);
    }

    [DataTestMethod]
    [DataRow("no validator")]
    [DataRow("no-store")]
    [DataRow("vary")]
    [DataRow("invalid release")]
    public async Task CheckAsync_Rejects304WithoutReusableRepresentation(string reason)
    {
        bool initial = true;
        using var client = new HttpClient(new RequestHandler(request =>
        {
            Assert.IsNull(request.Headers.IfModifiedSince);
            Assert.AreEqual(0, request.Headers.IfNoneMatch.Count);
            if (!initial) return new HttpResponseMessage(HttpStatusCode.NotModified);
            initial = false;
            var response = Ok(reason == "invalid release" ? "{}" : Release());
            if (reason != "no validator") response.Headers.ETag = new EntityTagHeaderValue("\"one\"");
            if (reason == "no-store") response.Headers.CacheControl = new CacheControlHeaderValue { NoStore = true };
            if (reason == "vary") response.Headers.Vary.Add("*");
            return response;
        }));
        if (reason == "invalid release")
            await Assert.ThrowsExceptionAsync<InvalidDataException>(() => _check.CheckAsync(client, Latest, Installed));
        else
            await _check.CheckAsync(client, Latest, Installed);
        await Assert.ThrowsExceptionAsync<HttpRequestException>(() => _check.CheckAsync(client, Latest, Installed));
    }

    [TestMethod]
    public async Task CheckAsync_RejectsDifferentTagOn304AndClearsCache()
    {
        int count = 0;
        using var client = new HttpClient(new RequestHandler(request =>
        {
            ++count;
            Assert.AreEqual(count == 2 ? 1 : 0, request.Headers.IfNoneMatch.Count);
            var response = count == 1 ? Ok(Release()) : new HttpResponseMessage(HttpStatusCode.NotModified);
            response.Headers.ETag = new EntityTagHeaderValue(count == 1 ? "\"old\"" : "\"different\"");
            return response;
        }));
        await _check.CheckAsync(client, Latest, Installed);
        await Assert.ThrowsExceptionAsync<InvalidDataException>(() => _check.CheckAsync(client, Latest, Installed));
        await Assert.ThrowsExceptionAsync<HttpRequestException>(() => _check.CheckAsync(client, Latest, Installed));
    }

    [DataTestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task CheckAsync_RevalidatesAfterRestartAndRemovesNoStoreCache(bool useTag)
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var cache = Path.Combine(directory, "release-cache.json");
        var date = new DateTimeOffset(2026, 12, 1, 11, 0, 0, TimeSpan.Zero);
        var tag = new EntityTagHeaderValue("\"first-release\"");
        try
        {
            using var initial = new HttpClient(new RequestHandler(request =>
            {
                Assert.IsNull(request.Headers.IfModifiedSince);
                Assert.AreEqual(0, request.Headers.IfNoneMatch.Count);
                var response = Ok(Release());
                if (useTag) response.Headers.ETag = tag;
                else response.Content.Headers.LastModified = date;
                return response;
            }));
            var offered = await new OpenMacReleaseCheck(cache).CheckAsync(initial, Latest, Installed);
            Assert.IsTrue(File.Exists(cache));

            using var revalidate = new HttpClient(new RequestHandler(request =>
            {
                if (useTag) Assert.AreEqual(tag, request.Headers.IfNoneMatch.Single());
                else Assert.AreEqual(date, request.Headers.IfModifiedSince);
                var response = new HttpResponseMessage(HttpStatusCode.NotModified);
                response.Headers.CacheControl = new CacheControlHeaderValue { NoStore = true };
                return response;
            }));
            Assert.AreEqual(offered, await new OpenMacReleaseCheck(cache).CheckAsync(revalidate, Latest, Installed));
            Assert.IsFalse(File.Exists(cache));

            using var uncached = new HttpClient(new RequestHandler(request =>
            {
                Assert.IsNull(request.Headers.IfModifiedSince);
                Assert.AreEqual(0, request.Headers.IfNoneMatch.Count);
                return new HttpResponseMessage(HttpStatusCode.NotModified);
            }));
            await Assert.ThrowsExceptionAsync<HttpRequestException>(() =>
                new OpenMacReleaseCheck(cache).CheckAsync(uncached, Latest, Installed));
        }
        finally
        {
            File.Delete(cache);
            if (Directory.Exists(directory)) Directory.Delete(directory);
        }
    }

    [TestMethod]
    public async Task CheckAsync_ManualCheckSendsNoCacheWithoutValidators()
    {
        int count = 0;
        using var client = new HttpClient(new RequestHandler(request =>
        {
            Assert.AreEqual(0, request.Headers.IfNoneMatch.Count);
            Assert.IsNull(request.Headers.IfModifiedSince);
            bool automatic = ++count == 1;
            Assert.AreEqual(!automatic, request.Headers.CacheControl?.NoCache == true);
            var response = Ok(Release(automatic ? "v1.3.0" : "v1.4.0"));
            response.Headers.ETag = new EntityTagHeaderValue("\"from-origin\"");
            return response;
        }));
        var first = await _check.CheckAsync(client, Latest, Installed);
        var manual = await _check.CheckAsync(client, Latest, Installed, revalidate: false);
        Assert.AreEqual(new Version(1, 3, 0, 0), first.Update?.Version);
        Assert.AreEqual(new Version(1, 4, 0, 0), manual.Update?.Version);
    }

    [TestMethod]
    public async Task CheckAsync_ReportsAnUnsupportedResponseEncodingAsInvalidData()
    {
        using var client = new HttpClient(new RequestHandler(_ =>
        {
            var response = Ok("{}");
            response.Content.Headers.ContentType!.CharSet = "unsupported-openmac-test-encoding";
            return response;
        }));
        await Assert.ThrowsExceptionAsync<InvalidDataException>(() => _check.CheckAsync(client, Latest, Installed));
    }

    [TestMethod]
    public async Task PreviewUpdateReadsTheReleaseAndVerifiesRedirectedDownloadsIndependently()
    {
        var payload = new byte[] { 1, 2, 3, 4 };
        var hash = OpenMacUpdater.Sha256Hex(payload);
        var asset = new Uri("https://release-assets.githubusercontent.com/example");
        var requests = 0;
        using var client = new HttpClient(new RequestHandler(request =>
        {
            requests++;
            if (request.RequestUri == Latest) return Ok(Release());
            if (request.RequestUri == OpenMacUpdater.ChecksumsUrlFor(new Uri(Setup)))
                return Ok("\uFEFF" + hash + "  OpenMAC.Setup.exe\r\n");
            if (request.RequestUri == new Uri(Setup))
                return new HttpResponseMessage(HttpStatusCode.Redirect) { Headers = { Location = asset } };
            Assert.AreEqual(asset, request.RequestUri);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) };
        }));
        var update = (await _check.CheckAsync(client, Latest, Installed)).Update!.Value;
        var first = await OpenMacUpdater.DownloadVerifiedSetupAsync(client, update.Setup!, update.Version);
        try
        {
            var second = await OpenMacUpdater.DownloadVerifiedSetupAsync(client, update.Setup!, update.Version);
            try
            {
                Assert.AreNotEqual(first, second);
                CollectionAssert.AreEqual(payload, File.ReadAllBytes(first));
                CollectionAssert.AreEqual(payload, File.ReadAllBytes(second));
                Assert.AreEqual(7, requests);
            }
            finally { File.Delete(second); }
        }
        finally { File.Delete(first); }
    }

    [TestMethod]
    public async Task PreviewUpdateRejectsMissingConflictingTruncatedAndMismatchedContent()
    {
        var payload = new byte[] { 1, 2, 3, 4 };
        var good = OpenMacUpdater.Sha256Hex(payload) + "  OpenMAC.Setup.exe";
        var bad = new string('0', 64) + "  OpenMAC.Setup.exe";
        foreach (var listing in new[] { "missing", bad, good + "\n" + bad, good, OpenMacUpdater.Sha256Hex(Array.Empty<byte>()) + "  OpenMAC.Setup.exe" })
        {
            using var client = new HttpClient(new RequestHandler(request =>
            {
                if (request.RequestUri != new Uri(Setup)) return Ok(listing);
                var content = new ByteArrayContent(listing == bad || listing == good ? payload : Array.Empty<byte>());
                if (listing == good) content.Headers.ContentLength = 100;
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
            }));
            await Assert.ThrowsExceptionAsync<InvalidDataException>(() =>
                OpenMacUpdater.DownloadVerifiedSetupAsync(client, new Uri(Setup), Installed));
        }
        Assert.ThrowsException<InvalidDataException>(() => OpenMacUpdater.FindChecksum(good + "\n" + bad, "OpenMAC.Setup.exe"));
        Assert.IsNull(OpenMacUpdater.FindChecksum(good.Replace("  ", ""), "OpenMAC.Setup.exe"));
    }

    [TestMethod]
    public async Task PreviewUpdateBoundsRedirectsAndHonorsCancellation()
    {
        foreach (var location in new[] { "https://example.com/other", Setup })
        {
            var requests = 0;
            using var client = new HttpClient(new RequestHandler(_ =>
            {
                requests++;
                return new HttpResponseMessage(HttpStatusCode.Redirect) { Headers = { Location = new Uri(location) } };
            }));
            await Assert.ThrowsExceptionAsync<InvalidDataException>(() =>
                OpenMacUpdater.DownloadVerifiedSetupAsync(client, new Uri(Setup), Installed));
            Assert.AreEqual(location == Setup ? 6 : 1, requests);
        }
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        using var offline = new HttpClient(new RequestHandler(_ => Ok("ignored")));
        try
        {
            await OpenMacUpdater.DownloadVerifiedSetupAsync(offline, new Uri(Setup), Installed, cancellationToken: cancelled.Token);
            Assert.Fail("A cancelled update was accepted.");
        }
        catch (OperationCanceledException) { }
    }

    private static HttpResponseMessage Ok(string body, string? etag = null)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) };
        if (etag != null) response.Headers.ETag = new EntityTagHeaderValue(etag);
        return response;
    }

    private sealed class RequestHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;
        internal RequestHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(_respond(request));
    }
}
