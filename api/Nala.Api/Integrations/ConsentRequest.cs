using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using OpenIddict.Abstractions;

namespace Nala.Api.Integrations;

internal sealed record ConsentRequest(Dictionary<string, string> Parameters, Guid? SessionId = null, string? CredentialStamp = null)
{
    public const string ReviewField = "nala_review";
    public const string AntiforgeryField = "__RequestVerificationToken";

    // Only protocol parameters handled by this flow can be carried through the browser.
    private static readonly string[] Allowed =
    [
        "client_id", "redirect_uri", "response_type", "response_mode", "scope", "resource", "state",
        "code_challenge", "code_challenge_method", "nonce", "prompt",
    ];

    public McpClient Client => McpClient.Find(Parameters["client_id"])!;

    public static ConsentRequest FromOAuth(OpenIddictRequest request) =>
        new(Allowed.Where(parameter => request.HasParameter(parameter)).ToDictionary(
            parameter => parameter, parameter => ((string?)request.GetParameter(parameter)) ?? string.Empty));

    public bool Matches(OpenIddictRequest request) =>
        FromOAuth(request).Parameters.OrderBy(pair => pair.Key).SequenceEqual(Parameters.OrderBy(pair => pair.Key));
}

internal sealed class ConsentTickets(IDataProtectionProvider provider)
{
    private readonly ITimeLimitedDataProtector protector = provider.CreateProtector("Nala.IntegrationConsent.v1").ToTimeLimitedDataProtector();

    public string Create(ConsentRequest request) => protector.Protect(JsonSerializer.Serialize(request), TimeSpan.FromMinutes(10));

    public ConsentRequest? Read(string? token)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 12000)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<ConsentRequest>(protector.Unprotect(token));
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}
