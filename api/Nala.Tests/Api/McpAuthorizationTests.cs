using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OpenIddict.Validation;
using Nala.Core.Babies;
using Nala.Sql;
using Nala.Sql.Babies;
using Nala.Tests.Support;

namespace Nala.Tests.Postgres.Api;

[Category("Postgres")]
public partial class McpAuthorizationTests : PostgresApiTest
{
    private const string Origin = "https://nala.example";
    private const string Resource = Origin + "/api/mcp";
    private const string ClientId = "https://chatgpt.com/oauth/client.json";
    private const string Callback = "https://chatgpt.com/connector_platform_oauth_redirect";
    private const string Verifier = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
    private const string Password = "a synthetic test password";
    private NalaApiFactory factory = null!;
    private HttpClient browser = null!;
    private HttpClient connector = null!;
    private string keyDirectory = null!;
    private FixedTimeProvider clock = null!;

    [SetUp]
    public async Task Start()
    {
        keyDirectory = Path.Combine(Path.GetTempPath(), $"nala-integration-{Guid.NewGuid()}");
        clock = new FixedTimeProvider(DateTimeOffset.UtcNow);
        factory = new NalaApiFactory(TestDatabase.ConnectionString)
        {
            Time = clock,
            ServiceOverrides = services =>
            {
                if (TestContext.CurrentContext.Test.Name == nameof(ConcurrentCallsAreBoundedPerGrant))
                    services.AddScoped<IBabyRepository>(sp => new BlockingBabyRepository(
                        new BabyRepository(sp.GetRequiredService<NalaDbContext>()), babyReadGate));
            },
            Settings = new Dictionary<string, string?>
            {
                ["Nala:PublicUrl"] = Origin,
                ["Mcp:KeyDirectory"] = keyDirectory,
            },
        };
        factory.Start(new(Origin)).Dispose();
        browser = NewClient();
        connector = NewClient();
        using var setup = await browser.PostAsJsonAsync("/api/auth/setup", new
        {
            email = "caregiver@example.test",
            displayName = "Caregiver",
            password = Password,
            language = "en",
            familyName = "Approved family",
        });
        Assert.That(setup.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    private HttpClient NewClient() => factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new(Origin),
        AllowAutoRedirect = false,
    });

    [TearDown]
    public async Task Stop()
    {
        browser?.Dispose();
        connector?.Dispose();
        if (factory is not null)
            await factory.DisposeAsync();
        if (Directory.Exists(keyDirectory))
            Directory.Delete(keyDirectory, recursive: true);
    }

