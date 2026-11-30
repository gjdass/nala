using System.ComponentModel;
using ModelContextProtocol.Server;

namespace Nala.Api.Integrations;

public sealed record McpBabyProfile(Guid Id, string Name, DateOnly BirthDate, int? BirthWeightG,
    decimal? BirthLengthCm, decimal? BirthHeadCircumferenceCm);

[McpServerToolType]
public sealed class McpProfileTool
{
    [McpServerTool(Name = "get_baby_profile", ReadOnly = true, UseStructuredContent = true)]
    [Description("Read a baby's name, birth date and recorded birth measurements in grams and centimetres.")]
    public static async Task<McpBabyProfile> GetAsync(Guid babyId, McpToolPolicy policy, CancellationToken cancellationToken)
    {
        var baby = await policy.RequireBabyAsync(babyId, cancellationToken);
        return new McpBabyProfile(baby.Id, baby.Name, baby.BirthDate, baby.BirthWeightG,
            baby.BirthLengthCm, baby.BirthHeadCircumferenceCm);
    }
}
