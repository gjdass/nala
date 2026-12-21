using Nala.Api.Entries;

namespace Nala.Tests.Api;

[Category("Unit")]
public class EntryRangeQueryTests
{
    [TestCase("", null, "from")]
    [TestCase(null, "2026-03-29T00:00:00", "to")]
    [TestCase("2026-03-29", null, "from")]
    [TestCase("2026-03-29T00:00:00Z", "2026-03-29T01:00:00+02:00", "to")]
    public void Timed_errors_identify_the_field(string? from, string? to, string field) =>
        Assert.That(EntryRangeQuery.Timed(from, to).InvalidField, Is.EqualTo(field));

    [TestCase("2026-02-29", null, "from")]
    [TestCase(null, "2026-01-01T00:00:00Z", "to")]
    [TestCase("2026-10-02", "2026-10-01", "to")]
    public void Date_errors_identify_the_field(string? from, string? to, string field) =>
        Assert.That(EntryRangeQuery.Dates(from, to).InvalidField, Is.EqualTo(field));

    [Test]
    public void Local_day_across_offset_change_is_normalized_to_utc()
    {
        var (range, error) = EntryRangeQuery.Timed("2026-03-29T00:00:00.000+01:00", "2026-03-30T00:00:00+02:00");
        Assert.That(error, Is.Null);
        Assert.That(range!.From!.Value.Offset, Is.EqualTo(TimeSpan.Zero));
        Assert.That(range.To!.Value.Offset, Is.EqualTo(TimeSpan.Zero));
        Assert.That(range.To - range.From, Is.EqualTo(TimeSpan.FromHours(23)));
    }

    [Test]
    public void Omitted_bounds_remain_open()
    {
        Assert.That(EntryRangeQuery.Timed(null, null).Range, Is.Null);
        Assert.That(EntryRangeQuery.Dates(null, null).Range, Is.Null);
        var timed = EntryRangeQuery.Timed("2026-03-29T00:00:00Z", null).Range!;
        Assert.That(timed.From, Is.Not.Null);
        Assert.That(timed.To, Is.Null);
        var dates = EntryRangeQuery.Dates(null, "2026-03-30").Range!;
        Assert.That(dates.From, Is.Null);
        Assert.That(dates.To, Is.EqualTo(new DateOnly(2026, 3, 30)));
    }
}
