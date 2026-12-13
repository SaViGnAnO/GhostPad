using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GhostPad.Updates;

public sealed record UpdateAsset(string Name, Uri DownloadUrl, long Size);
public sealed record GhostPadUpdate(Version Version, string Tag, Uri ReleaseUrl, UpdateAsset Installer, UpdateAsset Checksum);

public sealed class GitHubUpdateClient(HttpClient http)
{
    private const string RepositoryUrl = "https://github.com/SaViGnAnO/GhostPad";
    private const long MaximumInstallerSize = 512L * 1024 * 1024;
    private const int MaximumChecksumSize = 4096;

    public async Task<GhostPadUpdate?> CheckAsync(Version currentVersion, CancellationToken cancellationToken = default)
    {
        using var request = CreateRequest(new("https://api.github.com/repos/SaViGnAnO/GhostPad/releases/latest"));
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        await using var content = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var metadata = new MemoryStream();
        await CopyBoundedAsync(content, metadata, 1024 * 1024, cancellationToken);
        var release = JsonSerializer.Deserialize<Release>(metadata.ToArray())
            ?? throw new InvalidDataException("GitHub returned empty release metadata.");
        if (release.Draft || release.Prerelease || !TryParseTag(release.Tag, out var version))
            throw new InvalidDataException("GitHub did not return a valid stable GhostPad version tag.");
        var installed = new Version(currentVersion.Major, currentVersion.Minor, Math.Max(currentVersion.Build, 0));
        if (version <= installed) return null;
        var name = $"GhostPad-{version}-win-x64-Setup.exe";
        var installer = GetAsset(release, name, MaximumInstallerSize);
        var checksum = GetAsset(release, name + ".sha256", MaximumChecksumSize);
        return new(version, release.Tag!, new($"{RepositoryUrl}/releases/tag/{release.Tag}"), installer, checksum);
    }

    public async Task<string> DownloadAsync(GhostPadUpdate update, string destinationDirectory,
        CancellationToken cancellationToken = default)
    {
        if (!TryParseTag(update.Tag, out var version) || version != update.Version)
            throw new InvalidDataException("The update version does not match its tag.");
        var name = $"GhostPad-{version}-win-x64-Setup.exe";
        ValidateAsset(update.Installer, update.Tag, name, MaximumInstallerSize);
        ValidateAsset(update.Checksum, update.Tag, name + ".sha256", MaximumChecksumSize);
        using var checksumContent = new MemoryStream();
        await DownloadAssetAsync(update.Checksum, checksumContent, cancellationToken);
        var checksum = Encoding.ASCII.GetString(checksumContent.ToArray()).TrimEnd('\r', '\n');
        var parts = checksum.Split("  ", StringSplitOptions.None);
        if (parts.Length != 2 || parts[0].Length != 64 || parts[1] != name || !parts[0].All(Uri.IsHexDigit))
            throw new InvalidDataException("The release checksum is not a SHA-256 checksum for this installer.");
        var expectedHash = Convert.FromHexString(parts[0]);
        Directory.CreateDirectory(destinationDirectory);
        var installerPath = Path.Combine(destinationDirectory, name);
        var partialPath = installerPath + ".partial";
        var created = false;
        try
        {
            await using (var output = new FileStream(partialPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                81920, FileOptions.Asynchronous))
            {
                created = true;
                await DownloadAssetAsync(update.Installer, output, cancellationToken);
            }
            await using (var input = File.OpenRead(partialPath))
            {
                var actualHash = await SHA256.HashDataAsync(input, cancellationToken);
                if (!CryptographicOperations.FixedTimeEquals(expectedHash, actualHash))
                    throw new InvalidDataException("The installer SHA-256 checksum does not match. It will not be run.");
            }
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(partialPath, installerPath);
            return installerPath;
        }
        finally
        {
            if (created && File.Exists(partialPath)) File.Delete(partialPath);
        }
    }

    private async Task DownloadAssetAsync(UpdateAsset asset, Stream output, CancellationToken cancellationToken)
    {
        using var request = CreateRequest(asset.DownloadUrl);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        await using var content = await response.Content.ReadAsStreamAsync(cancellationToken);
        var copied = await CopyBoundedAsync(content, output, asset.Size, cancellationToken);
        if (copied != asset.Size) throw new InvalidDataException($"The download size does not match the release asset: {asset.Name}.");
    }

    private static HttpRequestMessage CreateRequest(Uri url)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("GhostPad-Updater/1.0");
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        return request;
    }

    private static bool TryParseTag(string? tag, out Version version)
    {
        version = new(0, 0, 0);
        if (tag == null || !tag.StartsWith('v') || !Version.TryParse(tag[1..], out var parsed) ||
            parsed.Build < 0 || parsed.Revision != -1 || parsed.Major > 65535 || parsed.Minor > 65535 ||
            parsed.Build > 65535 || tag != $"v{parsed}")
            return false;
        version = parsed;
        return true;
    }

    private static UpdateAsset GetAsset(Release release, string name, long maximumSize)
    {
        var matches = release.Assets?.Where(asset => asset.Name == name).ToArray();
        if (matches == null || matches.Length != 1 || !Uri.TryCreate(matches[0].Url, UriKind.Absolute, out var url))
            throw new InvalidDataException($"The release must contain exactly one downloadable asset named {name}.");
        var asset = new UpdateAsset(name, url, matches[0].Size);
        ValidateAsset(asset, release.Tag!, name, maximumSize);
        return asset;
    }

    private static void ValidateAsset(UpdateAsset asset, string tag, string name, long maximumSize)
    {
        if (asset.Name != name || asset.DownloadUrl.AbsoluteUri != $"{RepositoryUrl}/releases/download/{tag}/{name}" ||
            asset.Size <= 0 || asset.Size > maximumSize)
            throw new InvalidDataException($"The release asset has an unexpected URL, name, or size: {name}.");
    }

    private static async Task<long> CopyBoundedAsync(Stream input, Stream output, long maximumSize,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[81920];
        long total = 0;
        int count;
        while ((count = await input.ReadAsync(buffer, cancellationToken)) != 0)
        {
            total += count;
            if (total > maximumSize) throw new InvalidDataException("The GitHub response exceeds its expected size.");
            await output.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
        }
        return total;
    }

    private sealed class Release
    {
        [JsonPropertyName("tag_name")] public string? Tag { get; init; }
        [JsonPropertyName("draft")] public bool Draft { get; init; }
        [JsonPropertyName("prerelease")] public bool Prerelease { get; init; }
        [JsonPropertyName("assets")] public Asset[]? Assets { get; init; }
    }

    private sealed class Asset
    {
        [JsonPropertyName("name")] public string? Name { get; init; }
        [JsonPropertyName("browser_download_url")] public string? Url { get; init; }
        [JsonPropertyName("size")] public long Size { get; init; }
    }
}
