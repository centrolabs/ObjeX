namespace ObjeX.Web.Helpers;

public static class UserRules
{
    // The Admin manages every other account; a Manager manages accounts with the role User only.
    public static bool CanManage(bool actorIsAdmin, string actorId, string targetId, IEnumerable<string> targetRoles) =>
        actorId != targetId && (actorIsAdmin ? !targetRoles.Contains("Admin") : !targetRoles.Any(r => r is "Admin" or "Manager"));

    public static bool CanCreate(bool actorIsAdmin, string role) => role == "User" || actorIsAdmin && role == "Manager";
}
