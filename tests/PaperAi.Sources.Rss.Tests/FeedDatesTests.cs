using System.Globalization;

namespace PaperAi.Sources.Rss.Tests;

public class FeedDatesTests
{
    [Theory]
    [InlineData("Thu, 03 Dec 2026 09:21:36 +0300", "2026-12-03T06:21:36Z")]
    [InlineData("Thu, 03 Dec 2026 09:15:14 GMT", "2026-12-03T09:15:14Z")]
    [InlineData("03 Dec 2026 09:15:14 UTC", "2026-12-03T09:15:14Z")]
    [InlineData("Thu, 3 Dec 2026 04:15 EST", "2026-12-03T09:15:00Z")]
    [InlineData("Thu, 03 Dec 2026 12:00:00 MSK", "2026-12-03T09:00:00Z")]
    [InlineData("Wed, 02 Dec 2026 18:45:00 PDT", "2026-12-03T01:45:00Z")]
    [InlineData("Thu, 03 Dec 2026 12:00:00 Z", "2026-12-03T12:00:00Z")]
    [InlineData("Thu, 03 Dec 2026 12:00:00 +03:00", "2026-12-03T09:00:00Z")]
    [InlineData("Thu, 03 Dec 2026 12:00:00", "2026-12-03T12:00:00Z")]
    [InlineData("Thursday, 03 December 2026 12:00:00 GMT", "2026-12-03T12:00:00Z")]
    [InlineData("Mon, 03 Dec 2026 12:00:00 GMT", "2026-12-03T12:00:00Z")]
    [InlineData("Thu, 03 Dec 26 12:00:00 GMT", "2026-12-03T12:00:00Z")]
    [InlineData("  Thu,  03   Dec 2026\t12:00:00   -0500 ", "2026-12-03T17:00:00Z")]
    [InlineData("Thu, 03 Dec 2026 12:00:00 GMT+0300 (Moscow Standard Time)", "2026-12-03T09:00:00Z")]
    [InlineData("Thu Dec 03 2026 12:00:00 GMT+0300 (MSK)", "2026-12-03T09:00:00Z")]
    [InlineData("2026-12-03T09:21:36+03:00", "2026-12-03T06:21:36Z")]
    [InlineData("2026-12-03T06:21:36Z", "2026-12-03T06:21:36Z")]
    [InlineData("2026-12-03T06:21:36.123Z", "2026-12-03T06:21:36.123Z")]
    [InlineData("2026-12-03T09:21:36+0300", "2026-12-03T06:21:36Z")]
    [InlineData("2026-12-03 06:21:36", "2026-12-03T06:21:36Z")]
    [InlineData("2026-12-03", "2026-12-03T00:00:00Z")]
    public void Parses_feed_date_formats(string input, string expectedUtc)
    {
        var expected = DateTimeOffset.Parse(expectedUtc, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);

        var parsed = FeedDates.Parse(input);

        Assert.NotNull(parsed);
        Assert.Equal(expected, parsed.Value);
        Assert.Equal(TimeSpan.Zero, parsed.Value.Offset);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("yesterday")]
    [InlineData("Thu, 32 Dec 2026 12:00:00 GMT")]
    [InlineData("Thu, 03 Foo 2026 12:00:00 GMT")]
    [InlineData("2026-13-03T00:00:00Z")]
    public void Rejects_what_is_not_a_date(string? input)
    {
        Assert.Null(FeedDates.Parse(input));
    }
}
