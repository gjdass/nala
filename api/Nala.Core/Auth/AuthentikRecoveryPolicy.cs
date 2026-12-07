namespace Nala.Core.Auth;

public enum AuthentikRecoveryAction
{
    Start,
    Cancel,
    Revoke,
}

public sealed record AuthentikLinkStatus(bool Linked, bool HasHistory, DateTimeOffset? RecoveryExpiresAt)
{
    public bool RecoveryRequired => HasHistory && !Linked;
    public bool CanLink => !RecoveryRequired || RecoveryExpiresAt is not null;
}

public static class AuthentikRecoveryPolicy
{
    public static readonly TimeSpan ApprovalLifetime = TimeSpan.FromMinutes(30);

    public static bool CanManage(Users.User actor, Guid targetId, AuthentikRecoveryAction action) =>
        actor.IsAdmin && (actor.Id != targetId || action == AuthentikRecoveryAction.Revoke);
}
