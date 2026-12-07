using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Nala.Tests.Support;

namespace Nala.Tests.Api;

public sealed class AuthentikEndpointTests
{
    private const string Path = "/api/auth/authentik";
    private const string Password = "correct horse battery";
    private static readonly Dictionary<string, string?> Settings = new()
    {
        ["Authentik:Enabled"] = "true",
        ["Authentik:Issuer"] = "https://identity.example/application/o/nala/",
        ["Authentik:ClientId"] = "nala",
        ["Authentik:ClientSecret"] = "test-secret",
        ["Nala:PublicUrl"] = "https://localhost",
        ["Mcp:Enabled"] = "false",
    };

    [Test]
    public async Task Linking_is_opt_in_and_requires_the_Nala_session()
    {
        await using var off = new NalaApiFactory(PostgresContainer.FreshDatabase(SharedPostgres.Container));
        using var ordinary = off.Start();
        var ordinaryState = await ordinary.GetFromJsonAsync<JsonElement>("/api/auth/state");
        Assert.That(ordinaryState.TryGetProperty("authentikEnabled", out _), Is.False);
        foreach (var suffix in new[] { "/sign-in", "/sign-in/callback" })
        {
            using var disabled = await ordinary.GetAsync(Path + suffix);
            Assert.That(disabled.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(disabled.Headers.CacheControl?.NoStore, Is.True);
        }

        await using var on = new NalaApiFactory(PostgresContainer.FreshDatabase(SharedPostgres.Container)) { Settings = Settings };
        using var client = on.Start();
        var authState = await client.GetFromJsonAsync<JsonElement>("/api/auth/state");
        Assert.That(authState.GetProperty("authentikEnabled").GetBoolean(), Is.True);
        using var response = await client.GetAsync(Path);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task Start_requires_antiforgery_and_a_valid_local_password()
    {
        await using var factory = new NalaApiFactory(PostgresContainer.FreshDatabase(SharedPostgres.Container)) { Settings = Settings };
        using var bootstrap = factory.Start();
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        using var setup = await client.PostAsJsonAsync("/api/auth/setup", new
        {
            email = "caregiver@example.com",
            displayName = "Caregiver",
            password = Password,
            language = "en",
            familyName = "Family",
        });
        Assert.That(setup.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        using var missingToken = await client.PostAsync(Path + "/start", Form(Password));
        Assert.That(missingToken.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        using var status = await client.GetAsync(Path);
        Assert.That(status.Headers.CacheControl?.NoStore, Is.True);
        var token = (await status.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("requestToken").GetString();
        using var wrongPassword = await client.PostAsync(Path + "/start", Form("wrong password", token));
        Assert.That(wrongPassword.StatusCode, Is.EqualTo(HttpStatusCode.SeeOther));
        Assert.That(wrongPassword.Headers.Location?.OriginalString, Is.EqualTo("/settings?authentik=failed"));
    }

    private static FormUrlEncodedContent Form(string password, string? token = null) => new(new Dictionary<string, string>
    {
        ["password"] = password,
        ["__RequestVerificationToken"] = token ?? "",
    });
}
