using ObjeX.Web.Helpers;

namespace ObjeX.Tests.Unit;

public class UserRulesTests
{
    [Theory]
    [InlineData(true, "User", true)]
    [InlineData(true, "Manager", true)]
    [InlineData(true, "Admin", false)]
    [InlineData(false, "User", true)]
    [InlineData(false, "Manager", false)]
    [InlineData(false, "Admin", false)]
    public void Manage_DependsOnTheTargetRole(bool actorIsAdmin, string targetRole, bool allowed) =>
        Assert.Equal(allowed, UserRules.CanManage(actorIsAdmin, "actor", "target", [targetRole]));

    [Fact]
    public void NobodyManagesTheirOwnAccount() =>
        Assert.False(UserRules.CanManage(true, "me", "me", ["User"]));

    [Theory]
    [InlineData(true, "Manager", true)]
    [InlineData(false, "Manager", false)]
    [InlineData(false, "User", true)]
    [InlineData(true, "Admin", false)]
    public void Create_ManagersCreateUsersOnly(bool actorIsAdmin, string role, bool allowed) =>
        Assert.Equal(allowed, UserRules.CanCreate(actorIsAdmin, role));
}
