using System.Globalization;

namespace Jaunt.Core.Text;

public static partial class OpeningTimes
{
    private readonly record struct Clock(int Hour, int? Minute, char? Meridiem, bool LeadingZero);

    /// <param name="Date">The date written with the time itself ("4PMDec5-5PMDec7"), or null to use the dates around it.</param>
    private sealed record Span(Clock? Start, Clock? End, string? Zone, int First, int Last, DateOnly? Date = null);

    /// <param name="Next">The index of the token after the time.</param>
    /// <param name="Ji">Whether 時 follows the hour.</param>
    /// <param name="Dotted">Whether a dot comes between hour and minutes.</param>
    private readonly record struct Reading(Clock Clock, string? Zone, int Next, bool Ji = false, bool Dotted = false)
    {
        /// <summary>
        /// Whether a lone number is plainly a time: AM/PM, a zone, minutes or 時. "@" alone isn't
        /// enough, since ads also write party sizes that way ("@2").
        /// </summary>
        public bool Qualified => Clock.Meridiem is not null || Zone is not null || Clock.Minute is not null || Ji;
    }

    private static readonly string[] Zones =
    [
        "ST", "UTC", "GMT", "BST", "CET", "CEST",
        "ET", "EST", "EDT", "CT", "CST", "CDT", "MT", "MST", "MDT", "PT", "PST", "PDT",
        "AET", "AEST", "AEDT", "ACST", "ACDT", "AWST", "NZST", "NZDT", "JST",
    ];

    private static List<Span> FindSpans(string text, List<Token> tokens, bool[] used, DateOnly seen)
    {
        var spans = new List<Span>();
        var i = 0;
        while (i < tokens.Count)
        {
            if (used[i] || tokens[i].Kind != Kind.Number || ReadClock(text, tokens, i) is not { } first || !StartsTime(text, tokens, i, first))
            {
                i++;
                continue;
            }

            if (DatedRange(text, tokens, i, first, seen) is { } dated)
            {
                spans.Add(dated);
                i = dated.Last + 1;
                continue;
            }

            // A range: a separator or から (from), then a second time. A dash may run on ("--") or end in an arrow ("->").
            var kara = From(tokens, first.Next);
            if (kara || IsRangeSeparator(At(tokens, first.Next)))
            {
                var j = first.Next + (kara ? 2 : 1);
                while (IsSymbol(At(tokens, j), '-') || IsSymbol(At(tokens, j), '>'))
                    j++;
                if (At(tokens, j) is { Kind: Kind.Word, Text: "LT" })
                    j++; // LT12:30~LT13:30
                if (DatedEnd(text, tokens, used, j, first, seen) is { } datedEnd)
                {
                    spans.Add(new Span(first.Clock, null, first.Zone ?? datedEnd.Zone, i, datedEnd.Last));
                    i = datedEnd.Last + 1;
                    continue;
                }

                var second = At(tokens, j) is { Kind: Kind.Number } && !used[j] ? ReadClock(text, tokens, j) : null;
                if (second is { } end && (first.Qualified || end.Qualified) && !(kara && HostAway(text, tokens, end)))
                {
                    spans.Add(new Span(first.Clock, end.Clock, end.Zone ?? first.Zone, i, end.Next - 1));
                    i = end.Next;
                    continue;
                }
            }

            if (HostAway(text, tokens, first))
            {
                i = first.Next;
                continue;
            }

            var endOnly = EndPrefix(tokens, i) || EndSuffix(text, tokens, first);
            if (endOnly || first.Qualified)
            {
                spans.Add(endOnly ? new Span(null, first.Clock, first.Zone, i, first.Next - 1) : new Span(first.Clock, null, first.Zone, i, first.Next - 1));
                i = first.Next;
                continue;
            }

            i++;
        }

        return spans;
    }

