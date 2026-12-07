namespace Nala.Sql.Auth;

/// <summary>A short-lived administrator approval for a single existing account.</summary>
public sealed class AuthentikRecovery
{
    public Guid UserId { get; init; }
    public DateTimeOffset ExpiresAt { get; init; }
}
