using System.Collections.Concurrent;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Nala.Tests.Support;

/// <summary>
/// Hosts the API in-process. The connection string is passed through the real environment variable,
/// so tests exercise the same configuration path as production. Clients talk HTTPS by default so
/// Secure cookies round-trip, and every log line is captured in <see cref="Logs"/>.
/// </summary>
public class NalaApiFactory(string? connectionString, string environment = "Development") : WebApplicationFactory<Program>
{
    public const string ConnectionStringVariable = "ConnectionStrings__Nala";
    protected string HostEnvironment { get; } = environment;

    private static readonly Lock EnvironmentLock = new();

    private readonly ConcurrentQueue<string> _logs = new();

    public IEnumerable<string> Logs => _logs;

    /// <summary>Replaces the system clock, so tests can move time forward.</summary>
    public TimeProvider? Time { get; init; }

    /// <summary>Configuration keys set on the host, as the matching environment variables would (<c>Smtp:Host</c> = <c>Smtp__Host</c>).</summary>
    public IReadOnlyDictionary<string, string?> Settings { get; init; } = new Dictionary<string, string?>();

    /// <summary>Replaces services after the app's own registrations.</summary>
    public Action<IServiceCollection>? ServiceOverrides { get; init; }

    /// <summary>Starts the host with the environment variable set only for the duration of startup.</summary>
    public HttpClient Start(Uri? baseAddress = null)
    {
        lock (EnvironmentLock)
        {
            var previous = Environment.GetEnvironmentVariable(ConnectionStringVariable);
            Environment.SetEnvironmentVariable(ConnectionStringVariable, connectionString);
            try
            {
                return CreateClient(new WebApplicationFactoryClientOptions
                {
                    BaseAddress = baseAddress ?? new Uri("https://localhost"),
                });
            }
            finally
            {
                Environment.SetEnvironmentVariable(ConnectionStringVariable, previous);
            }
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(HostEnvironment);
        foreach (var (key, value) in Settings)
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureTestServices(ConfigureOverrides);
    }

    protected void ConfigureOverrides(IServiceCollection services)
    {
        if (Time is not null)
        {
            services.AddSingleton(Time);
        }

        ServiceOverrides?.Invoke(services);

        services.AddLogging(logging =>
        {
            logging.SetMinimumLevel(LogLevel.Trace);
            logging.AddProvider(new CapturingLoggerProvider(_logs));
        });
    }

    private sealed class CapturingLoggerProvider(ConcurrentQueue<string> sink) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new CapturingLogger(sink, categoryName);

        public void Dispose()
        {
        }
    }

    private sealed class CapturingLogger(ConcurrentQueue<string> sink, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            sink.Enqueue($"{category}: {formatter(state, exception)} {exception}");
    }
}
