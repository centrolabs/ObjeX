using System.Net;

namespace ObjeX.Tests.Integration;

public class S3CompatibilityTests(ObjeXFactory factory) : IClassFixture<ObjeXFactory>
{
    private readonly HttpClient _client = factory.CreateS3Client();

    [Theory]
    [InlineData("lifecycle")]
    [InlineData("policy")]
    [InlineData("cors")]
    [InlineData("encryption")]
    [InlineData("tagging")]
    [InlineData("acl")]
    public async Task UnsupportedBucketOps_Return501(string op)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"/test-bucket?{op}");
        S3RequestSigner.SignRequest(request, factory.AccessKeyId, factory.SecretAccessKey);
        var response = await _client.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal((HttpStatusCode)501, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains("NotImplemented", body);
    }

    [Fact]
    public async Task GetBucketLocation_ReturnsUsEast1()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/test-bucket?location");
        S3RequestSigner.SignRequest(request, factory.AccessKeyId, factory.SecretAccessKey);
        var response = await _client.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var xml = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains("us-east-1", xml);
    }

    [Theory]
    [InlineData("/test-bucket/locked.txt", "x-amz-object-lock-mode", "COMPLIANCE", 400, "InvalidRequest")]
    [InlineData("/test-bucket/locked.txt", "x-amz-object-lock-legal-hold", "ON", 400, "InvalidRequest")]
    [InlineData("/test-bucket/locked.txt", "x-amz-server-side-encryption-customer-algorithm", "AES256", 501, "NotImplemented")]
    [InlineData("/locked-bucket", "x-amz-bucket-object-lock-enabled", "true", 501, "NotImplemented")]
    public async Task ObjectLockAndCustomerKeyHeaders_AreRefused(string path, string header, string value, int status, string code)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, path) { Content = new ByteArrayContent([]) };
        request.Headers.Add(header, value);
        S3RequestSigner.SignRequest(request, factory.AccessKeyId, factory.SecretAccessKey);

        var response = await _client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal((HttpStatusCode)status, response.StatusCode);
        Assert.Contains(code, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var head = new HttpRequestMessage(HttpMethod.Head, path);
        S3RequestSigner.SignRequest(head, factory.AccessKeyId, factory.SecretAccessKey);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(head, TestContext.Current.CancellationToken)).StatusCode);
    }
}
