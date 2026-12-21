using System.Net;
using System.Text;

namespace ObjeX.Tests.Integration;

/// <summary>
/// Presigned POST Object authenticates via form fields. The policy is the only bound on a leaked
/// signature, so a policy without a usable expiration must be rejected rather than silently accepted.
/// </summary>
public class S3PostObjectTests(ObjeXFactory factory) : IClassFixture<ObjeXFactory>
{
    private const string Bucket = "test-bucket";

    [Fact]
    public async Task ValidPolicy_UploadsTheObject()
    {
        var response = await PostAsync("post-valid.txt", PolicyJson(DateTime.UtcNow.AddMinutes(5).ToString("o")));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.NotNull(response.Headers.ETag);
    }

    [Fact]
    public async Task PolicyWithoutExpiration_IsRejected()
    {
        var response = await PostAsync("post-no-expiry.txt", PolicyJson(null));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("expiration", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task PolicyWithUnparsableExpiration_IsRejected()
    {
        var response = await PostAsync("post-bad-expiry.txt", PolicyJson("whenever"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("expiration", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ExpiredPolicy_IsRejected()
    {
        var response = await PostAsync("post-expired.txt", PolicyJson(DateTime.UtcNow.AddMinutes(-1).ToString("o")));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("expired", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ExpirationWithoutTimezone_IsRejectedWhenPast()
    {
        // AWS sends ISO-8601 with Z; a naive timestamp must still be read, not skipped.
        var response = await PostAsync("post-naive-expiry.txt",
            PolicyJson(DateTime.UtcNow.AddMinutes(-30).ToString("yyyy-MM-dd'T'HH:mm:ss")));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("expired", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task MalformedPolicyJson_IsRejectedWithoutServerError()
    {
        var response = await PostAsync("post-broken.txt", "{\"conditions\":");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task WrongSignature_IsRejected()
    {
        var response = await PostAsync("post-unsigned.txt",
            PolicyJson(DateTime.UtcNow.AddMinutes(5).ToString("o")), corruptSignature: true);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("SignatureDoesNotMatch", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task FieldWithoutPolicyCondition_IsRejected()
    {
        var response = await PostAsync("post-extra.txt", PolicyJson(DateTime.UtcNow.AddMinutes(5).ToString("o")), extraField: "x-amz-meta-owner");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("x-amz-meta-owner", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task IgnoredField_NeedsNoPolicyCondition()
    {
        var response = await PostAsync("post-ignored.txt", PolicyJson(DateTime.UtcNow.AddMinutes(5).ToString("o")), extraField: "x-ignore-note");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Theory]
    [InlineData("{\"bucket\":5}")]
    [InlineData("[\"content-length-range\",\"a\",\"b\"]")]
    public async Task PolicyWithWrongTypes_IsRejectedWithoutServerError(string condition)
    {
        var policy = $"{{\"expiration\":\"{DateTime.UtcNow.AddMinutes(5):o}\",\"conditions\":[{condition},[\"starts-with\",\"$key\",\"post-\"]]}}";

        var response = await PostAsync("post-types.txt", policy);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("x-amz-server-side-encryption-customer-algorithm", HttpStatusCode.NotImplemented)]
    [InlineData("x-amz-object-lock-mode", HttpStatusCode.BadRequest)]
    public async Task CustomerKeyAndObjectLockFields_AreRefused(string field, HttpStatusCode status)
    {
        var response = await PostAsync("post-refused.txt", PolicyJson(DateTime.UtcNow.AddMinutes(5).ToString("o"), field), extraField: field);

        Assert.Equal(status, response.StatusCode);
    }

    private async Task<HttpResponseMessage> PostAsync(string key, string policyJson, bool corruptSignature = false, string? extraField = null)
    {
        var policyB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(policyJson));
        var (credential, signature) = S3RequestSigner.SignPolicy(factory.AccessKeyId, factory.SecretAccessKey, policyB64);
        if (corruptSignature)
            signature = new string('0', signature.Length);

        var content = new MultipartFormDataContent
        {
            { new StringContent(key), "key" },
            { new StringContent(policyB64), "policy" },
            { new StringContent("AWS4-HMAC-SHA256"), "X-Amz-Algorithm" },
            { new StringContent(credential), "X-Amz-Credential" },
            { new StringContent(signature), "X-Amz-Signature" }
        };
        if (extraField is not null)
            content.Add(new StringContent("value"), extraField);
        content.Add(new ByteArrayContent("hello"u8.ToArray()), "file", key);

        return await factory.CreateS3Client().PostAsync($"/{Bucket}", content);
    }

    private static string PolicyJson(string? expiration, string? field = null)
    {
        var exp = expiration is null ? "" : $"\"expiration\":\"{expiration}\",";
        var extra = field is null ? "" : $",[\"starts-with\",\"${field}\",\"\"]";
        return $"{{{exp}\"conditions\":[{{\"bucket\":\"{Bucket}\"}},[\"starts-with\",\"$key\",\"post-\"]{extra}]}}";
    }
}
