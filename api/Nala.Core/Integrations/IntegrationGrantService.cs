using Nala.Core.Babies;
using Nala.Core.Families;
using Nala.Core.Users;

namespace Nala.Core.Integrations;

public sealed record IntegrationBaby(Guid Id, string Name, string FamilyName);

public sealed class IntegrationGrantService(
    IIntegrationGrantRepository grants,
    IUserRepository users,
    FamilyAccess access,
    FamilyService families,
    BabyService babies)
{
    public async Task<bool> ApproveAsync(User user, Guid sessionId, Guid familyId, string clientId, string authorizationId,
        CancellationToken cancellationToken)
    {
        if (user.DeletedAt is not null || user.PasswordHash is not { } hash ||
            await access.RoleInAsync(user, familyId, cancellationToken) is null)
        {
            return false;
        }

        var grant = new IntegrationGrant(Guid.NewGuid(), user.Id, familyId, clientId, authorizationId);
        return await grants.ApproveAsync(grant, hash, sessionId, cancellationToken);
    }

    public async Task<IntegrationGrant?> FindActiveAsync(string authorizationId, Guid userId, CancellationToken cancellationToken) =>
        (await FindActiveReadAsync(authorizationId, userId, cancellationToken))?.Grant;

    public async Task<(IntegrationGrant Grant, User User)?> FindActiveReadAsync(
        string authorizationId, Guid userId, CancellationToken cancellationToken)
    {
        var grant = await grants.FindAsync(authorizationId, userId, cancellationToken);
        if (grant is null || await users.GetByIdAsync(userId, cancellationToken) is not { DeletedAt: null } user ||
            await access.RoleInAsync(user, grant.FamilyId, cancellationToken) is null)
        {
            return null;
        }

        return (grant, user);
    }

    public async Task<bool> IsCurrentAsync(IntegrationGrant grant, CancellationToken cancellationToken) =>
        await grants.FindAsync(grant.AuthorizationId, grant.UserId, cancellationToken) is not null;

    public async Task<IReadOnlyList<IntegrationBaby>> ListBabiesAsync(IntegrationGrant grant, CancellationToken cancellationToken)
    {
        if (await users.GetByIdAsync(grant.UserId, cancellationToken) is not { DeletedAt: null } user)
        {
            return [];
        }

        var family = (await families.ListAsync(user, cancellationToken)).SingleOrDefault(family => family.Family.Id == grant.FamilyId);
        if (family is null)
        {
            return [];
        }

        var results = (await babies.ListAsync(user, cancellationToken))
            .Where(baby => baby.FamilyId == grant.FamilyId)
            .Select(baby => new IntegrationBaby(baby.Id, baby.Name, family.Family.Name))
            .ToList();
        // Recheck after the domain reads so a membership removed and re-added in the meantime cannot revive a grant.
        return await IsCurrentAsync(grant, cancellationToken) ? results : [];
    }

    public Task<IReadOnlyList<IntegrationConnection>> ListAsync(User user, CancellationToken cancellationToken) =>
        grants.ListAsync(user.Id, cancellationToken);

    public Task<bool> RevokeAsync(User user, Guid grantId, CancellationToken cancellationToken) =>
        grants.RevokeAsync(user.Id, grantId, cancellationToken);
}
