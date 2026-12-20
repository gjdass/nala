using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Nala.Tests.Support;

/// <summary>Only aggregate fixed labels and durations. Never retain SQL or test arguments.</summary>
internal static class TestTimings
{
    private static readonly string? Output = Environment.GetEnvironmentVariable("NALA_TEST_TIMINGS");
    private static readonly Dictionary<string, (int Count, TimeSpan Duration)> Totals = new();

    public static IDisposable? Measure(string phase) => Output is null ? null : new TimerScope(phase);

    private sealed class TimerScope(string phase) : IDisposable
    {
        private readonly long _start = Stopwatch.GetTimestamp();

        public void Dispose() => Record(phase, Stopwatch.GetElapsedTime(_start));
    }

    public static void ObserveSql(DbContextOptionsBuilder options)
    {
        if (Output is null)
        {
            return;
        }

        options.LogTo((id, _) => id == RelationalEventId.CommandExecuted, data =>
        {
            var command = (CommandExecutedEventData)data;
            if (command.Command.CommandText.StartsWith("CREATE DATABASE", StringComparison.OrdinalIgnoreCase))
            {
                Record("Database creation", command.Duration);
            }
            else if (command.CommandSource == CommandSource.Migrations)
            {
                Record("Migration SQL", command.Duration);
            }
        });
    }

    private static void Record(string phase, TimeSpan elapsed)
    {
        lock (Totals)
        {
            var (count, duration) = Totals.GetValueOrDefault(phase);
            Totals[phase] = (count + 1, duration + elapsed);
        }
    }

    public static void Write()
    {
        if (Output is not null)
        {
            File.WriteAllLines(Output, Totals.Select(entry =>
                $"{entry.Key}\t{entry.Value.Count}\t{(long)entry.Value.Duration.TotalMilliseconds}"));
        }
    }
}