    /// <summary>
    /// Whether a time read at <paramref name="i"/> stands on its own rather than running on from what is
    /// before it (<see cref="JoinedToPrevious"/>). Four kinds may run on: one after LT ("LT13:30"), one
    /// with AM or PM after a word and a dot ("2NIGHT.10pm"), one with minutes after a label for opening
    /// hours and a colon ("営業時間:0:00", but not "営業時間:24時間" or "所要時間:1:30", which are how long),
    /// and a closing time with minutes or 時 after a slash or a colon ("17-33/10時頃〆").
    /// </summary>
    private static bool StartsTime(string text, List<Token> tokens, int i, Reading time)
    {
        var prev = At(tokens, i - 1);
        var beforePrev = At(tokens, i - 2);

        // The end of a range whose start isn't read ("4.30-6.30 AEST") is no opening of its own; "4.12 - 18.00 ST" is a date and a time
        if (time.Dotted && time.Clock.Meridiem is null && prev is { } dash && IsRangeSeparator(dash) && beforePrev is { Kind: Kind.Number } ended
            && IsSymbol(At(tokens, i - 3), '.') && Adjacent(ended, dash))
        {
            return false;
        }

        if (!JoinedToPrevious(tokens, i) || prev is { Kind: Kind.Word, Text: "LT" })
            return true;
        if (IsSymbol(prev, '.'))
            return time.Clock.Meridiem is not null && beforePrev is { Kind: Kind.Word };
        if (time.Clock.Minute is not null && (text.AsSpan(0, tokens[i].Start).EndsWith("営業時間:") || text.AsSpan(0, tokens[i].Start).EndsWith("活動時間:")))
            return true;
        return (IsSymbol(prev, '/') || (IsSymbol(prev, ':') && beforePrev is not { Kind: Kind.Number }))
            && (time.Ji || time.Clock.Minute is not null) && EndSuffix(text, tokens, time);
    }

    /// <summary>
    /// A range with a date after each time ("4PMDec5-5PMDec7 AEDT"), as its start and the first zone in it,
    /// or null. The end is left out: an <see cref="OpeningTime"/> can't end days after it starts, and one
    /// with no end lasts while the ad is listed.
    /// </summary>
    private static Span? DatedRange(string text, List<Token> tokens, int i, Reading first, DateOnly seen)
    {
        if (first.Clock.Meridiem is null || At(tokens, first.Next) is null || DateAt(tokens, first.Next, seen) is not { } from
            || !IsRangeSeparator(At(tokens, from.Next)) || At(tokens, from.Next + 1) is not { Kind: Kind.Number }
            || ReadClock(text, tokens, from.Next + 1) is not { } second || At(tokens, second.Next) is null
            || DateAt(tokens, second.Next, seen) is not { } to)
        {
            return null;
        }

        var zone = ZoneOf(At(tokens, to.Next));
        return new Span(first.Clock, null, first.Zone ?? second.Zone ?? zone, i, zone is null ? to.Next - 1 : to.Next, from.Date);
    }

    /// <summary>
    /// The end of a range at <paramref name="j"/> with a date before its time ("12月5日14時〜12月7日15時 JST"),
    /// as the zone after it and the index of its last token, or null. Like <see cref="DatedRange"/>, only the
    /// start is read; it takes the date before it.
    /// </summary>
    private static (string? Zone, int Last)? DatedEnd(string text, List<Token> tokens, bool[] used, int j, Reading first, DateOnly seen)
    {
        if (At(tokens, j) is not { Kind: Kind.Number } || used[j] || DateAt(tokens, j, seen) is not { } to
            || At(tokens, to.Next) is not { Kind: Kind.Number } || ReadClock(text, tokens, to.Next) is not { } end
            || !(first.Qualified || end.Qualified))
        {
            return null;
        }

        if (end.Zone is not null)
            return (end.Zone, end.Next - 1);
        // 15時 JST: 時 reads no zone. Spaced at most once and standing alone, so PT募集 (party wanted) is no zone.
        var zone = At(tokens, end.Next) is { } z && z.Start - tokens[end.Next - 1].End <= 1
            && !(At(tokens, end.Next + 1) is { Kind: not Kind.Symbol } run && Adjacent(z, run)) ? ZoneOf(z) : null;
        return (zone, zone is null ? end.Next - 1 : end.Next);
    }

