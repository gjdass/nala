using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Nala.Core.Babies;
using Nala.Core.Families;
using Nala.Sql;
using Nala.Tests.Support;

namespace Nala.Tests.Postgres.Api;

public partial class McpAuthorizationTests
{
    [Test]
    public async Task ListsExistingAndFutureBabiesInTheApprovedFamily()
    {
        await AddBaby("Existing baby");
        var tokens = await Consent();
        await AddBaby("New baby");

        using var response = await Call(connector, Value(tokens, "access_token"));
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain("Existing baby")
            .And.Contain("New baby").And.Contain("Approved family"));
    }

    [Test]
    public async Task LogoutKeepsAccessAndExplicitRevocationStopsReadsAndRefresh()
    {
        var tokens = await Consent();
        using var logout = await browser.PostAsync("/api/auth/logout", null);
        Assert.That(logout.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        using var afterLogout = await Call(connector, Value(tokens, "access_token"));
        Assert.That(afterLogout.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        using var login = await browser.PostAsJsonAsync("/api/auth/login", new { email = "caregiver@example.test", password = Password });
        Assert.That(login.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var list = JsonNode.Parse(await browser.GetStringAsync("/api/integrations"))!;
        var id = Value(list.AsArray().Single()!, "id");
        using var revoke = await browser.DeleteAsync($"/api/integrations/{id}");
        Assert.That(revoke.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        using var stillSignedIn = await browser.GetAsync("/api/babies");
        Assert.That(stillSignedIn.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        await AssertRevoked(tokens);
    }

    [Test]
    public async Task ChangedPasswordBlocksExistingTokens()
    {
        var tokens = await Consent();
        using var change = await browser.PostAsJsonAsync("/api/account/password", new
        {
            currentPassword = Password,
            newPassword = "a different test password",
        });
        Assert.That(change.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        await AssertRevoked(tokens);
    }

    [Test]
    public async Task ReusedRefreshTokenRevokesTheConnection()
    {
        var tokens = await Consent();
        using var rotated = await Refresh(tokens);
        Assert.That(rotated.StatusCode, Is.EqualTo(HttpStatusCode.OK), await rotated.Content.ReadAsStringAsync());
        var renewed = await Json(rotated);
        using var reused = await Refresh(tokens);
        Assert.That(reused.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        await AssertRevoked(renewed);
    }

    [Test]
    public async Task ConcurrentRefreshRevokesTheConnectionOnReuse()
    {
        var tokens = await Consent();
        var responses = await Task.WhenAll(Refresh(tokens), Refresh(tokens));
        using var first = responses[0];
        using var second = responses[1];
        Assert.That(responses.Select(response => response.StatusCode),
            Is.EquivalentTo(new[] { HttpStatusCode.OK, HttpStatusCode.BadRequest }));
        await AssertRevoked(await Json(responses.Single(response => response.IsSuccessStatusCode)));
    }

    [Test]
    public async Task OtherFamilyRequiresSeparateConsentAndLosingMembershipPreventsReuseAfterRejoining()
    {
        using var other = await OtherFamily.CreateAsync(factory);
        var userId = await CaregiverId(browser);
        var family = other.FamilyId.ToString();
        await JoinAsync(other.FamilyId, Guid.Parse(userId));

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NalaDbContext>();
            db.Set<Baby>().Add(new Baby
            {
                Id = Guid.NewGuid(),
                FamilyId = other.FamilyId,
                Name = "Other baby",
                BirthDate = new DateOnly(2025, 1, 1),
                CreatedAt = clock.Now,
                CreatedByUserId = other.UserId,
            });
            await db.SaveChangesAsync();
        }

        var approved = Value((await Families(browser)).Single(row => Value(row!, "id") != family)!, "id");
        await AddBaby("Approved baby", approved);
        var first = await Consent(familyId: approved);
        using var firstRead = await Call(connector, Value(first, "access_token"));
        Assert.That(await firstRead.Content.ReadAsStringAsync(), Does.Contain("Approved baby").And.Not.Contain("Other baby"));

        var second = await Consent(familyId: family);
        using var secondRead = await Call(connector, Value(second, "access_token"));
        Assert.That(await secondRead.Content.ReadAsStringAsync(), Does.Contain("Other baby").And.Not.Contain("Approved baby"));

        using var removed = await other.Client.PostAsync($"/api/families/{family}/members/{userId}/remove", null);
        Assert.That(removed.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        await AssertRevoked(second);
        await JoinAsync(other.FamilyId, Guid.Parse(userId));
        await AssertRevoked(second);
        using var remains = await Call(connector, Value(first, "access_token"));
        Assert.That(remains.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task PasswordResetAndAccountDeletionBlockIssuedCredentials()
    {
        using var other = await OtherFamily.CreateAsync(factory);
        using var caregiver = NewClient();
        using var signIn = await caregiver.PostAsJsonAsync("/api/auth/login",
            new { email = "carl@mail.com", password = OtherFamily.Password });
        Assert.That(signIn.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var tokens = await Consent(caregiver);
        using var resetLink = await browser.PostAsync($"/api/admin/users/{other.UserId}/reset-link", null);
        Assert.That(resetLink.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var resetToken = Value(await Json(resetLink), "token");
        using var reset = await caregiver.PostAsJsonAsync($"/api/auth/password-resets/{resetToken}", new { password = Password });
        Assert.That(reset.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        await AssertRevoked(tokens);

        var afterReset = await Consent(caregiver);
        using var delete = await caregiver.SendAsync(new HttpRequestMessage(HttpMethod.Delete, "/api/account")
        {
            Content = JsonContent.Create(new { password = Password }),
        });
        Assert.That(delete.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        await AssertRevoked(afterReset);
    }

    [Test]
    public async Task RevokingOneProviderPreservesTheOtherAndOtherCaregiversCannotRevoke()
    {
        using var other = await OtherFamily.CreateAsync(factory);
        using var otherBrowser = NewClient();
        using var signedIn = await otherBrowser.PostAsJsonAsync("/api/auth/login",
            new { email = "carl@mail.com", password = OtherFamily.Password });
        Assert.That(signedIn.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var chatgpt = await Consent();
        var claude = await Consent(clientId: "https://claude.ai/oauth/mcp-oauth-client-metadata",
            callback: "https://claude.ai/api/mcp/auth_callback");

        var connections = JsonNode.Parse(await browser.GetStringAsync("/api/integrations"))!.AsArray();
        var id = Value(connections.Single(connection => Value(connection!, "clientName") == "ChatGPT")!, "id");
        using var denied = await otherBrowser.DeleteAsync($"/api/integrations/{id}");
        Assert.That(denied.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        using var revoked = await browser.DeleteAsync($"/api/integrations/{id}");
        Assert.That(revoked.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        await AssertRevoked(chatgpt);
        using var otherRead = await Call(connector, Value(claude, "access_token"));
        Assert.That(otherRead.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    private async Task JoinAsync(Guid familyId, Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NalaDbContext>();
        db.Set<Membership>().Add(new Membership { FamilyId = familyId, UserId = userId, Role = FamilyRole.Member, JoinedAt = clock.Now });
        await db.SaveChangesAsync();
    }

    private static async Task<string> CaregiverId(HttpClient client)
    {
        var state = JsonNode.Parse(await client.GetStringAsync("/api/auth/state"))!;
        return Value(state["user"]!, "id");
    }

    private static async Task<JsonArray> Families(HttpClient client) =>
        JsonNode.Parse(await client.GetStringAsync("/api/families"))!.AsArray();

    private async Task AssertRevoked(JsonNode tokens)
    {
        using var read = await Call(connector, Value(tokens, "access_token"));
        Assert.That(read.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        using var refresh = await Refresh(tokens);
        Assert.That(refresh.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(Value(await Json(refresh), "error"), Is.EqualTo("invalid_grant"));
    }

    private Task<HttpResponseMessage> Refresh(JsonNode tokens) => PostForm(connector, "/api/oauth/token", new()
    {
        ["grant_type"] = "refresh_token",
        ["client_id"] = ClientId,
        ["resource"] = Resource,
        ["refresh_token"] = Value(tokens, "refresh_token"),
    });

    private async Task AddBaby(string name, string? familyId = null)
    {
        familyId ??= Value((await Families(browser))[0]!, "id");
        using var response = await browser.PostAsJsonAsync("/api/babies", new
        {
            familyId,
            name,
            birthDate = "2025-01-01",
        });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created), await response.Content.ReadAsStringAsync());
    }
}
