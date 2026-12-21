using Nala.Core.Babies;

namespace Nala.Tests.Postgres.Api;

public partial class McpAuthorizationTests
{
    [Test]
    public async Task LimitsCallsPerGrant()
    {
        var babyId = await ReadBabyId();
        var tokens = await Consent();
        for (var i = 0; i < 60; i++)
            await ReadTool(tokens, "get_baby_profile", new { babyId });
        AssertToolError(await Tool(tokens, "get_baby_profile", new { babyId }), "rate limit");
        clock.Now += TimeSpan.FromMinutes(1);
        await ReadTool(tokens, "get_baby_profile", new { babyId });
    }

    [Test]
    public async Task AuditOmitsCredentialsAndChildData()
    {
        var babyId = await ReadBabyId();
        var tokens = await Consent();
        await ReadTool(tokens, "get_baby_profile", new { babyId });
        var audit = factory.Logs.Single(line => line.Contains("MCP tool get_baby_profile", StringComparison.Ordinal));
        Assert.That(audit, Does.Contain("success").And.Contain("duration")
            .And.Not.Contain("Synthetic baby").And.Not.Contain(babyId).And.Not.Contain(Value(tokens, "access_token")));
    }
    private readonly ReadGate babyReadGate = new();

    [Test]
    public async Task ConcurrentCallsAreBoundedPerGrant()
    {
        var babyId = await ReadBabyId();
        var tokens = await Consent();
        var other = await Consent(clientId: "https://claude.ai/oauth/mcp-oauth-client-metadata",
            callback: "https://claude.ai/api/mcp/auth_callback");

        babyReadGate.Block = true;
        var first = ReadTool(tokens, "get_baby_profile", new { babyId });
        var second = ReadTool(tokens, "get_baby_profile", new { babyId });
        try
        {
            await babyReadGate.TwoEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            AssertToolError(await Tool(tokens, "get_baby_profile", new { babyId }), "two tool calls running");
            babyReadGate.UnblockedBabyId = Guid.Parse(babyId);
            await ReadTool(other, "get_baby_profile", new { babyId });
        }
        finally
        {
            babyReadGate.Resume.TrySetResult();
        }

        await Task.WhenAll(first, second);
        await ReadTool(tokens, "get_baby_profile", new { babyId });
    }

    private sealed class ReadGate
    {
        public bool Block { get; set; }
        public Guid? UnblockedBabyId { get; set; }
        public int Entered;
        public TaskCompletionSource TwoEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class BlockingBabyRepository(IBabyRepository original, ReadGate gate) : IBabyRepository
    {
        public async Task<Baby?> GetAsync(Guid id, CancellationToken cancellationToken = default)
        {
            if (gate.Block && gate.UnblockedBabyId != id)
            {
                if (Interlocked.Increment(ref gate.Entered) == 2)
                    gate.TwoEntered.TrySetResult();
                await gate.Resume.Task.WaitAsync(cancellationToken);
            }

            return await original.GetAsync(id, cancellationToken);
        }

        public Task<IReadOnlyList<Guid>> ListIdsForUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
            original.ListIdsForUserAsync(userId, cancellationToken);
        public Task<bool> IsAccessibleAsync(Guid userId, Guid babyId, CancellationToken cancellationToken = default) =>
            original.IsAccessibleAsync(userId, babyId, cancellationToken);
        public Task AddAsync(Baby baby, CancellationToken cancellationToken = default) => original.AddAsync(baby, cancellationToken);
        public Task DeleteAsync(Baby baby, CancellationToken cancellationToken = default) => original.DeleteAsync(baby, cancellationToken);
        public Task UpdateAsync(Baby baby, CancellationToken cancellationToken = default) => original.UpdateAsync(baby, cancellationToken);
        public Task<IReadOnlyList<Baby>> ListForUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
            original.ListForUserAsync(userId, cancellationToken);
    }

}