    /// <summary>A dash, en or em dash, tilde or wave dash (〜), "to", "till", "til" or "until" between two times.</summary>
    private static bool IsRangeSeparator(Token? t) =>
        t is { Kind: Kind.Symbol, Text: "-" or "–" or "—" or "~" or "〜" }
        || (t is { Kind: Kind.Word } && t.Value.Text.ToLowerInvariant() is "to" or "till" or "til" or "until");

    /// <summary>から (from) at <paramref name="i"/>, which joins two times into a range: 15時から16時まで, 17時から19時オープン.</summary>
    private static bool From(List<Token> tokens, int i) =>
        At(tokens, i) is { Kind: Kind.Cjk, Text: "か" } ka && At(tokens, i + 1) is { Kind: Kind.Cjk, Text: "ら" } ra && Adjacent(ka, ra);

    /// <summary>"until 11pm", "till", "--2am", "~17:00", "〆14:00", "閉店19時", "閉店LT1200".</summary>
    private static bool EndPrefix(List<Token> tokens, int i)
    {
        if (i == 0)
            return false;
        var prev = tokens[i - 1];
        if (IsWord(prev, "until") || IsWord(prev, "till") || IsWord(prev, "til"))
            return true;
        var timeFirst = prev is { Kind: Kind.Word, Text: "LT" } ? i - 1 : i;
        if (At(tokens, timeFirst - 1) is { Kind: Kind.Cjk, Text: "店" } && At(tokens, timeFirst - 2) is { Kind: Kind.Cjk, Text: "閉" }
            && Adjacent(tokens[timeFirst - 1], tokens[timeFirst]))
        {
            return true;
        }

        if ((IsSymbol(prev, '~') || prev is { Kind: Kind.Cjk, Text: "〆" }) && Adjacent(prev, tokens[i]))
            return true;
        return IsSymbol(prev, '-') && IsSymbol(At(tokens, i - 2), '-') && Adjacent(tokens[i - 2], prev);
    }

    /// <summary>
    /// "18時〆", "16時close", "23時くらいまで", "10時頃〆", "LT13:30終了". Never a bare number: "25-24 〆16時" is
    /// a plot, and "ランク6まで" a rank.
    /// </summary>
    private static bool EndSuffix(string text, List<Token> tokens, Reading time) =>
        time.Qualified && LengthOfAny(AfterAbout(text, tokens, time), ["〆", "まで", "迄", "終了", "閉店", "close"]) > 0;

    /// <summary>"13時迄離席", "LT10:10まで離席": how long the host is away, not when the venue opens or closes.</summary>
    private static bool HostAway(string text, List<Token> tokens, Reading time) =>
        LengthOfAny(AfterAbout(text, tokens, time), ["まで離席", "迄離席"]) > 0;

    /// <summary>The text after a time, past a word for "about" (頃, ごろ, くらい, ぐらい).</summary>
    private static ReadOnlySpan<char> AfterAbout(string text, List<Token> tokens, Reading time)
    {
        if (time.Next >= tokens.Count)
            return [];
        var rest = text.AsSpan(tokens[time.Next].Start);
        return rest[LengthOfAny(rest, ["頃", "ごろ", "くらい", "ぐらい"])..];
    }

    /// <summary>Whether 〆, 終了 or 閉店 comes at <paramref name="next"/>. まで isn't enough after a four-digit number, which may be a price.</summary>
    private static bool ClosesAt(string text, List<Token> tokens, int next) =>
        next < tokens.Count && LengthOfAny(text.AsSpan(tokens[next].Start), ["〆", "終了", "閉店"]) > 0;

    /// <summary>The length of the first of <paramref name="words"/> that <paramref name="text"/> starts with, or 0.</summary>
    private static int LengthOfAny(ReadOnlySpan<char> text, ReadOnlySpan<string> words)
    {
        foreach (var word in words)
        {
            if (text.StartsWith(word, StringComparison.OrdinalIgnoreCase))
                return word.Length;
        }

        return 0;
    }

