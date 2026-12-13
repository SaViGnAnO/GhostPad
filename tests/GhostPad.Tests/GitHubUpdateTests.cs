using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GhostPad.Updates;
using Xunit;

namespace GhostPad.Tests;

public sealed class GitHubUpdateTests
{
    private const string Tag = "v0.2.0";
    private const string InstallerName = "GhostPad-0.2.0-win-x64-Setup.exe";
    private const string DownloadRoot = "https://github.com/SaViGnAnO/GhostPad/releases/download/v0.2.0/";
    private static readonly byte[] Payload = Encoding.ASCII.GetBytes("verified installer payload");
    private static string Checksum => Convert.ToHexString(SHA256.HashData(Payload)) + "  " + InstallerName + "\n";

    [Fact]
    public async Task NewerStableReleaseDownloadsOnlyAfterChecksumVerification()
    {
        using var http = CreateHttp(ReleaseJson(), Checksum, Payload);
        var client = new GitHubUpdateClient(http);
        var update = await client.CheckAsync(new(0, 1, 0));
        Assert.NotNull(update);
        Assert.Equal(new Version(0, 2, 0), update.Version);
        var folder = CreateFolder();
        try
        {
            var path = await client.DownloadAsync(update, folder);
            Assert.Equal(Payload, await File.ReadAllBytesAsync(path));
            Assert.Equal(InstallerName, Path.GetFileName(path));
            Assert.False(File.Exists(path + ".partial"));
            File.Delete(path);
        }
        finally { Directory.Delete(folder); }
    }

    [Theory]
    [InlineData("0.2.0")]
    [InlineData("0.3.0")]
    public async Task CurrentOrOlderReleaseDoesNotOfferAnUpdate(string current)
    {
        using var http = CreateHttp(ReleaseJson(), Checksum, Payload);
        Assert.Null(await new GitHubUpdateClient(http).CheckAsync(Version.Parse(current)));
    }

    [Theory]
    [InlineData("v0.2")]
    [InlineData("v0.2.0-beta.1")]
    [InlineData("v00.2.0")]
    [InlineData("v65536.2.0")]
    public async Task InvalidVersionTagsAreRejected(string tag)
    {
        using var http = CreateHttp(ReleaseJson(tag: tag), Checksum, Payload);
        await Assert.ThrowsAsync<InvalidDataException>(() => new GitHubUpdateClient(http).CheckAsync(new(0, 1, 0)));
    }

    [Theory]
    [InlineData("https://example.com/setup.exe", 26)]
    [InlineData(DownloadRoot + InstallerName, 536870913)]
    public async Task UnexpectedAssetLocationOrOversizedInstallerIsRejected(string url, long size)
    {
        using var http = CreateHttp(ReleaseJson(url: url, size: size), Checksum, Payload);
        await Assert.ThrowsAsync<InvalidDataException>(() => new GitHubUpdateClient(http).CheckAsync(new(0, 1, 0)));
    }

    [Fact]
    public async Task MissingChecksumAssetIsRejected()
    {
        using var http = CreateHttp(ReleaseJson(includeChecksum: false), Checksum, Payload);
        await Assert.ThrowsAsync<InvalidDataException>(() => new GitHubUpdateClient(http).CheckAsync(new(0, 1, 0)));
    }

    [Fact]
    public async Task CorruptInstallerIsRejectedAndPartialFileIsRemoved()
    {
        var corrupt = Payload.ToArray();
        corrupt[0] ^= 1;
        using var http = CreateHttp(ReleaseJson(), Checksum, corrupt);
        var client = new GitHubUpdateClient(http);
        var update = (await client.CheckAsync(new(0, 1, 0)))!;
        var folder = CreateFolder();
        try
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => client.DownloadAsync(update, folder));
            Assert.Empty(Directory.GetFiles(folder));
        }
        finally { Directory.Delete(folder); }
    }

    [Fact]
    public async Task ChecksumForAnotherInstallerIsRejectedBeforeCreatingAnExecutable()
    {
        var checksum = Checksum.Replace(InstallerName, new string('x', InstallerName.Length));
        using var http = CreateHttp(ReleaseJson(), checksum, Payload);
        var client = new GitHubUpdateClient(http);
        var update = (await client.CheckAsync(new(0, 1, 0)))!;
        var folder = CreateFolder();
        try
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => client.DownloadAsync(update, folder));
            Assert.Empty(Directory.GetFiles(folder));
        }
        finally { Directory.Delete(folder); }
    }

    [Fact]
    public async Task TruncatedDownloadIsRejectedAndPartialFileIsRemoved()
    {
        using var http = CreateHttp(ReleaseJson(), Checksum, Payload[..^1]);
        var client = new GitHubUpdateClient(http);
        var update = (await client.CheckAsync(new(0, 1, 0)))!;
        var folder = CreateFolder();
        try
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => client.DownloadAsync(update, folder));
            Assert.Empty(Directory.GetFiles(folder));
        }
        finally { Directory.Delete(folder); }
    }

    [Fact]
    public async Task CanceledInstallerDownloadRemovesItsPartialFile()
    {
        using var cancellation = new CancellationTokenSource();
        using var http = new HttpClient(new Handler(request =>
        {
            if (request.RequestUri!.Host == "api.github.com")
                return new(HttpStatusCode.OK) { Content = new StringContent(ReleaseJson()) };
            if (request.RequestUri.AbsolutePath.EndsWith(".sha256", StringComparison.Ordinal))
                return new(HttpStatusCode.OK) { Content = new StringContent(Checksum) };
            cancellation.Cancel();
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent(Payload) };
        }));
        var client = new GitHubUpdateClient(http);
        var update = (await client.CheckAsync(new(0, 1, 0)))!;
        var folder = CreateFolder();
        try
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.DownloadAsync(update, folder, cancellation.Token));
            Assert.Empty(Directory.GetFiles(folder));
        }
        finally { Directory.Delete(folder); }
    }

    [Fact]
    public async Task GitHubErrorsAreNotReportedAsNoUpdates()
    {
        using var http = new HttpClient(new Handler(_ => new(HttpStatusCode.Forbidden)));
        await Assert.ThrowsAsync<HttpRequestException>(() => new GitHubUpdateClient(http).CheckAsync(new(0, 1, 0)));
    }

    private static string CreateFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), "GhostPad-update-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static string ReleaseJson(string tag = Tag, string url = DownloadRoot + InstallerName,
        long? size = null, bool includeChecksum = true)
    {
        var assets = new List<object>
        {
            new { name = InstallerName, browser_download_url = url, size = size ?? Payload.Length }
        };
        if (includeChecksum)
            assets.Add(new { name = InstallerName + ".sha256", browser_download_url = DownloadRoot + InstallerName + ".sha256",
                size = Encoding.ASCII.GetByteCount(Checksum) });
        return JsonSerializer.Serialize(new { tag_name = tag, draft = false, prerelease = false, assets });
    }

    private static HttpClient CreateHttp(string metadata, string checksum, byte[] payload) =>
        new(new Handler(request => new(HttpStatusCode.OK)
        {
            Content = request.RequestUri!.Host == "api.github.com"
                ? new StringContent(metadata)
                : request.RequestUri.AbsolutePath.EndsWith(".sha256", StringComparison.Ordinal)
                    ? new ByteArrayContent(Encoding.ASCII.GetBytes(checksum))
                    : new ByteArrayContent(payload)
        }));

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(respond(request));
        }
    }
}
