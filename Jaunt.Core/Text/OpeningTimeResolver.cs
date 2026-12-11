using System.Collections.Concurrent;
using System.Globalization;

namespace Jaunt.Core.Text;

/// <summary>A Party Finder region: the data centres one listing can be seen from.</summary>
public enum PartyFinderRegion
{
    /// <summary>North America.</summary>
    NorthAmerica,

    /// <summary>Europe.</summary>
    Europe,

    /// <summary>Japan.</summary>
    Japan,

    /// <summary>Oceania.</summary>
    Oceania,
}

/// <summary>An opening as instants: when it starts and ends, in UTC.</summary>
/// <param name="Now">The ad says it is open now.</param>
/// <param name="Always">The ad says it is always open.</param>
/// <param name="Day">The day it is on, in the ad's time zone, when the ad gives a day or a start time.</param>
/// <param name="Start">When it opens, or null when the ad gives no start time.</param>
/// <param name="End">When it closes, or null when the ad gives no closing time.</param>
public sealed record OpeningWindow(bool Now, bool Always, DateOnly? Day, DateTimeOffset? Start, DateTimeOffset? End)
{
    /// <summary>The same window with its times shown in <paramref name="zone"/>, such as the user's local zone.</summary>
    public OpeningWindow In(TimeZoneInfo zone) => this with
    {
        Start = Start.HasValue ? TimeZoneInfo.ConvertTime(Start.Value, zone) : null,
        End = End.HasValue ? TimeZoneInfo.ConvertTime(End.Value, zone) : null,
    };
}

