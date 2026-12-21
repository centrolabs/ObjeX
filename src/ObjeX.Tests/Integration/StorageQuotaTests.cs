using System.Net;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using ObjeX.Core.Models;
using ObjeX.Infrastructure.Data;

namespace ObjeX.Tests.Integration;

public class StorageQuotaTests(ObjeXFactory factory) : IClassFixture<ObjeXFactory>
{
    private readonly HttpClient _client = factory.CreateS3Client();

    [Fact]
    public async Task UserWithQuota_UploadWithinLimit_Succeeds()
    {
        var (userId, accessKeyId, secretKey) = await CreateUserWithQuota("quota-ok", quotaBytes: 10_000);
        var bucket = await CreateBucketForUser(userId, "quota-ok-bucket");

        var content = new byte[500]; // well within 10KB quota

        var putRequest = new HttpRequestMessage(HttpMethod.Put, $"/{bucket}/small.bin");
        putRequest.Content = new ByteArrayContent(content);
        S3RequestSigner.SignRequest(putRequest, accessKeyId, secretKey, content);
        var response = await _client.SendAsync(putRequest, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task UserWithQuota_UploadExceedingLimit_Returns507()
    {
        var (userId, accessKeyId, secretKey) = await CreateUserWithQuota("quota-exceed", quotaBytes: 100);
        var bucket = await CreateBucketForUser(userId, "quota-exceed-bucket");

        var content = new byte[2000]; // exceeds 100-byte quota

        var putRequest = new HttpRequestMessage(HttpMethod.Put, $"/{bucket}/big.bin");
        putRequest.Content = new ByteArrayContent(content);
        putRequest.Content.Headers.ContentLength = content.Length;
        S3RequestSigner.SignRequest(putRequest, accessKeyId, secretKey, content);
        var response = await _client.SendAsync(putRequest, TestContext.Current.CancellationToken);
        Assert.Equal((HttpStatusCode)507, response.StatusCode);
    }

    [Fact]
    public async Task AdminUser_IgnoresGlobalDefaultQuota()
    {
        // Set a tiny global default quota
        using (var scope = factory.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ObjeXDbContext>();
            var settings = await db.SystemSettings.FindAsync(new object?[] { 1 }, TestContext.Current.CancellationToken);
            settings!.DefaultStorageQuotaBytes = 1; // 1 byte
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        try
        {
            // Admin should bypass global default
            var content = new byte[1000];
            var putRequest = new HttpRequestMessage(HttpMethod.Put, "/test-bucket/admin-quota.bin");
            putRequest.Content = new ByteArrayContent(content);
            putRequest.Content.Headers.ContentLength = content.Length;
            S3RequestSigner.SignRequest(putRequest, factory.AccessKeyId, factory.SecretAccessKey, content);
            var response = await _client.SendAsync(putRequest, TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        finally
        {
            // Reset global default
            using var scope = factory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ObjeXDbContext>();
            var settings = await db.SystemSettings.FindAsync(new object?[] { 1 }, TestContext.Current.CancellationToken);
            settings!.DefaultStorageQuotaBytes = null;
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task GlobalDefaultQuota_AppliedToUserRole()
    {
        var (userId, accessKeyId, secretKey) = await CreateUserWithQuota("quota-global", quotaBytes: null); // no per-user quota
        var bucket = await CreateBucketForUser(userId, "quota-global-bucket");

        // Set global default to 100 bytes
        using (var scope = factory.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ObjeXDbContext>();
            var settings = await db.SystemSettings.FindAsync(new object?[] { 1 }, TestContext.Current.CancellationToken);
            settings!.DefaultStorageQuotaBytes = 100;
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        try
        {
            var content = new byte[200]; // exceeds global 100-byte default
            var putRequest = new HttpRequestMessage(HttpMethod.Put, $"/{bucket}/too-big.bin");
            putRequest.Content = new ByteArrayContent(content);
            putRequest.Content.Headers.ContentLength = content.Length;
            S3RequestSigner.SignRequest(putRequest, accessKeyId, secretKey, content);
            var response = await _client.SendAsync(putRequest, TestContext.Current.CancellationToken);
            Assert.Equal((HttpStatusCode)507, response.StatusCode);
        }
        finally
        {
            using var scope = factory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ObjeXDbContext>();
            var settings = await db.SystemSettings.FindAsync(new object?[] { 1 }, TestContext.Current.CancellationToken);
            settings!.DefaultStorageQuotaBytes = null;
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task Overwrite_ChargesOnlyTheGrowthOverTheStoredSize()
    {
        var (userId, accessKeyId, secretKey) = await CreateUserWithQuota("quota-overwrite", quotaBytes: 1000);
        var bucket = await CreateBucketForUser(userId, "quota-overwrite-bucket");

        var first = new byte[800];
        var firstPut = new HttpRequestMessage(HttpMethod.Put, $"/{bucket}/same-key.bin") { Content = new ByteArrayContent(first) };
        firstPut.Content.Headers.ContentLength = first.Length;
        S3RequestSigner.SignRequest(firstPut, accessKeyId, secretKey, first);
        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(firstPut, TestContext.Current.CancellationToken)).StatusCode);

        // 800 + 900 exceeds the quota, 900 - 800 on top of the stored 800 does not
        var second = new byte[900];
        var secondPut = new HttpRequestMessage(HttpMethod.Put, $"/{bucket}/same-key.bin") { Content = new ByteArrayContent(second) };
        secondPut.Content.Headers.ContentLength = second.Length;
        S3RequestSigner.SignRequest(secondPut, accessKeyId, secretKey, second);
        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(secondPut, TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task AdminUpload_IntoAnotherUsersBucket_HitsThatUsersQuota()
    {
        var (userId, _, _) = await CreateUserWithQuota("quota-foreign", quotaBytes: 100);
        var bucket = await CreateBucketForUser(userId, "quota-foreign-bucket");

        var content = new byte[2000];
        var putRequest = new HttpRequestMessage(HttpMethod.Put, $"/{bucket}/admin-write.bin") { Content = new ByteArrayContent(content) };
        putRequest.Content.Headers.ContentLength = content.Length;
        S3RequestSigner.SignRequest(putRequest, factory.AccessKeyId, factory.SecretAccessKey, content);

        var response = await _client.SendAsync(putRequest, TestContext.Current.CancellationToken);

        Assert.Equal((HttpStatusCode)507, response.StatusCode);
        Assert.Contains("<Code>EntityTooLarge</Code>", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ParallelPuts_NeverPassTheOwnersQuotaTogether()
    {
        var (userId, accessKeyId, secretKey) = await CreateUserWithQuota("quota-race", quotaBytes: 1000);
        var bucket = await CreateBucketForUser(userId, "quota-race-bucket");

        // Each object fits on its own, any two together do not.
        var responses = await Task.WhenAll(Enumerable.Range(1, 3).Select(i =>
        {
            var content = new byte[600];
            var put = new HttpRequestMessage(HttpMethod.Put, $"/{bucket}/part-{i}.bin") { Content = new ByteArrayContent(content) };
            put.Content.Headers.ContentLength = content.Length;
            S3RequestSigner.SignRequest(put, accessKeyId, secretKey, content);
            return _client.SendAsync(put);
        }));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(2, responses.Count(r => r.StatusCode == (HttpStatusCode)507));
    }

    private async Task<(string UserId, string AccessKeyId, string SecretKey)> CreateUserWithQuota(
        string username, long? quotaBytes)
    {
        using var scope = factory.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var db = scope.ServiceProvider.GetRequiredService<ObjeXDbContext>();

        var user = new User
        {
            UserName = username,
            Email = $"{username}@test.local",
            EmailConfirmed = true,
            StorageQuotaBytes = quotaBytes
        };
        var result = await userManager.CreateAsync(user, "test1234");
        Assert.True(result.Succeeded, string.Join(", ", result.Errors.Select(e => e.Description)));
        await userManager.AddToRoleAsync(user, "User");

        var (credential, secret) = S3Credential.Create($"{username}-key", user.Id);
        db.S3Credentials.Add(credential);
        await db.SaveChangesAsync();

        return (user.Id, credential.AccessKeyId, secret);
    }

    private async Task<string> CreateBucketForUser(string userId, string bucketName)
    {
        using var scope = factory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ObjeXDbContext>();
        db.Buckets.Add(new Bucket { Name = bucketName, OwnerId = userId });
        await db.SaveChangesAsync();
        return bucketName;
    }
}
