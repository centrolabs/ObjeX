using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;

using Microsoft.Extensions.DependencyInjection;

using ObjeX.Core.Interfaces;
using ObjeX.Core.Models;

namespace ObjeX.Tests.Integration;

public class ObjectDownloadTests(ObjeXFactory factory) : IClassFixture<ObjeXFactory>
{
    private readonly HttpClient _s3 = factory.CreateS3Client();

    [Theory]
    [InlineData("text/html", "<script>alert(1)</script>")]
    [InlineData("image/svg+xml", "<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>")]
    public async Task UnsafeContentType_ServedAsAttachment(string contentType, string body)
    {
        var key = await UploadAsync(contentType, body);
        var client = await CreateLoggedInUiClientAsync();

        var response = await client.GetAsync($"/api/objects/test-bucket/{key}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/octet-stream", response.Content.Headers.ContentType?.MediaType);
        Assert.StartsWith("attachment", response.Content.Headers.ContentDisposition?.ToString());
        Assert.Equal(key, response.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
        Assert.False(response.Headers.Contains("Content-Security-Policy"));
    }

    [Fact]
    public async Task PlainText_ServedInlineWithSandbox()
    {
        var key = await UploadAsync("text/plain; charset=utf-8", "hello world");
        var client = await CreateLoggedInUiClientAsync();

        var response = await client.GetAsync($"/api/objects/test-bucket/{key}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        // Parameters must be stripped before the allowlist comparison.
        Assert.Equal("text/plain", response.Content.Headers.ContentType?.MediaType);
        Assert.Null(response.Content.Headers.ContentDisposition);
        Assert.Equal("sandbox", response.Headers.GetValues("Content-Security-Policy").Single());
    }

    [Theory]
    [InlineData("text/html", "<script>alert(1)</script>")]
    [InlineData("text/plain", "hello world")]
    public async Task DownloadFlag_AlwaysYieldsAttachment(string contentType, string body)
    {
        var key = await UploadAsync(contentType, body);
        var client = await CreateLoggedInUiClientAsync();

        var response = await client.GetAsync($"/api/objects/test-bucket/{key}?download=true", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/octet-stream", response.Content.Headers.ContentType?.MediaType);
        Assert.StartsWith("attachment", response.Content.Headers.ContentDisposition?.ToString());
    }

    [Fact]
    public async Task Zip_EntryNames_NeverTraverse()
    {
        var id = Guid.NewGuid().ToString("N");
        string[] keys = [$"{id}/../../evil.txt", $"{id}\\..\\other.txt"];
        using (var scope = factory.CreateScope())
        {
            var storage = scope.ServiceProvider.GetRequiredService<IObjectStorageService>();
            var metadata = scope.ServiceProvider.GetRequiredService<IMetadataService>();
            foreach (var key in keys)
            {
                var path = await storage.StoreAsync("test-bucket", key, new MemoryStream("payload"u8.ToArray()), TestContext.Current.CancellationToken);
                await metadata.SaveObjectAsync(new BlobObject
                {
                    BucketName = "test-bucket", Key = key, ETag = "e", Size = 7,
                    ContentType = "text/plain", StoragePath = path
                }, ctk: TestContext.Current.CancellationToken);
            }
        }
        var response = await PostZipAsync(await UiSession.LoginAsync(factory, "admin", "admin"), keys);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var zip = new ZipArchive(await response.Content.ReadAsStreamAsync(TestContext.Current.CancellationToken));
        Assert.Equal([$"{id}/evil.txt", $"{id}/other.txt"], zip.Entries.Select(e => e.FullName).Order());
    }

    [Fact]
    public async Task Zip_OfALargeSelection_IsAPost()
    {
        var keys = Enumerable.Range(0, 2000).Select(i => $"selection-{i:D4}-{new string('k', 40)}.txt").ToArray();
        using (var scope = factory.CreateScope())
        {
            var storage = scope.ServiceProvider.GetRequiredService<IObjectStorageService>();
            var metadata = scope.ServiceProvider.GetRequiredService<IMetadataService>();
            foreach (var key in keys.Take(3))
            {
                await storage.StoreAsync("test-bucket", key, new MemoryStream("x"u8.ToArray()), TestContext.Current.CancellationToken);
                await metadata.SaveObjectAsync(new BlobObject { BucketName = "test-bucket", Key = key, ETag = "e", Size = 1 }, ctk: TestContext.Current.CancellationToken);
            }
        }

        var response = await PostZipAsync(await UiSession.LoginAsync(factory, "admin", "admin"), keys);

        using var zip = new ZipArchive(await response.Content.ReadAsStreamAsync(TestContext.Current.CancellationToken));
        Assert.Equal(3, zip.Entries.Count);
    }

    [Fact]
    public async Task ObjectNamedDownload_IsTheObject_NotABucketZip()
    {
        using (var scope = factory.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IObjectStorageService>().StoreAsync("test-bucket", "download", new MemoryStream("plain"u8.ToArray()), TestContext.Current.CancellationToken);
            await scope.ServiceProvider.GetRequiredService<IMetadataService>().SaveObjectAsync(new BlobObject { BucketName = "test-bucket", Key = "download", ETag = "e", Size = 5, ContentType = "text/plain" }, ctk: TestContext.Current.CancellationToken);
        }
        var client = await CreateLoggedInUiClientAsync();

        Assert.Equal("plain", await client.GetStringAsync("/api/objects/test-bucket/download", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task KeyWithDotSegments_OpensThatKey()
    {
        using (var scope = factory.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IObjectStorageService>().StoreAsync("test-bucket", "dots/../x.txt", new MemoryStream("dots"u8.ToArray()), TestContext.Current.CancellationToken);
            await scope.ServiceProvider.GetRequiredService<IMetadataService>().SaveObjectAsync(new BlobObject { BucketName = "test-bucket", Key = "dots/../x.txt", ETag = "e", Size = 4, ContentType = "text/plain" }, ctk: TestContext.Current.CancellationToken);
        }
        var client = await CreateLoggedInUiClientAsync();

        Assert.Equal("dots", await client.GetStringAsync(ObjeX.Web.Helpers.FileHelper.ObjectUrl("test-bucket", "dots/../x.txt"), TestContext.Current.CancellationToken));
    }

    private static Task<HttpResponseMessage> PostZipAsync(UiSession session, IEnumerable<string> keys) =>
        session.Client.PostAsync("/api/zip/test-bucket", new FormUrlEncodedContent([
            new("keys", string.Join("\r\n", keys)), // browsers send line breaks of a form value as CRLF
            new(session.FormFieldName, session.Token),
        ]), TestContext.Current.CancellationToken);

    private async Task<string> UploadAsync(string contentType, string body)
    {
        var key = $"xss-{Guid.NewGuid():N}.bin";
        var bytes = System.Text.Encoding.UTF8.GetBytes(body);

        var request = new HttpRequestMessage(HttpMethod.Put, $"/test-bucket/{key}")
        {
            Content = new ByteArrayContent(bytes),
        };
        request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        S3RequestSigner.SignRequest(request, factory.AccessKeyId, factory.SecretAccessKey, bytes);

        var response = await _s3.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return key;
    }

    private async Task<HttpClient> CreateLoggedInUiClientAsync()
    {
        var client = factory.CreateClient(new() { AllowAutoRedirect = false });

        var login = await client.PostAsync("/account/login", new FormUrlEncodedContent([
            new KeyValuePair<string, string>("login", "admin"),
            new KeyValuePair<string, string>("password", "admin"),
            new KeyValuePair<string, string>("returnUrl", "/"),
        ]));
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);

        return client;
    }
}