    /// <summary>
    /// Reads H, H:MM, H.MM or HMM, then AM/PM and a zone, which may be joined ("10pm-1amEST", "6MST") or
    /// spaced ("11 pm", "7 PM ST"), or 時 and its minutes ("23時半", "10時30分"). H.MM and H;MM need
    /// AM/PM or a zone after them. HMM needs AM or PM joined to it, or either with a zone, so prices and
    /// IDs aren't times. H;MM and HMM also count as a closing time ("17;30〆"), and HMM after LT.
    /// </summary>
    private static Reading? ReadClock(string text, List<Token> tokens, int i)
    {
        var h = tokens[i];
        if (h.Text.Length > 4)
            return null;
        var compact = h.Text.Length > 2;
        var hour = int.Parse(compact ? h.Text[..^2] : h.Text, CultureInfo.InvariantCulture);
        int? minute = compact ? int.Parse(h.Text[^2..], CultureInfo.InvariantCulture) : null;
        if (minute > 59)
            return null;
        char? separator = null;
        var next = i + 1;

        var sep = At(tokens, i + 1);
        var m = At(tokens, i + 2);
        if (!compact && sep is { Kind: Kind.Symbol, Text: ":" or "." or ";" } && Adjacent(h, sep.Value)
            && m is { Kind: Kind.Number, Text.Length: 2 } && Adjacent(sep.Value, m.Value))
        {
            var value = int.Parse(m.Value.Text, CultureInfo.InvariantCulture);
            if (value <= 59)
            {
                minute = value;
                separator = sep.Value.Text[0];
                next = i + 3;
            }
        }

        var after = At(tokens, next);
        if (after is { Kind: Kind.Cjk, Text: "時" } && Adjacent(tokens[next - 1], after.Value))
        {
            if (hour > 30 || minute is not null || At(tokens, next + 1) is { Kind: Kind.Cjk, Text: "間" } hours && Adjacent(after.Value, hours))
                return null; // 2時間 is two hours, how long
            var (minutes, end) = MinutesAfterJi(tokens, next + 1);
            // Stryker disable once Boolean : 時 makes the ad Japanese text, read on the 24-hour clock whatever LeadingZero says
            var clock = new Clock(hour, minutes, null, false);
            return new Reading(clock, null, end, Ji: true);
        }

        char? meridiem = null;
        string? zone = null;
        var joinedAmPm = false; // AM or PM, not A or P alone, joined to the time
        if (after is { Kind: Kind.Word } && after.Value.Start - tokens[next - 1].End <= 1)
        {
            var w = after.Value;
            var joined = Adjacent(tokens[next - 1], w);
            var upper = w.Text.ToUpperInvariant();
            if (joined && minute is null && w.Text == "st" && hour is 1 or 21)
                return null; // 1st, 21st: an ordinal, while server time is written ST (20ST, the glyph)
            if (Zones.Contains(upper))
            {
                zone = upper;
                next++;
            }
            else if (PointedMeridiem(tokens, next) is { } afterPointed)
            {
                meridiem = upper[0];
                next = afterPointed;
                ReadZone();
            }
            else if (upper is "AM" or "PM" || (joined && upper is "A" or "P"))
            {
                meridiem = upper[0];
                next++;
                joinedAmPm = joined && upper.Length == 2;
                ReadZone();
            }
            else if (joined)
            {
                var split = SplitMeridiem(upper);
                if (split is not null)
                {
                    meridiem = split.Value.Meridiem;
                    zone = split.Value.Zone;
                    joinedAmPm = upper[1] == 'M';
                    next++;
                }
            }
        }

        if (zone is "GMT" or "UTC" && Offset(tokens, next) is { } offset)
        {
            zone += offset.Text;
            next = offset.Next;
        }

        var leadingZero = h.Text.Length is 2 or 4 && h.Text[0] == '0';
        if (compact && !(joinedAmPm || (meridiem is not null && zone is not null)))
        {
            var lone = new Reading(new Clock(hour, minute, null, leadingZero), null, i + 1);
            return hour <= 24 && h.Text.Length == 4 && (AfterLt(tokens, i) || ClosesAt(text, tokens, i + 1)) ? lone : null;
        }

        if (separator is '.' or ';' && meridiem is null && zone is null)
        {
            var closing = new Reading(new Clock(hour, minute, null, leadingZero), null, next);
            if (separator == ';' && hour <= 24 && EndSuffix(text, tokens, closing))
                return closing;
            minute = null;
            next = i + 1;
        }

        if (hour is > 12 and < 24 && joinedAmPm && meridiem == 'P')
            meridiem = null; // 18pm is 18:00
        if (hour > (meridiem is null ? 24 : 12))
            return null;
        return new Reading(new Clock(hour, minute, meridiem, leadingZero), zone, next, Dotted: separator == '.' && minute is not null);

        // A zone after AM/PM, spaced or after a dot (10pm.est)
        void ReadZone()
        {
            var z = next;
            if (IsSymbol(At(tokens, z), '.') && Adjacent(tokens[z - 1], tokens[z]) && At(tokens, z + 1) is { } dotted && Adjacent(tokens[z], dotted))
                z++;
            if (At(tokens, z) is { } t && t.Start - tokens[z - 1].End <= 1 && ZoneOf(t) is { } found)
            {
                zone = found;
                next = z + 1;
            }
        }
    }

