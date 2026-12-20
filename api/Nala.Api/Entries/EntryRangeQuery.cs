using System.Globalization;
using Nala.Core.Entries;

namespace Nala.Api.Entries;

/// <summary>Optional inclusive from and exclusive to on per-baby activity GETs.</summary>
public static class EntryRangeQuery
{
    public static (EntryRange<DateTimeOffset>? Range, string? InvalidField) Timed(string? from, string? to) =>
        Parse<DateTimeOffset>(from, to, TryParseTimestamp);

    public static (EntryRange<DateOnly>? Range, string? InvalidField) Dates(string? from, string? to) =>
        Parse<DateOnly>(from, to, TryParseDate);

    private delegate bool TryParse<T>(string value, out T result);

    private static (EntryRange<T>?, string?) Parse<T>(string? from, string? to, TryParse<T> parse)
        where T : struct, IComparable<T>
    {
        if (from is null && to is null)
            return (null, null);

        T? start = null;
        T? end = null;
        if (from is not null)
        {
            if (!parse(from, out var value))
                return (null, "from");
            start = value;
        }
        if (to is not null)
        {
            if (!parse(to, out var value) || (start.HasValue && value.CompareTo(start.Value) <= 0))
                return (null, "to");
            end = value;
        }
        return (new EntryRange<T>(start, end), null);
    }

    private static bool TryParseDate(string value, out DateOnly date) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    internal static bool TryParseTimestamp(string value, out DateTimeOffset timestamp)
    {
        timestamp = default;
        return value is { Length: >= 20 and <= 33 }
            && (value.EndsWith('Z') || (value[^6] is '+' or '-'))
            && DateTimeOffset.TryParseExact(value, "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK",
                CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out timestamp);
    }
}
