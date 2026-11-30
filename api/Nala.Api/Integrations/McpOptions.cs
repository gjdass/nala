using System.Security.Cryptography;
using Microsoft.IdentityModel.Tokens;

namespace Nala.Api.Integrations;

public sealed record McpOptions(Uri? Origin, string KeyDirectory, bool BehindTlsProxy)
{
    public const string Path = "/api/mcp";
    public const string MetadataPath = "/.well-known/oauth-protected-resource/api/mcp";
    public const string AuthorizePath = "/api/oauth/authorize";
    public const string TokenPath = "/api/oauth/token";
    public const string Scope = "mcp:read";
    public const string ReadPolicy = "McpRead";

    public bool Enabled => Origin is not null;
    public string Resource => new Uri(Origin!, Path).AbsoluteUri;

    public static McpOptions Load(IConfiguration configuration)
    {
        var url = configuration["Nala:PublicUrl"]?.TrimEnd('/');
        var enabled = configuration.GetValue("Mcp:Enabled", true) &&
            Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
            uri.UserInfo.Length == 0 && uri.AbsolutePath == "/" && uri.Query.Length == 0 && uri.Fragment.Length == 0;
        return new McpOptions(enabled ? new Uri(url!) : null,
            configuration["Mcp:KeyDirectory"] ?? System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "nala", "oauth-keys"),
            configuration.GetValue("Mcp:BehindTlsProxy", false));
    }
}

internal sealed record McpClient(string Id, string Name, string Callback)
{
    public static IReadOnlyList<McpClient> Approved { get; } =
    [
        new("https://chatgpt.com/oauth/client.json", "ChatGPT", "https://chatgpt.com/connector_platform_oauth_redirect"),
        new("https://claude.ai/oauth/mcp-oauth-client-metadata", "Claude", "https://claude.ai/api/mcp/auth_callback"),
    ];

    public static McpClient? Find(string? id) => Approved.SingleOrDefault(client => client.Id == id);
}

internal sealed class McpKeys : IDisposable
{
    private readonly RSA signing;
    private readonly RSA encryption;

    public McpKeys(McpOptions options)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(options.KeyDirectory);
        }
        else
        {
            Directory.CreateDirectory(options.KeyDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        signing = Load(options.KeyDirectory, "signing");
        encryption = Load(options.KeyDirectory, "encryption");
    }

    public RsaSecurityKey Signing => Key(signing);
    public RsaSecurityKey Encryption => Key(encryption);

    private static RsaSecurityKey Key(RSA key) =>
        new(key) { KeyId = Convert.ToHexString(SHA256.HashData(key.ExportSubjectPublicKeyInfo())) };

    private static RSA Load(string directory, string purpose)
    {
        var file = System.IO.Path.Combine(directory, purpose + ".key");
        var key = RSA.Create(3072);
        try
        {
            if (!File.Exists(file))
            {
                var temp = System.IO.Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
                try
                {
                    var create = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
                    if (!OperatingSystem.IsWindows())
                    {
                        create.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                    }

                    using (var stream = File.Open(temp, create))
                    {
                        var bytes = key.ExportPkcs8PrivateKey();
                        try { stream.Write(bytes); }
                        finally { CryptographicOperations.ZeroMemory(bytes); }
                    }

                    try { File.Move(temp, file); }
                    catch (IOException) when (File.Exists(file)) { }
                }
                finally
                {
                    File.Delete(temp);
                }
            }

            var stored = File.ReadAllBytes(file);
            try { key.ImportPkcs8PrivateKey(stored, out _); }
            finally { CryptographicOperations.ZeroMemory(stored); }
            return key;
        }
        catch
        {
            key.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        signing.Dispose();
        encryption.Dispose();
    }
}
