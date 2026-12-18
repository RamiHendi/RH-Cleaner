using System.Net;
using System.Text;
using RHCleaner.Core.Updates;
using Xunit;

namespace RHCleaner.Tests;

public sealed class GitHubReleaseCheckerTests
{
    private static readonly Version CurrentV3 = new(3, 0, 0);

    [Theory]
    [InlineData("v3.1.0", 3, 1, 0)]
    [InlineData("3.0.1", 3, 0, 1)]
    [InlineData("V4.2", 4, 2, 0)]
    [InlineData("v3.2.5-rc.1", 3, 2, 5)]
    public void TryParseVersion_ParsesValidTags(string tag, int major, int minor, int patch)
    {
        Assert.True(GitHubReleaseChecker.TryParseVersion(tag, out var parsed));
        Assert.Equal(new Version(major, minor, patch), parsed);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("latest")]
    [InlineData("vNext")]
    public void TryParseVersion_RejectsInvalidTags(string? tag)
    {
        Assert.False(GitHubReleaseChecker.TryParseVersion(tag, out _));
    }

    [Fact]
    public void ParseAndCompare_WhenNewerStableReleaseExists_ReportsUpdateWithValidatedUrl()
    {
        const string json = """
        {
          "tag_name": "v3.1.0",
          "html_url": "https://github.com/RamiHendi/RH-Cleaner/releases/tag/v3.1.0",
          "draft": false,
          "prerelease": false
        }
        """;

        var result = GitHubReleaseChecker.ParseAndCompare(json, CurrentV3);

        Assert.True(result.Checked);
        Assert.True(result.IsUpdateAvailable);
        Assert.Equal("v3.0.0", result.CurrentVersionTag);
        Assert.Equal("v3.1.0", result.LatestVersionTag);
        Assert.Equal("https://github.com/RamiHendi/RH-Cleaner/releases/tag/v3.1.0", result.ReleaseUrl);
    }

    [Theory]
    [InlineData("v3.0.0")]
    [InlineData("v2.9.9")]
    public void ParseAndCompare_WhenSameOrOlderVersion_ReportsUpToDate(string tag)
    {
        var json = $$"""
        {
          "tag_name": "{{tag}}",
          "html_url": "https://github.com/RamiHendi/RH-Cleaner/releases/tag/{{tag}}",
          "draft": false,
          "prerelease": false
        }
        """;

        var result = GitHubReleaseChecker.ParseAndCompare(json, CurrentV3);

        Assert.True(result.Checked);
        Assert.False(result.IsUpdateAvailable);
        Assert.Equal("v3.0.0", result.CurrentVersionTag);
        Assert.Equal(tag, result.LatestVersionTag);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void ParseAndCompare_IgnoresDraftAndPrerelease(bool draft, bool prerelease)
    {
        var json = $$"""
        {
          "tag_name": "v4.0.0",
          "html_url": "https://github.com/RamiHendi/RH-Cleaner/releases/tag/v4.0.0",
          "draft": {{(draft ? "true" : "false")}},
          "prerelease": {{(prerelease ? "true" : "false")}}
        }
        """;

        var result = GitHubReleaseChecker.ParseAndCompare(json, CurrentV3);

        Assert.False(result.IsUpdateAvailable);
    }

    [Fact]
    public void ParseAndCompare_RejectsNonGitHubOrNonHttpsReleaseUrl()
    {
        const string json = """
        {
          "tag_name": "v3.2.0",
          "html_url": "http://evil.example/payload.exe",
          "draft": false,
          "prerelease": false
        }
        """;

        var result = GitHubReleaseChecker.ParseAndCompare(json, CurrentV3);

        Assert.True(result.IsUpdateAvailable);
        Assert.Equal(GitHubReleaseChecker.ReleasesPageUrl, result.ReleaseUrl);
    }

    [Fact]
    public async Task CheckLatestReleaseAsync_WhenHttpErrorOrNetworkFailure_DegradesGracefullyWithoutThrowing()
    {
        using var notFoundClient = new HttpClient(new StubHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound))));

        var res404 = await GitHubReleaseChecker.CheckLatestReleaseAsync(CurrentV3, notFoundClient);
        Assert.False(res404.Checked);
        Assert.False(res404.IsUpdateAvailable);
        Assert.Equal("v3.0.0", res404.CurrentVersionTag);

        using var throwingClient = new HttpClient(new StubHandler((_, _) =>
            throw new HttpRequestException("offline")));

        var resOffline = await GitHubReleaseChecker.CheckLatestReleaseAsync(CurrentV3, throwingClient);
        Assert.False(resOffline.Checked);
        Assert.False(resOffline.IsUpdateAvailable);
        Assert.Equal("v3.0.0", resOffline.CurrentVersionTag);
    }

    [Fact]
    public async Task CheckLatestReleaseAsync_WhenApiReturnsNewerRelease_SetsUserAgentAndReturnsUpdate()
    {
        string? capturedUserAgent = null;
        const string payload = """{"tag_name":"v3.5.0","html_url":"https://github.com/RamiHendi/RH-Cleaner/releases/tag/v3.5.0","draft":false,"prerelease":false}""";

        using var client = new HttpClient(new StubHandler((req, _) =>
        {
            capturedUserAgent = req.Headers.UserAgent.ToString();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            });
        }));

        var res = await GitHubReleaseChecker.CheckLatestReleaseAsync(CurrentV3, client);

        Assert.True(res.Checked);
        Assert.True(res.IsUpdateAvailable);
        Assert.Equal("v3.5.0", res.LatestVersionTag);
        Assert.Contains("RH-Cleaner", capturedUserAgent);
    }

    private sealed class StubHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => handler(request, cancellationToken);
    }
}
