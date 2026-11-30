using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Nala.Core.Integrations;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Nala.Api.Integrations;

[McpServerToolType]
public sealed class ListBabiesTool
{
    [McpServerTool(Name = "list_babies", ReadOnly = true, UseStructuredContent = true)]
    [Description("List the IDs, names and family names of babies in the family approved for this connection.")]
    public static async Task<IReadOnlyList<IntegrationBaby>> ListAsync(
        IHttpContextAccessor accessor, IntegrationGrantService grants, CancellationToken cancellationToken)
    {
        var principal = accessor.HttpContext?.User;
        if (principal is null || !principal.HasScope(McpOptions.Scope) ||
            !Guid.TryParse(principal.GetClaim(Claims.Subject), out var userId) ||
            principal.GetAuthorizationId() is not { } authorizationId ||
            await grants.FindActiveAsync(authorizationId, userId, cancellationToken) is not { } grant)
        {
            throw new McpException("This connection no longer has access.");
        }

        return await grants.ListBabiesAsync(grant, cancellationToken);
    }
}