    [Test]
    public async Task CookieAndBearerAreNotInterchangeable()
    {
        using var cookie = await Call(browser);
        Assert.That(cookie.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That(cookie.Headers.WwwAuthenticate.ToString(), Does.Contain("resource_metadata="));
        using var probe = await connector.GetAsync("/api/mcp");
        Assert.That(probe.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That(probe.Headers.WwwAuthenticate.ToString(), Does.Contain("resource_metadata="));

        var tokens = await Consent();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/babies");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Value(tokens, "access_token"));
        using var rest = await connector.SendAsync(request);
        Assert.That(rest.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task DiscoveryUsesConfiguredOriginAndRejectsUnknownClients()
    {
        var metadata = JsonNode.Parse(await connector.GetStringAsync("/.well-known/oauth-protected-resource/api/mcp"))!;
        Assert.That(Value(metadata, "resource"), Is.EqualTo(Resource));
        using var unknown = await connector.GetAsync(Authorize(clientId: "https://other.example/client"));
        Assert.That(unknown.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        using var otherCallback = await connector.GetAsync(Authorize(callback: Callback + "/other"));
        Assert.That(otherCallback.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        using var plain = await connector.GetAsync(Authorize(method: "plain"));
        Assert.That(plain.Headers.Location?.Query ?? await plain.Content.ReadAsStringAsync(), Does.Contain("error"));
    }

    [Test]
    public async Task ConsentRequiresValidatedRequestAndCurrentAccount()
    {
        var (ticket, review) = await Review();
        Assert.That(Value(review["account"]!, "displayName"), Is.EqualTo("Caregiver"));
        using var crossSite = await connector.GetAsync(ConsentPath(ticket));
        Assert.That((await Json(crossSite))["account"], Is.Null);

        var fields = Fields(review);
        fields["client_id"] = "https://other.example/client";
        using var forged = await PostForm(browser, "/api/oauth/authorize", fields);
        Assert.That(forged.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

        fields = Fields(review);
        fields.Remove("__RequestVerificationToken");
        using var missingCsrf = await PostForm(browser, "/api/oauth/authorize", fields);
        Assert.That(missingCsrf.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

        using var valid = await PostForm(browser, "/api/oauth/authorize", Fields(review));
        Assert.That(valid.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(QueryHelpers.ParseQuery(valid.Headers.Location!.Query).ContainsKey("code"), Is.True);
    }

    [Test]
    public async Task RejectsInvalidExpiredWrongAudienceOrUnscopedTokens()
    {
        using var invalid = await Call(connector, "invalid");
        Assert.That(invalid.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        using var otherResource = await connector.GetAsync(Authorize(resource: "https://other.example/api/mcp"));
        Assert.That(otherResource.Headers.Location?.Query ?? await otherResource.Content.ReadAsStringAsync(), Does.Contain("error"));
        using var unscoped = await connector.GetAsync(Authorize(scope: "offline_access"));
        Assert.That(unscoped.Headers.Location?.Query ?? await unscoped.Content.ReadAsStringAsync(), Does.Contain("error"));

        var tokens = await Consent();
        var validation = factory.Services.GetRequiredService<IOptionsMonitor<OpenIddictValidationOptions>>().CurrentValue;
        validation.Audiences.Clear();
        validation.Audiences.Add("https://other.example/api/mcp");
        using var wrongAudience = await Call(connector, Value(tokens, "access_token"));
        Assert.That(wrongAudience.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

        validation.Audiences.Clear();
        validation.Audiences.Add(Resource);
        clock.Now += TimeSpan.FromDays(120);
        using var expired = await Call(connector, Value(tokens, "access_token"));
        Assert.That(expired.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        using var refreshed = await Refresh(tokens);
        Assert.That(refreshed.StatusCode, Is.EqualTo(HttpStatusCode.OK), await refreshed.Content.ReadAsStringAsync());
    }

    private async Task<(string Ticket, JsonNode Review)> Review(HttpClient? caregiver = null,
        string clientId = ClientId, string callback = Callback)
    {
        using var start = await connector.GetAsync(Authorize(clientId: clientId, callback: callback));
        Assert.That(start.StatusCode, Is.EqualTo(HttpStatusCode.Redirect), await start.Content.ReadAsStringAsync());
        var query = QueryHelpers.ParseQuery(start.Headers.Location!.OriginalString.Split('?', 2)[1]);
        var ticket = query["request"].ToString();
        using var review = await (caregiver ?? browser).GetAsync(ConsentPath(ticket));
        Assert.That(review.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        return (ticket, await Json(review));
    }

    private async Task<JsonNode> Consent(HttpClient? caregiver = null, string? familyId = null,
        string clientId = ClientId, string callback = Callback)
    {
        var (_, review) = await Review(caregiver, clientId, callback);
        var fields = Fields(review);
        if (familyId is not null)
            fields["familyId"] = familyId;
        using var approved = await PostForm(caregiver ?? browser, "/api/oauth/authorize", fields);
        Assert.That(approved.StatusCode, Is.EqualTo(HttpStatusCode.Redirect), await approved.Content.ReadAsStringAsync());
        var query = QueryHelpers.ParseQuery(approved.Headers.Location!.Query);
        Assert.That(query["state"].ToString(), Is.EqualTo("connector-state"));
        using var exchange = await PostForm(connector, "/api/oauth/token", new()
        {
            ["grant_type"] = "authorization_code",
            ["client_id"] = clientId,
            ["redirect_uri"] = callback,
            ["resource"] = Resource,
            ["code"] = query["code"].ToString(),
            ["code_verifier"] = Verifier,
        });
        Assert.That(exchange.StatusCode, Is.EqualTo(HttpStatusCode.OK), await exchange.Content.ReadAsStringAsync());
        return await Json(exchange);
    }

    private static Dictionary<string, string> Fields(JsonNode review)
    {
        var fields = review["fields"]!.AsObject().ToDictionary(pair => pair.Key, pair => pair.Value!.GetValue<string>());
        fields["familyId"] = Value(review["families"]![0]!, "id");
        fields["decision"] = "allow";
        return fields;
    }

    private static Task<HttpResponseMessage> PostForm(HttpClient client, string path, Dictionary<string, string> fields) =>
        client.PostAsync(path, new FormUrlEncodedContent(fields));

    private static string ConsentPath(string ticket) =>
        QueryHelpers.AddQueryString("/api/integrations/consent", "request", ticket);

    private static async Task<JsonNode> Json(HttpResponseMessage response) =>
        JsonNode.Parse(await response.Content.ReadAsStringAsync())!;

    private static string Value(JsonNode json, string field) => json[field]!.GetValue<string>();

    private static async Task<HttpResponseMessage> Call(HttpClient client, string? token = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/mcp");
        request.Headers.Accept.ParseAdd("application/json, text/event-stream");
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = new StringContent(
            """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"list_babies","arguments":{}}}""",
            Encoding.UTF8, "application/json");
        return await client.SendAsync(request);
    }

    private static string Authorize(string clientId = ClientId, string callback = Callback,
        string method = "S256", string resource = Resource, string scope = "mcp:read offline_access") =>
        QueryHelpers.AddQueryString("/api/oauth/authorize", new Dictionary<string, string?>
        {
            ["client_id"] = clientId,
            ["redirect_uri"] = callback,
            ["response_type"] = "code",
            ["scope"] = scope,
            ["resource"] = resource,
            ["state"] = "connector-state",
            ["code_challenge"] = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(Verifier))),
            ["code_challenge_method"] = method,
        });
}
