using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Nala.Core.Auth;
using Nala.Core.Families;
using Nala.Core.Integrations;
using Nala.Sql;
using Nala.Tests.Support;

namespace Nala.Tests.Postgres.Api;

[Category("Postgres")]
public sealed class AuthentikOidcTests : PostgresApiTest
{
    private const string Path = "/api/auth/authentik";
    private const string Issuer = "https://identity.example/application/o/nala/";
    private const string Password = "correct horse battery";

    [TestCase("valid")]
    [TestCase("nonce")]
    [TestCase("issuer")]
    [TestCase("audience")]
    [TestCase("signature")]
    [TestCase("unsigned")]
    [TestCase("expired")]
    [TestCase("state")]
    [TestCase("correlation")]
    [TestCase("freshness")]
    public async Task Callback_requires_a_valid_fresh_proof_and_confirmation_from_the_originating_session(string scenario)
    {
        using var provider = new Provider(scenario);
        await using var factory = CreateFactory(provider);
        using var bootstrap = factory.Start();
        using var client = factory.CreateClient(new()
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = false,
        });

        using var setup = await client.PostAsJsonAsync("/api/auth/setup", new
        {
            email = "caregiver@example.com",
            displayName = "Caregiver",
            password = Password,
            language = "en",
            familyName = "Family",
        });
        Assert.That(setup.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var state = await setup.Content.ReadFromJsonAsync<JsonElement>();
        var userId = state.GetProperty("user").GetProperty("id").GetGuid();
        var sessionCookie = Cookies(setup).Single(value => value.StartsWith("nala.session="));

        using var status = await SendAsync(client, HttpMethod.Get, Path, [sessionCookie]);
        var requestToken = (await status.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("requestToken").GetString()!;
        string[] localCookies = [sessionCookie, .. Cookies(status)];
        using var challenge = await SendAsync(client, HttpMethod.Post, Path + "/start", localCookies,
            ("__RequestVerificationToken", requestToken), ("password", Password));
        Assert.That(challenge.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        var parameters = QueryHelpers.ParseQuery(challenge.Headers.Location!.Query);
        Assert.That(parameters["redirect_uri"].ToString(), Is.EqualTo("https://localhost" + Path + "/callback"));
        Assert.That(parameters["code_challenge_method"].ToString(), Is.EqualTo("S256"));
        Assert.That(parameters["prompt"].ToString(), Is.EqualTo("login"));
        Assert.That(parameters["max_age"].ToString(), Is.EqualTo("0"));
        provider.Nonce = parameters["nonce"].ToString();

        var callback = QueryHelpers.AddQueryString(Path + "/callback", new Dictionary<string, string?>
        {
            ["code"] = "one-time-code",
            ["state"] = scenario == "state" ? "invalid-state" : parameters["state"].ToString(),
        });
        // A cross-site top-level callback receives OIDC cookies, while the Strict Nala session is absent.
        var oidcCookies = scenario == "correlation" ? [] : Cookies(challenge);
        using var returned = await SendAsync(client, HttpMethod.Get, callback, oidcCookies);
        Assert.That(returned.StatusCode, Is.EqualTo(HttpStatusCode.SeeOther));
        Assert.That(returned.Headers.CacheControl?.NoStore, Is.True);
        Assert.That(Cookies(returned).Any(value => value.StartsWith("nala.session=")), Is.False);
        if (scenario != "valid")
        {
            Assert.That(returned.Headers.Location?.OriginalString, Is.EqualTo("/settings?authentik=failed"));
            Assert.That(Cookies(returned).Any(value => value.StartsWith("__Host-nala.authentik-review=")), Is.False);
            return;
        }

        Assert.That(returned.Headers.Location?.OriginalString, Is.EqualTo("/settings?authentik=review"), provider.Failure?.ToString());
        Assert.That(provider.TokenRequest, Does.Contain("code_verifier=").And.Contain("client_secret=test-secret"));
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NalaDbContext>();
        Assert.That(await db.Set<AuthentikIdentityLink>().AnyAsync(), Is.False);

        using var replay = await SendAsync(client, HttpMethod.Get, callback, Cookies(challenge));
        Assert.That(replay.Headers.Location?.OriginalString, Is.EqualTo("/settings?authentik=failed"));
        string[] reviewCookies = [.. localCookies, Cookies(returned).Single(value => value.StartsWith("__Host-nala.authentik-review="))];
        using var review = await SendAsync(client, HttpMethod.Get, Path, reviewCookies);
        var proof = await review.Content.ReadFromJsonAsync<JsonElement>();
        Assert.That(proof.GetProperty("account").GetString(), Is.EqualTo("provider-caregiver"));
        var id = proof.GetProperty("reviewId").GetString()!;
        using var mismatchedReview = await SendAsync(client, HttpMethod.Post, Path + "/confirm", reviewCookies,
            ("__RequestVerificationToken", requestToken), ("reviewId", Guid.NewGuid().ToString("N")));
        Assert.That(mismatchedReview.Headers.Location?.OriginalString, Is.EqualTo("/settings?authentik=failed"));
        Assert.That(await db.Set<AuthentikIdentityLink>().AnyAsync(), Is.False);

        using var confirmed = await SendAsync(client, HttpMethod.Post, Path + "/confirm", reviewCookies,
            ("__RequestVerificationToken", requestToken), ("reviewId", id));
        Assert.That(confirmed.Headers.Location?.OriginalString, Is.EqualTo("/settings?authentik=linked"));
        var link = await db.Set<AuthentikIdentityLink>().SingleAsync();
        Assert.That((link.UserId, link.Issuer, link.Subject), Is.EqualTo((userId, Issuer, "local-id-from-provider")));
        Assert.That(await db.Set<Session>().CountAsync(), Is.EqualTo(1));
    }

    [TestCase("valid")]
    [TestCase("unlinked")]
    [TestCase("retired")]
    [TestCase("deleted")]
    [TestCase("nonce")]
    [TestCase("issuer")]
    [TestCase("audience")]
    [TestCase("azp")]
    [TestCase("signature")]
    [TestCase("unsigned")]
    [TestCase("expired")]
    [TestCase("state")]
    [TestCase("correlation")]
    [TestCase("cancelled")]
    public async Task App_sign_in_issues_an_ordinary_session_only_for_a_verified_active_link(string scenario)
    {
        using var provider = new Provider(scenario);
        await using var factory = CreateFactory(provider);
        using var bootstrap = factory.Start();
        using var client = factory.CreateClient(new()
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = false,
        });

        using var setup = await client.PostAsJsonAsync("/api/auth/setup", new
        {
            email = "same@example.com",
            displayName = "Caregiver",
            password = Password,
            language = "fr",
            familyName = "Family",
        });
        setup.EnsureSuccessStatusCode();
        var userId = (await setup.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("user").GetProperty("id").GetGuid();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NalaDbContext>();
        if (scenario != "unlinked")
        {
            db.Add(new AuthentikIdentityLink
            {
                Issuer = Issuer,
                Subject = "local-id-from-provider",
                UserId = userId,
                CreatedAt = DateTimeOffset.UtcNow,
                RetiredAt = scenario == "retired" ? DateTimeOffset.UtcNow : null,
            });
            await db.SaveChangesAsync();
        }
        if (scenario == "deleted")
        {
            await db.Set<Nala.Core.Users.User>().ExecuteUpdateAsync(update =>
                update.SetProperty(user => user.DeletedAt, DateTimeOffset.UtcNow));
        }

        string? existingFamilies = null;
        if (scenario == "valid")
        {
            using var original = await SendAsync(client, HttpMethod.Get, "/api/families",
                [Cookies(setup).Single(value => value.StartsWith("nala.session="))]);
            original.EnsureSuccessStatusCode();
            existingFamilies = await original.Content.ReadAsStringAsync();
        }

        var signIn = Path + "/sign-in";
        using var challenge = await client.GetAsync(signIn + "?returnUrl=https://other.example/");
        Assert.That(challenge.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(challenge.Headers.CacheControl?.NoStore, Is.True);
        var parameters = QueryHelpers.ParseQuery(challenge.Headers.Location!.Query);
        Assert.That(parameters["redirect_uri"].ToString(), Is.EqualTo("https://localhost" + signIn + "/callback"));
        Assert.That(parameters["code_challenge_method"].ToString(), Is.EqualTo("S256"));
        Assert.That(parameters["scope"].ToString(), Is.EqualTo("openid"));
        Assert.That(parameters.ContainsKey("prompt"), Is.False);
        provider.Nonce = parameters["nonce"].ToString();
        var callback = QueryHelpers.AddQueryString(signIn + "/callback", new Dictionary<string, string?>
        {
            [scenario == "cancelled" ? "error" : "code"] = scenario == "cancelled" ? "access_denied" : "one-time-code",
            ["state"] = scenario == "state" ? "invalid-state" : parameters["state"].ToString(),
        });
        var oidcCookies = scenario == "correlation" ? [] : Cookies(challenge);

        using var returned = await SendAsync(client, HttpMethod.Get, callback, oidcCookies);
        Assert.That(returned.StatusCode, Is.EqualTo(HttpStatusCode.SeeOther));
        Assert.That(returned.Headers.CacheControl?.NoStore, Is.True);
        Assert.That(returned.Headers.Location?.OriginalString,
            Is.EqualTo(scenario == "valid" ? "/login?authentik=returned" : "/login?authentik=failed"), provider.Failure?.ToString());
        var session = Cookies(returned).SingleOrDefault(value => value.StartsWith("nala.session="));
        if (scenario != "valid")
        {
            Assert.That(session, Is.Null);
            Assert.That(await db.Set<Session>().CountAsync(), Is.EqualTo(1));
            return;
        }

        Assert.That(session, Is.Not.Null);
        Assert.That(returned.Headers.GetValues("Set-Cookie").Single(value => value.StartsWith("nala.session=")).ToLowerInvariant(),
            Does.Contain("samesite=strict").And.Contain("secure").And.Contain("httponly"));
        using var state = await SendAsync(client, HttpMethod.Get, "/api/auth/state", [session!]);
        var user = (await state.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("user");
        Assert.That(user.GetProperty("id").GetGuid(), Is.EqualTo(userId));
        Assert.That(user.GetProperty("email").GetString(), Is.EqualTo("same@example.com"));
        Assert.That(user.GetProperty("language").GetString(), Is.EqualTo("fr"));
        Assert.That(user.GetProperty("isAdmin").GetBoolean(), Is.True);
        using var families = await SendAsync(client, HttpMethod.Get, "/api/families", [session!]);
        Assert.That(families.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await families.Content.ReadAsStringAsync(), Is.EqualTo(existingFamilies));
        using var staleAccount = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout");
        staleAccount.Headers.Add("Cookie", session);
        staleAccount.Headers.Add("X-Nala-Account", Guid.NewGuid().ToString());
        using var refused = await client.SendAsync(staleAccount);
        Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.PreconditionFailed));
        Assert.That(await db.Set<Session>().CountAsync(), Is.EqualTo(2));
    }

    [TestCase("replace")]
    [TestCase("cancel")]
    [TestCase("incident")]
    [TestCase("expired")]
    public async Task Recovery_requires_an_admin_then_the_caregivers_existing_account_and_fresh_provider_proof(string scenario)
    {
        using var provider = new Provider("valid") { Subject = "replacement-fixture" };
        var time = new FixedTimeProvider(DateTimeOffset.UtcNow);
        await using var factory = CreateFactory(provider, time);
        using var admin = factory.Start();
        using var caregiver = factory.CreateClient(new()
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
        });
        var setup = await admin.PostAsJsonAsync("/api/auth/setup", new
        {
            email = "admin@example.com",
            displayName = "Admin",
            password = Password,
            language = "en",
            familyName = "Admin family",
        });
        setup.EnsureSuccessStatusCode();
        var adminId = (await setup.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("user").GetProperty("id").GetGuid();
        Assert.That((await admin.PostAsync($"{Path}/admin/{adminId}/start", null)).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        var invitation = await admin.PostAsync("/api/admin/invitations", null);
        invitation.EnsureSuccessStatusCode();
        var inviteToken = (await invitation.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();
        var register = await caregiver.PostAsJsonAsync($"/api/auth/invitations/{inviteToken}/register", new
        {
            email = "caregiver@example.com",
            displayName = "Caregiver",
            password = Password,
            language = "fr",
            familyName = "Caregiver family",
        });
        register.EnsureSuccessStatusCode();
        var userId = (await register.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("user").GetProperty("id").GetGuid();
        var families = await caregiver.GetStringAsync("/api/families");
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NalaDbContext>();
        db.Add(new AuthentikIdentityLink
        {
            Issuer = Issuer,
            Subject = "retired-fixture",
            UserId = userId,
            CreatedAt = DateTimeOffset.UtcNow,
        });
        var familyId = await db.Set<Membership>().Where(member => member.UserId == userId).Select(member => member.FamilyId).SingleAsync();
        db.Add(new IntegrationGrant(Guid.NewGuid(), userId, familyId, "synthetic-client", "synthetic-authorization"));
        await db.SaveChangesAsync();

        var adminPath = $"{Path}/admin/{userId}";
        Assert.That((await caregiver.GetAsync(adminPath)).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        var adminStatus = await admin.GetFromJsonAsync<JsonElement>(adminPath);
        var requestToken = adminStatus.GetProperty("requestToken").GetString()!;
        var action = scenario == "incident" ? "revoke" : "start";
        Assert.That((await admin.PostAsync(adminPath + "/" + action, new FormUrlEncodedContent([
            KeyValuePair.Create("password", Password), KeyValuePair.Create("verified", "true"),
        ]))).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That((await admin.PostAsync(adminPath + "/" + action, RecoveryForm(requestToken, "wrong-password"))).StatusCode,
            Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That((await admin.PostAsync(adminPath + "/" + action, RecoveryForm(requestToken))).StatusCode,
            Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That((await caregiver.GetAsync("/api/families")).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That(await db.Set<AuthentikIdentityLink>().AsNoTracking().AnyAsync(link => link.UserId == userId && link.RetiredAt == null), Is.False);

        Assert.That(await db.Set<IntegrationGrant>().AnyAsync(grant => grant.UserId == userId), Is.EqualTo(scenario != "incident"));
        if (scenario == "expired")
        {
            time.Now += TimeSpan.FromMinutes(31);
        }

        if (scenario == "cancel")
        {
            Assert.That((await admin.PostAsync(adminPath + "/cancel", RecoveryForm(requestToken))).StatusCode,
                Is.EqualTo(HttpStatusCode.NoContent));
        }

        var login = await caregiver.PostAsJsonAsync("/api/auth/login", new { email = "caregiver@example.com", password = Password });
        login.EnsureSuccessStatusCode();
        var linkStatus = await caregiver.GetFromJsonAsync<JsonElement>(Path);
        Assert.That(linkStatus.GetProperty("recoveryRequired").GetBoolean(), Is.True);
        var caregiverToken = linkStatus.GetProperty("requestToken").GetString()!;
        var begin = await caregiver.PostAsync(Path + "/start", new FormUrlEncodedContent([
            KeyValuePair.Create("__RequestVerificationToken", caregiverToken), KeyValuePair.Create("password", Password),
        ]));
        if (scenario != "replace")
        {
            Assert.That(begin.Headers.Location?.OriginalString, Is.EqualTo("/settings?authentik=failed"));
            return;
        }

        var challenge = QueryHelpers.ParseQuery(begin.Headers.Location!.Query);
        Assert.That(challenge["prompt"].ToString(), Is.EqualTo("login"));
        provider.Nonce = challenge["nonce"].ToString();
        using var callback = await caregiver.GetAsync(QueryHelpers.AddQueryString(Path + "/callback",
            new Dictionary<string, string?> { ["code"] = "synthetic-recovery", ["state"] = challenge["state"] }));
        Assert.That(callback.Headers.Location?.OriginalString, Is.EqualTo("/settings?authentik=review"));
        var review = await caregiver.GetFromJsonAsync<JsonElement>(Path);
        using var confirm = await caregiver.PostAsync(Path + "/confirm", new FormUrlEncodedContent([
            KeyValuePair.Create("__RequestVerificationToken", caregiverToken),
            KeyValuePair.Create("reviewId", review.GetProperty("reviewId").GetString()!),
        ]));
        Assert.That(confirm.Headers.Location?.OriginalString, Is.EqualTo("/settings?authentik=linked"));
        Assert.That(await caregiver.GetStringAsync("/api/families"), Is.EqualTo(families));
        var links = await db.Set<AuthentikIdentityLink>().AsNoTracking().Where(link => link.UserId == userId).ToListAsync();
        Assert.That(links.Single(link => link.RetiredAt == null).Subject, Is.EqualTo(provider.Subject));
        Assert.That(links.Single(link => link.RetiredAt != null).Subject, Is.EqualTo("retired-fixture"));
    }

    private static FormUrlEncodedContent RecoveryForm(string token, string password = Password) => new([
        KeyValuePair.Create("__RequestVerificationToken", token),
        KeyValuePair.Create("password", password),
        KeyValuePair.Create("verified", "true"),
    ]);

    private static NalaApiFactory CreateFactory(Provider provider, TimeProvider? time = null) =>
        new NalaApiFactory(TestDatabase.ConnectionString)
        {
            Time = time,
            Settings = new Dictionary<string, string?>
            {
                ["Authentik:Enabled"] = "true",
                ["Authentik:Issuer"] = Issuer,
                ["Authentik:ClientId"] = "nala",
                ["Authentik:ClientSecret"] = "test-secret",
                ["Nala:PublicUrl"] = "https://localhost",
                ["Mcp:Enabled"] = "false",
            },
            ServiceOverrides = services => services.ConfigureAll<OpenIdConnectOptions>(options =>
            {
                options.Configuration = provider.Configuration;
                options.Backchannel = new HttpClient(provider, disposeHandler: false);
                var onFailure = options.Events.OnRemoteFailure;
                options.Events.OnRemoteFailure = context =>
                {
                    provider.Failure = context.Failure;
                    return onFailure(context);
                };
            }),
        };

    private static IEnumerable<string> Cookies(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var values)
            ? values.Select(value => value.Split(';', 2)[0])
            : [];

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client, HttpMethod method, string path, IEnumerable<string> cookies, params (string Key, string Value)[] form)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.TryAddWithoutValidation("Cookie", string.Join("; ", cookies));
        if (form.Length > 0)
        {
            request.Content = new FormUrlEncodedContent(form.Select(pair => KeyValuePair.Create(pair.Key, pair.Value)));
        }
        return await client.SendAsync(request);
    }

    private sealed class Provider : HttpMessageHandler
    {
        private readonly string scenario;
        private readonly RSA key = RSA.Create(2048);

        public Provider(string scenario)
        {
            this.scenario = scenario;
            Configuration = new OpenIdConnectConfiguration
            {
                Issuer = Issuer,
                AuthorizationEndpoint = Issuer + "authorize",
                TokenEndpoint = Issuer + "token",
            };
            Configuration.SigningKeys.Add(new RsaSecurityKey(key.ExportParameters(false)) { KeyId = "test-key" });
        }

        public OpenIdConnectConfiguration Configuration { get; }
        public string Subject { get; init; } = "local-id-from-provider";
        public string Nonce { get; set; } = "";
        public Exception? Failure { get; set; }
        public string? TokenRequest { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.That(request.RequestUri?.AbsoluteUri, Is.EqualTo(Configuration.TokenEndpoint));
            TokenRequest = await request.Content!.ReadAsStringAsync(cancellationToken);
            using var otherKey = scenario == "signature" ? RSA.Create(2048) : null;
            var now = DateTime.UtcNow;
            var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
            {
                Issuer = scenario == "issuer" ? Issuer.TrimEnd('/') : Issuer,
                Audience = scenario == "audience" ? "nala/" : "nala",
                IssuedAt = scenario == "expired" ? now.AddMinutes(-10) : now,
                NotBefore = now.AddMinutes(-10),
                Expires = now.AddMinutes(scenario == "expired" ? -5 : 5),
                SigningCredentials = scenario == "unsigned" ? null :
                    new SigningCredentials(new RsaSecurityKey(otherKey ?? key) { KeyId = "test-key" }, SecurityAlgorithms.RsaSha256),
                Claims = new Dictionary<string, object>
                {
                    ["sub"] = Subject,
                    ["preferred_username"] = "provider-caregiver",
                    ["email"] = scenario == "unlinked" ? "same@example.com" : "different@example.com",
                    ["nonce"] = scenario == "nonce" ? "wrong-nonce" : Nonce,
                    ["auth_time"] = new DateTimeOffset(now.AddMinutes(scenario == "freshness" ? -10 : 0)).ToUnixTimeSeconds(),
                    ["azp"] = scenario == "azp" ? "other-client" : "nala",
                },
            });
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { id_token = token, access_token = "upstream-only", token_type = "Bearer" }),
            };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                key.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
