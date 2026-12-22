using Microsoft.AspNetCore.Http;
using ObjeX.Api.S3;

namespace ObjeX.Tests.Unit;

/// <summary>The S3 port answers exceptions with an S3 error document; only unknown ones are a 500.</summary>
public class S3ErrorMappingTests
{
    public static TheoryData<Exception, string, int> Cases => new()
    {
        { new BadHttpRequestException("too large", StatusCodes.Status413PayloadTooLarge), S3Errors.EntityTooLarge, 400 },
        { new FileNotFoundException(), S3Errors.NoSuchKey, 404 },
        { new InvalidDataException(), S3Errors.IncompleteBody, 400 },
        { new InvalidOperationException(), S3Errors.InternalError, 500 },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Exception_MapsToItsS3Error(Exception error, string code, int status) =>
        Assert.Equal((code, status), (S3Pipeline.ErrorFor(error).Code, S3Pipeline.ErrorFor(error).Status));
}
