using ObjeX.Web.Helpers;

namespace ObjeX.Tests.Unit;

public class QuotaInputTests
{
    private const long GiB = 1024L * 1024 * 1024;

    [Fact]
    public void WithoutOwnQuota_TheFieldIsZero_AndSavingKeepsTheDefault() =>
        Assert.Null(QuotaInput.Bytes(QuotaInput.Gb(null), null));

    [Fact]
    public void AnUnchangedField_KeepsTheStoredBytes() =>
        Assert.Equal(1234567890L, QuotaInput.Bytes(QuotaInput.Gb(1234567890L), 1234567890L));

    [Fact]
    public void FractionsOfAGb_AreKept() =>
        Assert.Equal(GiB + GiB / 2, QuotaInput.Bytes(1.5m, null));

    [Fact]
    public void Zero_ClearsTheOwnQuota() =>
        Assert.Null(QuotaInput.Bytes(0, 5 * GiB));
}
