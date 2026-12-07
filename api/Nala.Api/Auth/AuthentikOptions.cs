namespace Nala.Api.Auth;

internal sealed class AuthentikOptions
{
    public const string Scheme = "Authentik";
    public const string Path = "/api/auth/authentik";
    public const string Callback = Path + "/callback";

    public static readonly TimeSpan LinkLifetime = TimeSpan.FromMinutes(5);

    public bool Enabled { get; private init; }
    public string Issuer { get; private init; } = "";
    public string ClientId { get; private init; } = "";
    public string ClientSecret { get; private init; } = "";
    public Uri? Origin { get; private init; }
    public bool BehindTlsProxy { get; private init; }

    public static AuthentikOptions Load(IConfiguration configuration)
    {
        if (!configuration.GetValue("Authentik:Enabled", false))
        {
            return new AuthentikOptions();
        }

        var issuer = configuration["Authentik:Issuer"];
        if (issuer is not { Length: > 0 and <= 1024 } || issuer.Any(character => character <= ' ' || character >= '\u007f') ||
            !TryHttpsUrl(issuer, out _))
        {
            throw new InvalidOperationException("Set NALA_AUTHENTIK_ISSUER to the exact HTTPS issuer.");
        }

        if (!TryHttpsUrl(configuration["Nala:PublicUrl"], out var origin) || origin!.AbsolutePath != "/")
        {
            throw new InvalidOperationException("Set NALA_PUBLIC_URL to the canonical HTTPS app origin.");
        }

        return new AuthentikOptions
        {
            Enabled = true,
            Issuer = issuer,
            Origin = origin,
            ClientId = Required(configuration, "ClientId", "NALA_AUTHENTIK_CLIENT_ID"),
            ClientSecret = Required(configuration, "ClientSecret", "NALA_AUTHENTIK_CLIENT_SECRET"),
            BehindTlsProxy = configuration.GetValue("Authentik:BehindTlsProxy", false),
        };
    }

    private static string Required(IConfiguration configuration, string key, string variable) =>
        configuration[$"Authentik:{key}"] is { } value && !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new InvalidOperationException($"Set {variable} for Authentik linking.");

    private static bool TryHttpsUrl(string? input, out Uri? uri) =>
        Uri.TryCreate(input, UriKind.Absolute, out uri) && uri.Scheme == Uri.UriSchemeHttps &&
        uri.UserInfo.Length == 0 && uri.Query.Length == 0 && uri.Fragment.Length == 0;
}
