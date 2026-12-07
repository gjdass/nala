namespace Nala.Sql.Auth;

public sealed class AuthentikLinkIntent
{
    public Guid Id { get; init; }
    public Guid UserId { get; init; }
    public Guid SessionId { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset ExpiresAt { get; init; }
    public string? Issuer { get; init; }
    public string? Subject { get; init; }
    public string? Label { get; init; }
}
