using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OpenIddict.Validation;
using Trial = Nala.McpCompatibility.Program;

namespace Nala.Tests.McpCompatibility;

[Category("Integration")]
public class CompatibilityFlowTests
{
    private const string Origin = "https://trial.example";
    private const string Resource = Origin + "/api/mcp";
    private const string Callback = "https://client.example/callback";
    private const string Verifier = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
    private const string Password = "a synthetic password only for this test";
    private WebApplicationFactory<Trial> factory = null!;
    private HttpClient client = null!;
    private string database = null!;
    private TrialClock clock = null!;

    [SetUp]
    public void Start()
    {
        database = Path.Combine(Path.GetTempPath(), $"nala-mcp-{Guid.NewGuid()}.db");
        clock = new TrialClock();
        factory = new WebApplicationFactory<Trial>().WithWebHostBuilder(host =>
        {
            host.ConfigureServices(services => services.AddSingleton<TimeProvider>(clock));
            host.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Trial:Origin"] = Origin,
                    ["Trial:Password"] = Password,
                    ["Trial:Database"] = database,
                    ["Trial:Clients:0:Id"] = "https://client.example/metadata",
                    ["Trial:Clients:0:Name"] = "Synthetic connector",
                    ["Trial:Clients:0:Redirect"] = Callback,
                }));
        });
        client = factory.CreateClient(new() { BaseAddress = new(Origin), AllowAutoRedirect = false });
    }

    [TearDown]
    public async Task Stop()
    {
        client.Dispose();
        await factory.DisposeAsync();
        File.Delete(database);
    }

    [Test]
    public async Task ChallengeDiscoversResourceAndIssuer()
    {
        using var response = await Call();
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That(response.Headers.WwwAuthenticate.ToString(),
            Does.Contain($"resource_metadata=\"{Origin}/.well-known/oauth-protected-resource/api/mcp\""));
        var metadata = JsonNode.Parse(await client.GetStringAsync("/.well-known/oauth-protected-resource/api/mcp"))!;
        Assert.That(metadata["resource"]!.GetValue<string>(), Is.EqualTo(Resource));
        Assert.That(metadata["authorization_servers"]![0]!.GetValue<string>(), Is.EqualTo(Origin + "/"));
        var issuer = JsonNode.Parse(await client.GetStringAsync("/.well-known/oauth-authorization-server"))!;
        Assert.That(issuer["issuer"]!.GetValue<string>(), Is.EqualTo(Origin + "/"));
        Assert.That(issuer["token_endpoint"]!.GetValue<string>(), Is.EqualTo(Origin + "/api/oauth/token"));
        Assert.That(issuer["client_id_metadata_document_supported"]!.GetValue<bool>(), Is.True);
        Assert.That(issuer["token_endpoint_auth_methods_supported"]!.AsArray().Select(method => method!.GetValue<string>()),
            Is.EquivalentTo(new[] { "none" }));
    }

    [Test]
    public async Task AuthorizationRequiresApprovedClientRedirectAndS256()
    {
        using var unknown = await client.GetAsync(Authorize(clientId: "https://other.example/metadata"));
        Assert.That(unknown.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        using var redirect = await client.GetAsync(Authorize(redirect: Callback + "/unexpected"));
        Assert.That(redirect.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        using var pkce = await client.GetAsync(Authorize(method: "plain"));
        await AssertRejectedAuthorization(pkce);
        using var valid = await client.GetAsync(Authorize());
        Assert.That(valid.StatusCode, Is.EqualTo(HttpStatusCode.OK), await valid.Content.ReadAsStringAsync());
        Assert.That(valid.Headers.GetValues("Content-Security-Policy").Single().Split(';').Select(value => value.Trim()),
            Does.Contain("form-action 'self' https://client.example"));
    }

    [Test]
    public async Task ConsentEnablesSyntheticReadAndRefresh()
    {
        var tokens = await Consent();
        await AssertRecord(Token(tokens, "access_token"));
        clock.Advance(TimeSpan.FromMinutes(8));
        using var expired = await Call(Token(tokens, "access_token"));
        Assert.That(expired.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        using var renewed = await Refresh(tokens);
        Assert.That(renewed.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        await AssertRecord(Token(await Json(renewed), "access_token"));
    }

    [Test]
    public async Task ConsentWorksWhenBrowserCookieAppearsAfterCrossSiteNavigation()
    {
        var browserCookie = await SignIn(Authorize());
        var authorize = Authorize(scope: "openid offline_access mcp:read");
        // SameSite=Strict can omit the trial's existing browser cookie on the first navigation.
        using var anonymous = factory.CreateClient(new() { BaseAddress = new(Origin), HandleCookies = false, AllowAutoRedirect = false });
        using var page = await anonymous.GetAsync(authorize);
        var antiforgeryCookie = page.Headers.GetValues("Set-Cookie").Single().Split(';')[0];
        var form = ParseForm(await page.Content.ReadAsStringAsync());
        form["password"] = Password;

        // The browser sends both cookies on its subsequent same-site form submission.
        using var post = new HttpRequestMessage(HttpMethod.Post, authorize)
        {
            Content = new FormUrlEncodedContent(form),
        };
        post.Headers.Add("Cookie", $"{antiforgeryCookie}; {browserCookie}");
        using var response = await anonymous.SendAsync(post);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(QueryHelpers.ParseQuery(response.Headers.Location!.Query).ContainsKey("code"), Is.True);
    }

    [Test]
    public async Task RevocationBlocksReadAndRefresh()
    {
        var tokens = await Consent();
        using var revokeForm = await client.GetAsync("/api/trial/revoke");
        Assert.That(revokeForm.Headers.GetValues("Content-Security-Policy").Single().Split(';').Select(value => value.Trim()),
            Does.Contain("form-action 'self'"));
        using var revoked = await PostForm("/api/trial/revoke", await GetForm("/api/trial/revoke"));
        Assert.That(revoked.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        using var read = await Call(Token(tokens, "access_token"));
        Assert.That(read.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        using var refresh = await Refresh(tokens);
        Assert.That(refresh.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(Token(await Json(refresh), "error"), Is.EqualTo("invalid_grant"));
    }

    [Test]
    public async Task InvalidAndWrongAudienceTokensCannotRead()
    {
        using var invalid = await Call("not-a-token");
        Assert.That(invalid.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        var token = Token(await Consent(), "access_token");
        var validation = factory.Services.GetRequiredService<IOptionsMonitor<OpenIddictValidationOptions>>().CurrentValue;
        validation.Audiences.Clear();
        validation.Audiences.Add("https://other.example/api/mcp");
        using var wrongAudience = await Call(token);
        Assert.That(wrongAudience.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

        // The public authorization endpoint must never issue tokens for another resource.
        using var wrong = await client.GetAsync(Authorize(resource: "https://other.example/api/mcp"));
        await AssertRejectedAuthorization(wrong);
    }

    private async Task<string> SignIn(string authorize)
    {
        var form = await GetForm(authorize);
        form["password"] = Password;
        using var response = await PostForm(authorize, form);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        return response.Headers.GetValues("Set-Cookie")
            .Single(cookie => cookie.StartsWith("__Host-nala-trial=", StringComparison.Ordinal)).Split(';')[0];
    }

    private async Task<JsonNode> Consent()
    {
        var authorize = Authorize();
        var form = await GetForm(authorize);
        form["password"] = Password;
        using var response = await PostForm(authorize, form);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        var query = QueryHelpers.ParseQuery(response.Headers.Location!.Query);
        Assert.That(query["state"].ToString(), Is.EqualTo("trial-state"));
        using var exchange = await PostForm("/api/oauth/token", new()
        {
            ["grant_type"] = "authorization_code",
            ["client_id"] = "https://client.example/metadata",
            ["redirect_uri"] = Callback,
            ["resource"] = Resource,
            ["code"] = query["code"].ToString(),
            ["code_verifier"] = Verifier,
        });
        Assert.That(exchange.StatusCode, Is.EqualTo(HttpStatusCode.OK),
            await exchange.Content.ReadAsStringAsync());
        return await Json(exchange);
    }

    private async Task<Dictionary<string, string>> GetForm(string path) =>
        ParseForm(await client.GetStringAsync(path));

    private static Dictionary<string, string> ParseForm(string html)
    {
        var fields = Regex.Matches(html, "type=\"hidden\" name=\"([^\"]+)\" value=\"([^\"]*)\"")
            .ToDictionary(match => WebUtility.HtmlDecode(match.Groups[1].Value),
                match => WebUtility.HtmlDecode(match.Groups[2].Value));
        Assert.That(fields.ContainsKey("__RequestVerificationToken"), Is.True);
        return fields;
    }

    private Task<HttpResponseMessage> Refresh(JsonNode tokens) => PostForm("/api/oauth/token", new()
    {
        ["grant_type"] = "refresh_token",
        ["client_id"] = "https://client.example/metadata",
        ["resource"] = Resource,
        ["refresh_token"] = Token(tokens, "refresh_token"),
    });

    private async Task AssertRecord(string bearer)
    {
        using var response = await Call(bearer);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain("synthetic-record"));
    }

    private async Task<HttpResponseMessage> Call(string? bearer = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/mcp");
        request.Headers.Accept.ParseAdd("application/json, text/event-stream");
        if (bearer is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        request.Content = new StringContent(
            """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"read_synthetic_record","arguments":{}}}""",
            Encoding.UTF8, "application/json");
        return await client.SendAsync(request);
    }

    private static async Task AssertRejectedAuthorization(HttpResponseMessage response)
    {
        if (response.StatusCode == HttpStatusCode.BadRequest)
            Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain("error"));
        else
            Assert.That(response.Headers.Location?.Query ?? "", Does.Contain("error="));
    }

    private Task<HttpResponseMessage> PostForm(string path, Dictionary<string, string> form) =>
        client.PostAsync(path, new FormUrlEncodedContent(form));

    private static async Task<JsonNode> Json(HttpResponseMessage response) =>
        JsonNode.Parse(await response.Content.ReadAsStringAsync())!;

    private static string Token(JsonNode document, string field) => document[field]!.GetValue<string>();

    private static string Authorize(string clientId = "https://client.example/metadata",
        string redirect = Callback, string method = "S256", string resource = Resource,
        string scope = "mcp:read offline_access") =>
        QueryHelpers.AddQueryString("/api/oauth/authorize", new Dictionary<string, string?>
        {
            ["client_id"] = clientId,
            ["redirect_uri"] = redirect,
            ["response_type"] = "code",
            ["scope"] = scope,
            ["resource"] = resource,
            ["state"] = "trial-state",
            ["code_challenge"] = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(Verifier))),
            ["code_challenge_method"] = method,
        });

    private sealed class TrialClock : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(TimeSpan duration) => now += duration;
    }
}
