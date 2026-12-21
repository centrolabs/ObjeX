using System.Net;

using Microsoft.AspNetCore.Hosting;

namespace ObjeX.Tests.Integration;

public class S3CopyObjectTests(ObjeXFactory factory) : IClassFixture<ObjeXFactory>
{
    private readonly HttpClient _client = factory.CreateS3Client();

    [Fact]
    public async Task CopyObject_FreeDiskBelowTheMinimum_Returns507()
    {
        var key = "copy-disk-" + Guid.NewGuid().ToString("N")[..6];
        var content = "copy me"u8.ToArray();
        var put = new HttpRequestMessage(HttpMethod.Put, $"/test-bucket/{key}.src") { Content = new ByteArrayContent(content) };
        S3RequestSigner.SignRequest(put, factory.AccessKeyId, factory.SecretAccessKey, content);
        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(put, TestContext.Current.CancellationToken)).StatusCode);

        using var lowDisk = factory.WithWebHostBuilder(b => b.UseSetting("Storage:MinimumFreeDiskBytes", (long.MaxValue / 4).ToString()));
        var copy = new HttpRequestMessage(HttpMethod.Put, $"/test-bucket/{key}.dst");
        copy.Headers.TryAddWithoutValidation("x-amz-copy-source", $"/test-bucket/{key}.src");
        S3RequestSigner.SignRequest(copy, factory.AccessKeyId, factory.SecretAccessKey);
        var response = await ObjeXFactory.CreateS3Client(lowDisk).SendAsync(copy, TestContext.Current.CancellationToken);

        Assert.Equal((HttpStatusCode)507, response.StatusCode);
        Assert.Contains("<Code>EntityTooLarge</Code>", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task CopyObject_WithinBucket()
    {
        var bucket = "test-bucket";
        var srcKey = "copy-src-" + Guid.NewGuid().ToString("N")[..6] + ".txt";
        var dstKey = "copy-dst-" + Guid.NewGuid().ToString("N")[..6] + ".txt";
        var content = "original content for copy"u8.ToArray();

        // Upload source
        var putRequest = new HttpRequestMessage(HttpMethod.Put, $"/{bucket}/{srcKey}");
        putRequest.Content = new ByteArrayContent(content);
        S3RequestSigner.SignRequest(putRequest, factory.AccessKeyId, factory.SecretAccessKey, content);
        await _client.SendAsync(putRequest, TestContext.Current.CancellationToken);

        // Copy within same bucket
        var copyRequest = new HttpRequestMessage(HttpMethod.Put, $"/{bucket}/{dstKey}");
        copyRequest.Headers.TryAddWithoutValidation("x-amz-copy-source", $"/{bucket}/{srcKey}");
        S3RequestSigner.SignRequest(copyRequest, factory.AccessKeyId, factory.SecretAccessKey);
        var copyResponse = await _client.SendAsync(copyRequest, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, copyResponse.StatusCode);
        var copyXml = await copyResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains("CopyObjectResult", copyXml);

        // Download the copy and verify content matches
        var getRequest = new HttpRequestMessage(HttpMethod.Get, $"/{bucket}/{dstKey}");
        S3RequestSigner.SignRequest(getRequest, factory.AccessKeyId, factory.SecretAccessKey);
        var getResponse = await _client.SendAsync(getRequest, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
        var downloaded = await getResponse.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken);
        Assert.Equal(content, downloaded);
    }

    [Fact]
    public async Task CopyObject_CrossBucket()
    {
        var srcBucket = "test-bucket";
        var dstBucket = "copy-dst-bucketxx";
        var srcKey = "cross-src-" + Guid.NewGuid().ToString("N")[..6] + ".txt";
        var dstKey = "cross-dst-" + Guid.NewGuid().ToString("N")[..6] + ".txt";
        var content = "cross-bucket copy"u8.ToArray();

        // Create destination bucket
        var createBucket = new HttpRequestMessage(HttpMethod.Put, $"/{dstBucket}");
        S3RequestSigner.SignRequest(createBucket, factory.AccessKeyId, factory.SecretAccessKey);
        await _client.SendAsync(createBucket, TestContext.Current.CancellationToken);

        // Upload to source bucket
        var putRequest = new HttpRequestMessage(HttpMethod.Put, $"/{srcBucket}/{srcKey}");
        putRequest.Content = new ByteArrayContent(content);
        S3RequestSigner.SignRequest(putRequest, factory.AccessKeyId, factory.SecretAccessKey, content);
        await _client.SendAsync(putRequest, TestContext.Current.CancellationToken);

        // Copy to different bucket
        var copyRequest = new HttpRequestMessage(HttpMethod.Put, $"/{dstBucket}/{dstKey}");
        copyRequest.Headers.TryAddWithoutValidation("x-amz-copy-source", $"/{srcBucket}/{srcKey}");
        S3RequestSigner.SignRequest(copyRequest, factory.AccessKeyId, factory.SecretAccessKey);
        var copyResponse = await _client.SendAsync(copyRequest, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, copyResponse.StatusCode);

        // Download from destination and verify
        var getRequest = new HttpRequestMessage(HttpMethod.Get, $"/{dstBucket}/{dstKey}");
        S3RequestSigner.SignRequest(getRequest, factory.AccessKeyId, factory.SecretAccessKey);
        var getResponse = await _client.SendAsync(getRequest, TestContext.Current.CancellationToken);
        var downloaded = await getResponse.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken);
        Assert.Equal(content, downloaded);
    }

    [Fact]
    public async Task CopyObject_NonExistentSource_Returns404()
    {
        var bucket = "test-bucket";
        var copyRequest = new HttpRequestMessage(HttpMethod.Put, $"/{bucket}/copy-target.txt");
        copyRequest.Headers.TryAddWithoutValidation("x-amz-copy-source", $"/{bucket}/does-not-exist.txt");
        S3RequestSigner.SignRequest(copyRequest, factory.AccessKeyId, factory.SecretAccessKey);
        var response = await _client.SendAsync(copyRequest, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