    /// <summary>
    /// The minutes joined to 時, as in 23時半 and 10時30分, or null, and the index after them. A number
    /// needs 分: 22時23時 is two hours.
    /// </summary>
    private static (int? Minute, int Next) MinutesAfterJi(List<Token> tokens, int i)
    {
        if (At(tokens, i) is not { } t || !Adjacent(tokens[i - 1], t))
            return (null, i);
        if (t is { Kind: Kind.Cjk, Text: "半" })
            return (30, i + 1);
        if (t is { Kind: Kind.Number, Text.Length: <= 2 } && At(tokens, i + 1) is { Kind: Kind.Cjk, Text: "分" } unit && Adjacent(t, unit)
            && int.Parse(t.Text, CultureInfo.InvariantCulture) is <= 59 and var minute)
        {
            return (minute, i + 2);
        }

        return (null, i);
    }

    /// <summary>
    /// The offset after GMT or UTC at <paramref name="i"/>, as written ("+8", "-5", "+5:30"), and the index
    /// after it, or null. A space may come before the sign ("GMT +8") but not after it, and the hours go up
    /// to 14, as offsets do. Hours with a word joined or a zone after are the next time ("9pm GMT-11pm",
    /// "20:00 GMT -01:00 GMT"), not an offset.
    /// </summary>
    private static (string Text, int Next)? Offset(List<Token> tokens, int i)
    {
        if (At(tokens, i) is not { Kind: Kind.Symbol, Text: "+" or "-" } sign || sign.Start - tokens[i - 1].End > 1
            || At(tokens, i + 1) is not { Kind: Kind.Number, Text.Length: <= 2 } hours || !Adjacent(sign, hours)
            || int.Parse(hours.Text, CultureInfo.InvariantCulture) > 14)
        {
            return null;
        }

        var text = sign.Text + hours.Text;
        var next = i + 2;
        if (IsSymbol(At(tokens, next), ':') && Adjacent(hours, tokens[next]) && At(tokens, next + 1) is { Kind: Kind.Number, Text.Length: 2 } minutes
            && Adjacent(tokens[next], minutes) && int.Parse(minutes.Text, CultureInfo.InvariantCulture) <= 59)
        {
            text += ":" + minutes.Text;
            next += 2;
        }

        return At(tokens, next) is { Kind: Kind.Word } after && (Adjacent(tokens[next - 1], after) || (after.Start - tokens[next - 1].End == 1 && ZoneOf(after) is not null))
            ? null
            : (text, next);
    }

    /// <summary>A zone's name upper-cased, or null when the token isn't one.</summary>
    private static string? ZoneOf(Token? t) =>
        t is { Kind: Kind.Word } && t.Value.Text.ToUpperInvariant() is var upper && Zones.Contains(upper) ? upper : null;

