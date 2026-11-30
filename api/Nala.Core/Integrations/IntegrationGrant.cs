
namespace Nala.Core.Integrations;

public sealed record IntegrationGrant(Guid Id, Guid UserId, Guid FamilyId, string ClientId, string AuthorizationId);

public sealed record IntegrationConnection(Guid Id, string ClientId, string FamilyName);

public interface IIntegrationGrantRepository
{
    Task<bool> ApproveAsync(IntegrationGrant grant, string passwordHash, Guid sessionId, CancellationToken cancellationToken);
    Task<IntegrationGrant?> FindAsync(string authorizationId, Guid userId, CancellationToken cancellationToken);
    Task<IReadOnlyList<IntegrationConnection>> ListAsync(Guid userId, CancellationToken cancellationToken);
    Task<bool> RevokeAsync(Guid userId, Guid grantId, CancellationToken cancellationToken);
    Task RevokeAuthorizationAsync(string authorizationId, CancellationToken cancellationToken);
}
