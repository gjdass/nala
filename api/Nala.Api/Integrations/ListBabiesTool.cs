using System.ComponentModel;
using ModelContextProtocol.Server;
using Nala.Core.Integrations;

namespace Nala.Api.Integrations;

[McpServerToolType]
public sealed class ListBabiesTool
{
    [McpServerTool(Name = "list_babies", ReadOnly = true, UseStructuredContent = true)]
    [Description("List the IDs, names and family names of babies in the family approved for this connection.")]
    public static Task<IReadOnlyList<IntegrationBaby>> ListAsync(
        McpToolPolicy policy, IntegrationGrantService grants, CancellationToken cancellationToken) =>
        grants.ListBabiesAsync(policy.Grant, cancellationToken);
}