    /// <summary>LT, as Japanese ads write local time, right before the time: "LT13:30", "LT 1430".</summary>
    private static bool AfterLt(List<Token> tokens, int i) =>
        At(tokens, i - 1) is { Kind: Kind.Word, Text: "LT" } lt && tokens[i].Start - lt.End <= 1;

    /// <summary>The index after "P.M.", "a.m" and the like at <paramref name="i"/>, or null.</summary>
    private static int? PointedMeridiem(List<Token> tokens, int i)
    {
        var pointed = (IsWord(At(tokens, i), "A") || IsWord(At(tokens, i), "P")) && IsSymbol(At(tokens, i + 1), '.') && IsWord(At(tokens, i + 2), "M")
            && Adjacent(tokens[i], tokens[i + 1]) && Adjacent(tokens[i + 1], tokens[i + 2]);
        if (!pointed)
            return null;
        return IsSymbol(At(tokens, i + 3), '.') ? i + 4 : i + 3;
    }

    /// <summary>"AMEST" into A and EST, "PMET" into P and ET.</summary>
    private static (char Meridiem, string Zone)? SplitMeridiem(string upper)
    {
        foreach (var prefix in (string[])["AM", "PM", "A", "P"])
        {
            if (upper.StartsWith(prefix, StringComparison.Ordinal) && Zones.Contains(upper[prefix.Length..]))
                return (prefix[0], upper[prefix.Length..]);
        }

        return null;
    }

    /// <summary>A start and optional end on the 24-hour clock, filling in AM/PM where only one side says.</summary>
    private static (TimeOnly Start, TimeOnly? End) To24(Clock start, Clock? end, bool twentyFourHour)
    {
        if (end is null)
            return (Single(start, twentyFourHour), null);
        var e = end.Value;

        if (start.Meridiem is null && e.Meridiem is not null && !Literal(start, twentyFourHour))
        {
            var endTime = Single(e, twentyFourHour);
            return (Before(start, endTime), endTime);
        }

        var startTime = Single(start, twentyFourHour);
        return (startTime, e.Meridiem is null && !Literal(e, twentyFourHour) ? After(e, startTime) : Single(e, twentyFourHour));
    }

    /// <summary>Whether a clock without AM/PM is already on the 24-hour clock.</summary>
    private static bool Literal(Clock c, bool twentyFourHour) => twentyFourHour || c.Hour > 12 || c.Hour == 0 || c.LeadingZero;

    /// <summary>One time on its own: AM/PM as written, otherwise 1 to 11 read as evening.</summary>
    private static TimeOnly Single(Clock c, bool twentyFourHour)
    {
        var minute = c.Minute ?? 0;
        if (c.Meridiem is not null)
            return new TimeOnly((c.Hour % 12) + (c.Meridiem == 'P' ? 12 : 0), minute);
        if (Literal(c, twentyFourHour))
            return new TimeOnly(c.Hour % 24, minute);
        return new TimeOnly(c.Hour == 12 ? 12 : c.Hour + 12, minute);
    }

    /// <summary>The reading of a bare hour that falls within 12 hours before <paramref name="end"/>.</summary>
    private static TimeOnly Before(Clock c, TimeOnly end)
    {
        var am = new TimeOnly(c.Hour % 12, c.Minute ?? 0);
        var pm = am.AddHours(12);
        // Stryker disable once Equality : the readings are 12 hours apart, so their distances to end never tie
        return Forward(am, end) <= Forward(pm, end) ? am : pm;
    }

    /// <summary>The reading of a bare hour that falls within 12 hours after <paramref name="start"/>.</summary>
    private static TimeOnly After(Clock c, TimeOnly start)
    {
        var am = new TimeOnly(c.Hour % 12, c.Minute ?? 0);
        var pm = am.AddHours(12);
        // Stryker disable once Equality : the readings are 12 hours apart, so their distances from start never tie
        return Forward(start, am) <= Forward(start, pm) ? am : pm;
    }

    /// <summary>How far forward from <paramref name="from"/> to <paramref name="to"/>, wrapping at midnight; equal times are a whole day apart.</summary>
    private static TimeSpan Forward(TimeOnly from, TimeOnly to) => to == from ? TimeSpan.FromDays(1) : to - from;
}
