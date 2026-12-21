using System.IO.Compression;
using System.Net;
using System.Text.RegularExpressions;

namespace ObjeX.Tests.Integration;

/// <summary>
/// The UI components live in a Razor class library; the host page, wwwroot and the framework
/// script are served by ObjeX.Api. Every asset the login page references must resolve.
/// </summary>
public class StaticAssetsTests(ObjeXFactory factory) : IClassFixture<ObjeXFactory>
{
    private static readonly Regex AssetUrl = new("(?:href|src)=\"(?<url>[^\"]+)\"", RegexOptions.Compiled);

    [Fact]
    public async Task LoginPage_ReferencesOnlyAssetsThatResolve()
    {
        var client = factory.CreateClient();
        var html = await client.GetStringAsync("/login", TestContext.Current.CancellationToken);

        var urls = AssetUrl.Matches(html)
            .Select(m => m.Groups["url"].Value)
            .Where(u => !u.StartsWith("http", StringComparison.Ordinal) && !u.StartsWith('#'))
            .Where(u => !u.StartsWith("/login", StringComparison.Ordinal) && !u.StartsWith("/account", StringComparison.Ordinal))
            .Distinct()
            .ToList();

        Assert.Contains(urls, u => u.Contains("_framework/blazor.web") && u.EndsWith(".js")); // fingerprinted: blazor.web.<hash>.js
        Assert.Contains(urls, u => u.Contains("ObjeX.Api") && u.EndsWith(".css"));
        Assert.Contains(urls, u => u.Contains("_content/ObjeX.Web/"));

        foreach (var url in urls)
        {
            var response = await client.GetAsync(url, TestContext.Current.CancellationToken);
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{url} -> {(int)response.StatusCode}");
        }
    }

    [Fact]
    public async Task ScopedCssBundle_ContainsTheLibraryComponentsStyles()
    {
        // MainLayout.razor.css etc. live in the class library; the host bundle must carry them,
        // otherwise every scoped style silently disappears.
        var client = factory.CreateClient();
        var html = await client.GetStringAsync("/login", TestContext.Current.CancellationToken);
        var bundleUrl = AssetUrl.Matches(html).Select(m => m.Groups["url"].Value)
            .Single(u => u.Contains("ObjeX.Api") && u.EndsWith(".css"));

        // The host bundle only imports the library bundle; the scoped rules live in the imported file.
        var hostBundle = await client.GetStringAsync(bundleUrl, TestContext.Current.CancellationToken);
        var import = Regex.Match(hostBundle, @"@import\s+'(?<url>[^']+)'");
        Assert.True(import.Success, $"host bundle has no @import: {hostBundle}");
        Assert.StartsWith("_content/ObjeX.Web/", import.Groups["url"].Value);

        var libraryBundle = await client.GetStringAsync(import.Groups["url"].Value, TestContext.Current.CancellationToken);
        Assert.Matches(@"\[b-[a-z0-9]+\]", libraryBundle);
    }

    [Theory]
    [InlineData("/_content/ObjeX.Web/Components/Ui/OxDropZone.razor.js")]
    [InlineData("/_content/ObjeX.Web/Components/Ui/OxMenuButton.razor.js")]
    [InlineData("/fonts/inter-400.ttf")]
    public async Task AssetsLoadedAtRuntime_Resolve(string url)
    {
        var client = factory.CreateClient();
        var response = await client.GetAsync(url, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // Response compression offers zstd by default since ASP.NET Core 11, next to Brotli and gzip.
    [Theory]
    [InlineData("zstd")]
    [InlineData("br")]
    [InlineData("gzip")]
    public async Task UiPort_CompressesWithTheEncodingTheBrowserAsksFor(string encoding)
    {
        var client = factory.CreateClient();
        var plain = await client.GetByteArrayAsync("/tokens.css", TestContext.Current.CancellationToken);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/tokens.css");
        request.Headers.AcceptEncoding.ParseAdd(encoding);
        var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal([encoding], response.Content.Headers.ContentEncoding);
        await using var body = await response.Content.ReadAsStreamAsync(TestContext.Current.CancellationToken);
        await using Stream decoded = encoding switch
        {
            "zstd" => new ZstandardStream(body, CompressionMode.Decompress),
            "br" => new BrotliStream(body, CompressionMode.Decompress),
            _ => new GZipStream(body, CompressionMode.Decompress),
        };
        using var bytes = new MemoryStream();
        await decoded.CopyToAsync(bytes, TestContext.Current.CancellationToken);
        Assert.Equal(plain, bytes.ToArray());
    }
}