/// <summary>
/// Turns an <see cref="OpeningTime"/> as written into a <see cref="OpeningWindow"/>: picks the time
/// zone, the day and the UTC offset in force on that day.
/// </summary>
/// <remarks>
/// A written US or Australian zone names the place, not the offset: ads write "EST" all year, so
/// "EST" in July means New York's daylight time. ST (server time) is UTC, and GMT+8 is UTC+8 all
/// year. With no zone, the region default from <c>aca1be81</c> applies.
/// </remarks>
public static class OpeningTimeResolver
{
    private static readonly Dictionary<string, string> ZoneIds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ST"] = "UTC", ["UTC"] = "UTC", ["GMT"] = "UTC",
        ["BST"] = "Europe/London",
        ["CET"] = "Europe/Berlin", ["CEST"] = "Europe/Berlin",
        ["ET"] = "America/New_York", ["EST"] = "America/New_York", ["EDT"] = "America/New_York",
        ["CT"] = "America/Chicago", ["CST"] = "America/Chicago", ["CDT"] = "America/Chicago",
        ["MT"] = "America/Denver", ["MST"] = "America/Denver", ["MDT"] = "America/Denver",
        ["PT"] = "America/Los_Angeles", ["PST"] = "America/Los_Angeles", ["PDT"] = "America/Los_Angeles",
        ["AET"] = "Australia/Sydney", ["AEST"] = "Australia/Sydney", ["AEDT"] = "Australia/Sydney",
        ["ACST"] = "Australia/Adelaide", ["ACDT"] = "Australia/Adelaide",
        ["AWST"] = "Australia/Perth",
        ["NZST"] = "Pacific/Auckland", ["NZDT"] = "Pacific/Auckland",
        ["JST"] = "Asia/Tokyo",
    };

    // Windows IDs, for a runtime that can't map IANA IDs (no ICU).
    private static readonly Dictionary<string, string> WindowsIds = new(StringComparer.Ordinal)
    {
        ["UTC"] = "UTC",
        ["Europe/London"] = "GMT Standard Time",
        ["Europe/Berlin"] = "W. Europe Standard Time",
        ["America/New_York"] = "Eastern Standard Time",
        ["America/Chicago"] = "Central Standard Time",
        ["America/Denver"] = "Mountain Standard Time",
        ["America/Los_Angeles"] = "Pacific Standard Time",
        ["Australia/Sydney"] = "AUS Eastern Standard Time",
        ["Australia/Adelaide"] = "Cen. Australia Standard Time",
        ["Australia/Perth"] = "W. Australia Standard Time",
        ["Pacific/Auckland"] = "New Zealand Standard Time",
        ["Asia/Tokyo"] = "Tokyo Standard Time",
    };

    /// <summary>
    /// The zone an ad's times are in: the one it writes, else the region default. In Europe the
    /// default follows the ad's language: German or French means Berlin, anything else London.
    /// </summary>
    /// <param name="written">The zone as written (<see cref="OpeningTime.Zone"/>), or null.</param>
    /// <param name="region">The region the listing was seen in.</param>
    /// <param name="language">The ad's language as an ISO 639-1 code ("de", "fr", "en"), or null if unknown.</param>
    public static TimeZoneInfo Zone(string? written, PartyFinderRegion region, string? language) =>
        Written(written) ?? Find(region switch
        {
            PartyFinderRegion.NorthAmerica => "America/New_York",
            PartyFinderRegion.Japan => "Asia/Tokyo",
            PartyFinderRegion.Oceania => "Australia/Sydney",
            _ => language is "de" or "fr" ? "Europe/Berlin" : "Europe/London",
        });

    // A fixed offset's zone, made once per offset: an ad can only write a few
    private static readonly ConcurrentDictionary<TimeSpan, TimeZoneInfo> Offsets = new();

    /// <summary>The zone an ad writes, or null when it writes none or one this doesn't know.</summary>
    /// <param name="written">The zone as written (<see cref="OpeningTime.Zone"/>), or null.</param>
    public static TimeZoneInfo? Written(string? written)
    {
        if (written is null)
            return null;
        if (ZoneIds.TryGetValue(written, out var id))
            return Find(id);
        return OffsetOf(written) is { } offset
            ? Offsets.GetOrAdd(offset, o => TimeZoneInfo.CreateCustomTimeZone((o < TimeSpan.Zero ? "UTC-" : "UTC+") + o.ToString("hh\\:mm", CultureInfo.InvariantCulture), o, null, null))
            : null;
    }

    /// <summary>The offset GMT+8, UTC-5 or UTC+5:30 names (UTC+8, not POSIX's reversed sign), or null.</summary>
    private static TimeSpan? OffsetOf(string written)
    {
        if (written.Length < 5 || !(written.StartsWith("GMT", StringComparison.OrdinalIgnoreCase) || written.StartsWith("UTC", StringComparison.OrdinalIgnoreCase))
            || written[3] is not ('+' or '-') || !TimeSpan.TryParseExact(written.AsSpan(4), ["%h", "h\\:mm"], CultureInfo.InvariantCulture, out var offset)
            || offset > TimeSpan.FromHours(14))
        {
            return null;
        }

        return written[3] == '-' ? -offset : offset;
    }

    /// <summary>Every zone an ad can write, once each, in a fixed order.</summary>
    public static IEnumerable<TimeZoneInfo> WritableZones => WindowsIds.Keys.Select(Find);

    /// <summary>
    /// The zone with an IANA ID, such as one FFXIV Venues sends, or null when the runtime doesn't know
    /// it (no ICU and not one of the zones ads write).
    /// </summary>
    public static TimeZoneInfo? FindZone(string ianaId)
    {
        if (TimeZoneInfo.TryFindSystemTimeZoneById(ianaId, out var zone))
            return zone;
        // Stryker disable once Conditional : the fallback differs only on a runtime without ICU, which the tests don't run on
        return WindowsIds.TryGetValue(ianaId, out var windowsId) && TimeZoneInfo.TryFindSystemTimeZoneById(windowsId, out zone) ? zone : null;
    }

    private static TimeZoneInfo Find(string ianaId)
    {
        if (TimeZoneInfo.TryFindSystemTimeZoneById(ianaId, out var zone))
            return zone;
        return TimeZoneInfo.FindSystemTimeZoneById(WindowsId(ianaId));
    }

    /// <summary>The Windows ID for an IANA ID this class uses.</summary>
    internal static string WindowsId(string ianaId) => WindowsIds[ianaId];

    /// <summary>
    /// How long after a closing time on its own an ad seen then still means that one: it was put up
    /// before it closed, rather than announcing the next day's.
    /// </summary>
    public static readonly TimeSpan JustClosed = TimeSpan.FromHours(6);

    /// <summary>Places an opening on the calendar.</summary>
    /// <param name="time">The opening as the ad writes it.</param>
    /// <param name="seen">When the ad was seen; "today", weekdays and undated times count from here.</param>
    /// <param name="zone">The zone its times are in, from <see cref="Zone"/>.</param>
    /// <remarks>
    /// An undated start is today's in <paramref name="zone"/>, unless yesterday's opening is still
    /// running (9PM-2AM seen at 1AM); the same goes for "tonight" with an overnight end. A weekday is the next one, counting today. A closing time on
    /// its own is the next one after <paramref name="seen"/>, unless one passed at most
    /// <see cref="JustClosed"/> before it, which it then is; with a day, one before 06:00 falls after
    /// that day's midnight ("tonight until 2am"). An end at or before the start is the next day.
    /// </remarks>
    public static OpeningWindow Resolve(OpeningTime time, DateTimeOffset seen, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(seen, zone);
        var today = DateOnly.FromDateTime(local.DateTime);
        DateOnly? day = time.Day switch
        {
            OpeningDay.Today => today,
            OpeningDay.Tomorrow => today.AddDays(1),
            OpeningDay.Weekday => today.AddDays(((int)time.Weekday!.Value - (int)today.DayOfWeek + 7) % 7),
            OpeningDay.Date => time.Date,
            _ => null,
        };

        // "Tonight 9pm to 2am" or "tonight until 2am" seen before 2am means last night's, still running
        if (time.Day == OpeningDay.Today && time.End is { } overnightEnd
            && (time.Start is { } overnightStart ? overnightEnd < overnightStart : overnightEnd < new TimeOnly(6, 0))
            && seen < Instant(today, overnightEnd, zone))
        {
            day = today.AddDays(-1);
        }

        if (time.Start is not null)
        {
            var start = time.Start.Value;
            var date = day ?? today;
            // Yesterday's start is always before seen, so only its end needs checking.
            if (day is null && time.End is not null && time.End.Value <= start && seen < Instant(today, time.End.Value, zone))
            {
                date = today.AddDays(-1); // yesterday's overnight opening is still running
            }

            var opens = Instant(date, start, zone);
            DateTimeOffset? closes = time.End is not null
                ? Instant(time.End.Value <= start ? date.AddDays(1) : date, time.End.Value, zone)
                : null;
            return new OpeningWindow(time.Now, time.Always, date, opens, closes);
        }

        if (time.End is not null)
        {
            var closing = time.End.Value;
            DateTimeOffset closes;
            if (day is not null)
            {
                closes = Instant(closing < new TimeOnly(6, 0) ? day.Value.AddDays(1) : day.Value, closing, zone);
            }
            else
            {
                // "Open until 9pm" first seen at 9:12pm was up before it closed, so it is over, not tomorrow's
                var todays = Instant(today, closing, zone);
                var passed = todays <= seen ? todays : Instant(today.AddDays(-1), closing, zone);
                if (seen - passed <= JustClosed)
                    closes = passed;
                else
                    // Stryker disable once Equality : when todays equals seen, passed is todays and the branch above took it
                    closes = todays <= seen ? Instant(today.AddDays(1), closing, zone) : todays;
            }

            return new OpeningWindow(time.Now, time.Always, day, null, closes);
        }

        // A day with no time ("tonight"), or now or always on their own.
        return new OpeningWindow(time.Now, time.Always, day, null, null);
    }

    /// <summary>
    /// A wall-clock time in <paramref name="zone"/> as an instant. A time skipped by the spring
    /// change reads as the hour after it; one repeated in autumn reads as the first.
    /// </summary>
    private static DateTimeOffset Instant(DateOnly date, TimeOnly time, TimeZoneInfo zone)
    {
        var wall = date.ToDateTime(time, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(wall))
            wall = wall.AddHours(1);
        var offset = zone.IsAmbiguousTime(wall) ? zone.GetAmbiguousTimeOffsets(wall).Max() : zone.GetUtcOffset(wall);
        return new DateTimeOffset(wall, offset).ToUniversalTime();
    }
}
