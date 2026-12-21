using System.Net;
using Microsoft.Extensions.DependencyInjection;
using ObjeX.Core.Interfaces;
using ObjeX.Core.Models;

namespace ObjeX.Tests.Integration;

public class S3BucketCrudTests(ObjeXFactory factory) : IClassFixture<ObjeXFactory>
{
    private readonly HttpClient _client = factory.CreateS3Client();

    [Fact]
    public async Task CreateBucket_ListBuckets_HeadBucket_DeleteBucket()
    {
        var bucket = "crud-lifecycle-" + Guid.NewGuid().ToString("N")[..6] + "xx";

        // Create
        var putRequest = new HttpRequestMessage(HttpMethod.Put, $"/{bucket}");
        S3RequestSigner.SignRequest(putRequest, factory.AccessKeyId, factory.SecretAccessKey);
        var putResponse = await _client.SendAsync(putRequest, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, putResponse.StatusCode);

        // List — should contain the bucket
        var listRequest = new HttpRequestMessage(HttpMethod.Get, "/");
        S3RequestSigner.SignRequest(listRequest, factory.AccessKeyId, factory.SecretAccessKey);
        var listResponse = await _client.SendAsync(listRequest, TestContext.Current.CancellationToken);
        var listXml = await listResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains(bucket, listXml);

        // HEAD
        var headRequest = new HttpRequestMessage(HttpMethod.Head, $"/{bucket}");
        S3RequestSigner.SignRequest(headRequest, factory.AccessKeyId, factory.SecretAccessKey);
        var headResponse = await _client.SendAsync(headRequest, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, headResponse.StatusCode);

        // Delete
        var deleteRequest = new HttpRequestMessage(HttpMethod.Delete, $"/{bucket}");
        S3RequestSigner.SignRequest(deleteRequest, factory.AccessKeyId, factory.SecretAccessKey);
        var deleteResponse = await _client.SendAsync(deleteRequest, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);

        // HEAD after delete — should fail (404 or 403 for non-existent bucket)
        var headAfterDelete = new HttpRequestMessage(HttpMethod.Head, $"/{bucket}");
        S3RequestSigner.SignRequest(headAfterDelete, factory.AccessKeyId, factory.SecretAccessKey);
        var headDeletedResponse = await _client.SendAsync(headAfterDelete, TestContext.Current.CancellationToken);
        Assert.True(
            headDeletedResponse.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden,
            $"Expected 404 or 403 for deleted bucket, got {(int)headDeletedResponse.StatusCode}");
    }

    [Fact]
    public async Task CreateBucket_OwnBucketAgain_Succeeds()
    {
        var bucket = "dup-bucket-" + Guid.NewGuid().ToString("N")[..6] + "xx";

        var put1 = new HttpRequestMessage(HttpMethod.Put, $"/{bucket}");
        S3RequestSigner.SignRequest(put1, factory.AccessKeyId, factory.SecretAccessKey);
        var response1 = await _client.SendAsync(put1, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response1.StatusCode);

        var put2 = new HttpRequestMessage(HttpMethod.Put, $"/{bucket}");
        S3RequestSigner.SignRequest(put2, factory.AccessKeyId, factory.SecretAccessKey);
        var response2 = await _client.SendAsync(put2, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response2.StatusCode);

        // Cleanup
        var del = new HttpRequestMessage(HttpMethod.Delete, $"/{bucket}");
        S3RequestSigner.SignRequest(del, factory.AccessKeyId, factory.SecretAccessKey);
        await _client.SendAsync(del, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task CreateBucket_InvalidName_ReturnsError()
    {
        var putRequest = new HttpRequestMessage(HttpMethod.Put, "/AB");
        S3RequestSigner.SignRequest(putRequest, factory.AccessKeyId, factory.SecretAccessKey);
        var response = await _client.SendAsync(putRequest, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains("InvalidBucketName", body);
    }

    [Fact]
    public async Task DeleteBucket_NonEmpty_Returns409()
    {
        var bucket = "nonempty-" + Guid.NewGuid().ToString("N")[..6] + "xx";

        // Create bucket
        var createBucket = new HttpRequestMessage(HttpMethod.Put, $"/{bucket}");
        S3RequestSigner.SignRequest(createBucket, factory.AccessKeyId, factory.SecretAccessKey);
        await _client.SendAsync(createBucket, TestContext.Current.CancellationToken);

        // Upload an object
        var content = "data"u8.ToArray();
        var putObj = new HttpRequestMessage(HttpMethod.Put, $"/{bucket}/file.txt");
        putObj.Content = new ByteArrayContent(content);
        S3RequestSigner.SignRequest(putObj, factory.AccessKeyId, factory.SecretAccessKey, content);
        await _client.SendAsync(putObj, TestContext.Current.CancellationToken);

        // Try to delete bucket — should fail
        var deleteBucket = new HttpRequestMessage(HttpMethod.Delete, $"/{bucket}");
        S3RequestSigner.SignRequest(deleteBucket, factory.AccessKeyId, factory.SecretAccessKey);
        var response = await _client.SendAsync(deleteBucket, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains("BucketNotEmpty", body);

        // Cleanup: delete object then bucket
        var delObj = new HttpRequestMessage(HttpMethod.Delete, $"/{bucket}/file.txt");
        S3RequestSigner.SignRequest(delObj, factory.AccessKeyId, factory.SecretAccessKey);
        await _client.SendAsync(delObj, TestContext.Current.CancellationToken);
        var delBucket = new HttpRequestMessage(HttpMethod.Delete, $"/{bucket}");
        S3RequestSigner.SignRequest(delBucket, factory.AccessKeyId, factory.SecretAccessKey);
        await _client.SendAsync(delBucket, TestContext.Current.CancellationToken);
    }

    // The S3 delete checks emptiness inside the delete's own transaction, so a PUT that landed first is never dropped.
    [Fact]
    public async Task DeleteBucket_OnlyIfEmpty_KeepsABucketWithAnObject()
    {
        using var scope = factory.CreateScope();
        var metadata = scope.ServiceProvider.GetRequiredService<IMetadataService>();
        var owner = (await metadata.GetBucketAsync("test-bucket", ctk: TestContext.Current.CancellationToken))!.OwnerId;
        await metadata.CreateBucketAsync(new Bucket { Name = "delete-race", OwnerId = owner }, ctk: TestContext.Current.CancellationToken);
        await metadata.SaveObjectAsync(new BlobObject { BucketName = "delete-race", Key = "landed.txt", ETag = "e", Size = 1 }, ctk: TestContext.Current.CancellationToken);

        Assert.False(await metadata.DeleteBucketAsync("delete-race", owner, false, onlyIfEmpty: true, ctk: TestContext.Current.CancellationToken));
        Assert.True(await metadata.ExistsObjectAsync("delete-race", "landed.txt", TestContext.Current.CancellationToken));
    }
}
