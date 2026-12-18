using System.Net.Http.Headers;
using System.Text.Json;

namespace RHCleaner.Core.Updates;

/// <summary>
/// Result of checking GitHub Releases for a newer version of RH-Cleaner.
/// </summary>
public sealed record ReleaseCheckResult(
    bool Checked,
    bool IsUpdateAvailable,
    string CurrentVersionTag,
    string? LatestVersionTag,
    string? ReleaseUrl);

/// <summary>
/// Read-only, fail-silent update checker against the public GitHub Releases API.
/// </summary>
public static class GitHubReleaseChecker
{
    public const string DefaultRepository = "RamiHendi/RH-Cleaner";
    public const string LatestReleaseApiUrl = "https://api.github.com/repos/" + DefaultRepository + "/releases/latest";
    public const string ReleasesPageUrl = "https://github.com/" + DefaultRepository + "/releases/latest";

    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Normalizes a <see cref="Version"/> to a 3-component <c>Major.Minor.Patch</c> version.
    /// </summary>
    public static Version NormalizeVersion(Version version)
    {
        ArgumentNullException.ThrowIfNull(version);
        return new Version(
            Math.Max(0, version.Major),
            Math.Max(0, version.Minor),
            Math.Max(0, version.Build));
    }

    /// <summary>
    /// Formats a normalized 3-component version tag such as <c>v3.0.0</c>.
    /// </summary>
    public static string FormatVersionTag(Version version)
    {
        var normalized = NormalizeVersion(version);
        return $"v{normalized.Major}.{normalized.Minor}.{normalized.Build}";
    }

    /// <summary>
    /// Parses a GitHub release tag (e.g., <c>v3.1.0</c>, <c>3.1</c>, <c>v3.2.0-rc.1</c>)
    /// into a normalized 3-component <see cref="Version"/>.
    /// </summary>
    public static bool TryParseVersion(string? tag, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(tag))
            return false;

        var trimmed = tag.Trim();
        if (trimmed.StartsWith('v') || trimmed.StartsWith('V'))
            trimmed = trimmed[1..];

        var suffixIndex = trimmed.IndexOfAny(['-', '+']);
        if (suffixIndex >= 0)
            trimmed = trimmed[..suffixIndex];

        if (!Version.TryParse(trimmed, out var parsed) || parsed is null)
            return false;

        version = NormalizeVersion(parsed);
        return true;
    }

    /// <summary>
    /// Queries GitHub's latest release endpoint asynchronously. Never throws on network,
    /// rate-limit, timeout, or parse failures.
    /// </summary>
    public static async Task<ReleaseCheckResult> CheckLatestReleaseAsync(
        Version currentVersion,
        HttpClient? httpClient = null,
        CancellationToken ct = default)
    {
        var normalizedCurrent = NormalizeVersion(currentVersion);
        var currentTag = FormatVersionTag(normalizedCurrent);

        HttpClient? ownedClient = null;
        try
        {
            var client = httpClient;
            if (client is null)
            {
                ownedClient = new HttpClient { Timeout = RequestTimeout };
                client = ownedClient;
            }

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(RequestTimeout);

            using var request = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApiUrl);
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("RH-Cleaner", normalizedCurrent.ToString(3)));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseContentRead, timeoutCts.Token)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
                return new ReleaseCheckResult(false, false, currentTag, null, null);

            var json = await response.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
            return ParseAndCompare(json, normalizedCurrent);
        }
        catch (Exception)
        {
            return new ReleaseCheckResult(false, false, currentTag, null, null);
        }
        finally
        {
            ownedClient?.Dispose();
        }
    }

    /// <summary>
    /// Parses a GitHub Releases API JSON payload and compares it to <paramref name="currentVersion"/>.
    /// </summary>
    public static ReleaseCheckResult ParseAndCompare(string json, Version currentVersion)
    {
        var normalizedCurrent = NormalizeVersion(currentVersion);
        var currentTag = FormatVersionTag(normalizedCurrent);

        if (string.IsNullOrWhiteSpace(json))
            return new ReleaseCheckResult(false, false, currentTag, null, null);

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (root.ValueKind != JsonValueKind.Object)
                return new ReleaseCheckResult(false, false, currentTag, null, null);

            if (TryGetBool(root, "draft") || TryGetBool(root, "prerelease"))
                return new ReleaseCheckResult(true, false, currentTag, null, null);

            var tagName = TryGetString(root, "tag_name");
            if (!TryParseVersion(tagName, out var latestVersion))
                return new ReleaseCheckResult(false, false, currentTag, null, null);

            var displayTag = tagName!.Trim();
            if (!displayTag.StartsWith('v') && !displayTag.StartsWith('V'))
                displayTag = "v" + displayTag;

            var isNewer = latestVersion > normalizedCurrent;
            var releaseUrl = ValidateGitHubReleaseUrl(TryGetString(root, "html_url"));

            return new ReleaseCheckResult(true, isNewer, currentTag, displayTag, releaseUrl);
        }
        catch (JsonException)
        {
            return new ReleaseCheckResult(false, false, currentTag, null, null);
        }
    }

    private static bool TryGetBool(JsonElement root, string name)
    {
        return root.TryGetProperty(name, out var prop)
            && prop.ValueKind == JsonValueKind.True;
    }

    private static string? TryGetString(JsonElement root, string name)
    {
        return root.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;
    }

    private static string ValidateGitHubReleaseUrl(string? candidate)
    {
        if (!string.IsNullOrWhiteSpace(candidate)
            && Uri.TryCreate(candidate.Trim(), UriKind.Absolute, out var uri)
            && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            && string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase))
        {
            return uri.AbsoluteUri;
        }

        return ReleasesPageUrl;
    }
}
