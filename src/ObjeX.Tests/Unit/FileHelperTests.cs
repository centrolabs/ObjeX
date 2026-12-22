using ObjeX.Web.Helpers;

namespace ObjeX.Tests.Unit;

public class FileHelperTests
{
    [Theory]
    [InlineData("test/report#final.pdf", "/api/objects/b/test/report%23final.pdf")]
    [InlineData("a?b.txt", "/api/objects/b/a%3Fb.txt")]
    [InlineData("100%.txt", "/api/objects/b/100%25.txt")]
    [InlineData("with space.txt", "/api/objects/b/with%20space.txt")]
    [InlineData("q&a.txt", "/api/objects/b/q%26a.txt")]
    [InlineData("photos/2024/trip.jpg", "/api/objects/b/photos/2024/trip.jpg")]
    public void ObjectUrl_EncodesEachSegmentAndKeepsSlashes(string key, string expected)
        => Assert.Equal(expected, FileHelper.ObjectUrl("b", key));

    // Browsers resolve "." and ".." segments (also as %2e) before sending, so such keys travel in the query.
    [Theory]
    [InlineData("a/../x.txt", "/api/objects/b?key=a%2F..%2Fx.txt")]
    [InlineData("./x.txt", "/api/objects/b?key=.%2Fx.txt")]
    [InlineData("a..b/x.txt", "/api/objects/b/a..b/x.txt")]
    public void ObjectUrl_DotSegments_GoInTheQuery(string key, string expected)
        => Assert.Equal(expected, FileHelper.ObjectUrl("b", key));

    [Fact]
    public void ObjectUrl_DotSegments_Download_AppendsToTheQuery()
        => Assert.Equal("/api/objects/b?key=..&download=true", FileHelper.ObjectUrl("b", "..", download: true));

    [Fact]
    public void UploadUrl_DotSegments_GoInTheQuery()
        => Assert.Equal("/api/upload/b?key=x%2F.%2Fy", FileHelper.UploadUrl("b", "x/./y"));

    [Fact]
    public void ObjectUrl_Download_AppendsQuery()
        => Assert.Equal("/api/objects/b/report%23final.pdf?download=true", FileHelper.ObjectUrl("b", "report#final.pdf", download: true));

    [Theory]
    [InlineData("photos/2024/trip.jpg", "/api/upload/b/photos/2024/trip.jpg")]
    [InlineData("sub folder/ä #1 100%+x.txt", "/api/upload/b/sub%20folder/%C3%A4%20%231%20100%25%2Bx.txt")]
    [InlineData("/leading.txt", "/api/upload/b//leading.txt")]
    public void UploadUrl_EncodesEachSegmentAndKeepsSlashes(string key, string expected)
        => Assert.Equal(expected, FileHelper.UploadUrl("b", key));

    [Theory]
    [InlineData("photos/2024/trip.jpg", "trip.jpg", "b/photos/2024")]
    [InlineData("trip.jpg", "trip.jpg", "b")]
    [InlineData("a//trip.jpg", "trip.jpg", "b/a/")]
    public void NameAndLocation_SplitAtTheLastSlash(string key, string name, string location)
    {
        Assert.Equal(name, FileHelper.Name(key));
        Assert.Equal(location, FileHelper.Location("b", key));
    }

    [Fact]
    public void FolderZipUrl_EncodesPrefix()
        => Assert.Equal("/api/zip/b?prefix=q%26a%2F", FileHelper.FolderZipUrl("b", "q&a/"));

    [Theory]
    [InlineData("a/", "photos", "a/photos/", null)]
    [InlineData("", "bad\u0001name", null, "control")]
    [InlineData("", "", null, "empty")]
    [InlineData("", "x/y", null, "slash")]
    public void FolderKey_IsValidatedLikeEveryKey(string prefix, string name, string? key, string? errorPart)
    {
        var (built, error) = FileHelper.FolderKey(prefix, name);
        Assert.Equal(key, built);
        if (errorPart is null) Assert.Null(error);
        else Assert.Contains(errorPart, error!, StringComparison.OrdinalIgnoreCase);
    }

    // The palette and the global search open the folder with the object preselected.
    [Theory]
    [InlineData("photos/2024/trip 1.jpg", "/buckets/b?prefix=photos/2024/&select=photos%2F2024%2Ftrip%201.jpg")]
    [InlineData("trip.jpg", "/buckets/b?select=trip.jpg")]
    public void ObjectInFolderUrl_SelectsTheObject(string key, string expected)
        => Assert.Equal(expected, FileHelper.ObjectInFolderUrl("b", key));
}
