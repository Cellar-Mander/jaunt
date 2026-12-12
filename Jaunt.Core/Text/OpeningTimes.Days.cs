using System.Globalization;

namespace Jaunt.Core.Text;

public static partial class OpeningTimes
{
    // "tues", "thurs" and plurals such as "Mondays" are read by dropping a final s.
    private static readonly Dictionary<string, DayOfWeek> Weekdays = new(StringComparer.OrdinalIgnoreCase)
    {
        ["mon"] = DayOfWeek.Monday, ["monday"] = DayOfWeek.Monday,
        ["tue"] = DayOfWeek.Tuesday, ["tuesday"] = DayOfWeek.Tuesday,
        ["wed"] = DayOfWeek.Wednesday, ["wednesday"] = DayOfWeek.Wednesday,
        ["thu"] = DayOfWeek.Thursday, ["thur"] = DayOfWeek.Thursday, ["thursday"] = DayOfWeek.Thursday,
        ["fri"] = DayOfWeek.Friday, ["friday"] = DayOfWeek.Friday,
        ["sat"] = DayOfWeek.Saturday, ["saturday"] = DayOfWeek.Saturday,
        ["sun"] = DayOfWeek.Sunday, ["sunday"] = DayOfWeek.Sunday,
    };

    // Words naming a district, after which a/b is a ward and plot ("Mist 3/31", "Shiro-9/24"), not a date.
    // "Em" is left out: it is also 'em.
    private static readonly HashSet<string> DistrictWords = new(
        Enum.GetNames<District>().Concat(CommunityAliases.Districts.Select(d => d.Value.Split(' ')[^1]))
            .Where(w => w.Length >= 2 && w != "Em"),
        StringComparer.OrdinalIgnoreCase);

    private const string JapaneseWeekdays = "日月火水木金土"; // in DayOfWeek order

    private static readonly string[] Months =
        ["jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec"];

    /// <summary>"24/7", "always open" or 24時間営業 (open 24 hours), but not 24時間営業終わって (the 24 hours are over).</summary>
    private static bool FindAlways(string text, List<Token> tokens, bool[] used)
    {
        var found = false;
        for (var i = 0; i < tokens.Count; i++)
        {
            var next = At(tokens, i + 1);
            var afterNext = At(tokens, i + 2);
            if (tokens[i] is { Kind: Kind.Number, Text: "24" } && IsSymbol(next, '/') && Adjacent(tokens[i], next.Value)
                && afterNext is { Kind: Kind.Number, Text: "7" } && Adjacent(next.Value, afterNext.Value))
            {
                used[i] = used[i + 1] = used[i + 2] = true;
                found = true;
            }
            else if ((IsWord(tokens[i], "always") && IsWord(next, "open"))
                || (tokens[i] is { Kind: Kind.Number, Text: "24" } && text.AsSpan(tokens[i].End) is ['時', '間', '営', '業', .. var rest]
                    && rest is not ['終', ..]))
            {
                found = true;
            }
        }

        return found;
    }

    /// <summary>
    /// Every date, with the index of its first token: 7/11, 07.11., Nov 5th, 16th Nov. Skips the
    /// tokens of 24/7. Its own tokens need no marking: none of them can start a time, since a time
    /// needs AM/PM, a zone, a colon or 時 right after its hour, and <see cref="NumberedDateAt"/>
    /// refuses a dotted date followed by AM, PM or a zone.
    /// </summary>
    private static List<(int First, DateOnly Date)> FindDates(List<Token> tokens, bool[] used, DateOnly seen)
    {
        var dates = new List<(int, DateOnly)>();
        var i = 0;
        while (i < tokens.Count)
        {
            var found = used[i] ? null : DateAt(tokens, i, seen);
            if (found is null)
            {
                i++;
                continue;
            }

            dates.Add((i, found.Value.Date));
            i = found.Value.Next;
        }

        return dates;
    }

    /// <summary>A date starting at <paramref name="i"/>, and the index of the token after it.</summary>
    private static (DateOnly Date, int Next)? DateAt(List<Token> tokens, int i, DateOnly seen)
    {
        var t = tokens[i];

        var numbered = t.Kind == Kind.Number ? NumberedDateAt(tokens, i, seen) : null;
        if (numbered is not null)
            return (numbered.Value, i + 3);

        if (t.Kind == Kind.Number && t.Text.Length <= 2)
        {
            // 16th Nov
            var j = i + 1;
            var suffix = At(tokens, j);
            if (suffix is { Kind: Kind.Word } && Adjacent(t, suffix.Value) && suffix.Value.Text.ToLowerInvariant() is "st" or "nd" or "rd" or "th")
                j++;
            var month = MonthOf(At(tokens, j));
            var named = month is not null ? Day(month.Value, t, seen) : null;
            if (named is not null)
                return (named.Value, j + 1);
        }

        if (t.Kind == Kind.Number && JapaneseDate(tokens, i, seen) is { } japanese)
            return (japanese, i + 4);

        var mo = MonthOf(t);
        if (mo is not null)
        {
            // Nov 5th, Nov. 5
            var j = i + 1;
            if (IsSymbol(At(tokens, j), '.'))
                j++;
            var n = At(tokens, j);
            var monthFirst = n is { Kind: Kind.Number } && n.Value.Text.Length <= 2 ? Day(mo.Value, n.Value, seen) : null;
            if (monthFirst is not null)
                return (monthFirst.Value, j + 1);
        }

        return null;
    }

    /// <summary>
    /// The date each span is on: the last date before it, or the first date when none comes before
    /// it ("8pm on 11/13"). One merge pass, since both lists are in text order.
    /// </summary>
    private static Dictionary<Span, DateOnly> DatesOfSpans(List<(int First, DateOnly Date)> dates, List<Span> spans)
    {
        var result = new Dictionary<Span, DateOnly>();
        if (dates.Count == 0)
            return result;
        var d = 0;
        foreach (var span in spans)
        {
            while (d + 1 < dates.Count)
            {
                // Stryker disable once Equality : a span never starts on a date's first token: N.NN is a clock only with AM/PM or a zone right after, which isn't a date, and N/N is never a clock
                if (dates[d + 1].First > span.First)
                    break;
                d++;
            }
            result[span] = span.Date ?? dates[d].Date;
        }

        return result;
    }

    /// <summary>12月5日 at <paramref name="i"/>, but not 12月31日まで (until then), or null.</summary>
    private static DateOnly? JapaneseDate(List<Token> tokens, int i, DateOnly seen)
    {
        var month = tokens[i];
        if (month.Text.Length > 2 || At(tokens, i + 1) is not { Kind: Kind.Cjk, Text: "月" } || At(tokens, i + 2) is not { Kind: Kind.Number, Text.Length: <= 2 } day
            || At(tokens, i + 3) is not { Kind: Kind.Cjk, Text: "日" } || !Adjacent(month, tokens[i + 1]) || !Adjacent(tokens[i + 1], day)
            || !Adjacent(day, tokens[i + 3]) || At(tokens, i + 4) is { Kind: Kind.Cjk, Text: "迄" }
            || (At(tokens, i + 4) is { Kind: Kind.Cjk, Text: "ま" } && At(tokens, i + 5) is { Kind: Kind.Cjk, Text: "で" }))
        {
            return null;
        }

        return Day(int.Parse(month.Text, CultureInfo.InvariantCulture), day, seen);
    }

    /// <summary>
    /// a/b or a.b at <paramref name="i"/>, standing on its own: not part of a run such as W2/30,
    /// 2.3.4.6 or 80s/90s/00, nor a ward and plot after a district (Mist 3/31). A dotted date needs a two-digit second number or a dot after it
    /// (07.11, 7.11.), so map coordinates like (13.8,11.4) aren't dates.
    /// </summary>
    private static DateOnly? NumberedDateAt(List<Token> tokens, int i, DateOnly seen)
    {
        var a = tokens[i];
        var sep = At(tokens, i + 1);
        var b = At(tokens, i + 2);
        if (JoinedToPrevious(tokens, i) || !(IsSymbol(sep, '/') || IsSymbol(sep, '.')) || !Adjacent(a, sep.Value)
            || b is not { Kind: Kind.Number } || !Adjacent(sep.Value, b.Value) || AfterDistrict(tokens, i, b.Value))
        {
            return null;
        }

        var second = b.Value;
        var trailingDot = false;
        var after = At(tokens, i + 3);
        if (after is not null && Adjacent(second, after.Value))
        {
            if (after.Value.Kind != Kind.Symbol || IsSymbol(after, '/') || IsSymbol(after, ':'))
                return null;
            if (IsSymbol(after, '.'))
            {
                var more = At(tokens, i + 4);
                if (more is { Kind: Kind.Number } && Adjacent(after.Value, more.Value))
                    return null;
                trailingDot = true;
            }
        }

        if (a.Text == "1" && second.Text == "2" && IsWord(after, "nite"))
            return null; // "80s 1/2 NITE": half a night
        if (IsSymbol(sep, '.') && second.Text.Length != 2 && !trailingDot)
            return null;
        if (IsSymbol(sep, '.') && !trailingDot && after is { Kind: Kind.Word } && after.Value.Start - second.End <= 1
            && (after.Value.Text.ToUpperInvariant() is "AM" or "PM" || PointedMeridiem(tokens, i + 3) is not null || ZoneOf(after) is not null))
        {
            return null; // 10.30 pm, 10.30 P.M. and 10.30 ST are times
        }

        // a number too long for an int ("call 12345678901/12", "10000000000.00 gil") is no day or month
        if (!int.TryParse(a.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var first)
            || !int.TryParse(second.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var last))
        {
            return null;
        }

        return NumberedDate(first, last, seen);
    }

    /// <summary>
    /// Whether a/b at <paramref name="i"/> is a ward (1-30) and plot (1-60) with a district's name just before
    /// it and only "-", "|", ".", "," or ":" between, as the address parser reads it.
    /// </summary>
    private static bool AfterDistrict(List<Token> tokens, int i, Token b)
    {
        // b needs no range check: outside 1-60 it is no day or month either
        if (tokens[i].Text.Length > 2 || b.Text.Length > 2 || int.Parse(tokens[i].Text, CultureInfo.InvariantCulture) is < 1 or > 30)
            return false;
        var j = i;
        do
        {
            j--;
        }
        while (At(tokens, j) is { Kind: Kind.Symbol, Text: "-" or "|" or "." or "," or ":" });
        return IsWordIn(At(tokens, j), DistrictWords);
    }

    private static int? Month(string word)
    {
        if (word.Length < 3)
            return null;
        var lower = word.ToLowerInvariant();
        var index = Array.IndexOf(Months, lower[..3]);
        if (index < 0)
            return null;
        var full = CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(index + 1).ToLowerInvariant();
        return lower.Length == 3 || full == lower || (lower == "sept") ? index + 1 : null;
    }

    private static int? MonthOf(Token? t) => t is { Kind: Kind.Word } ? Month(t.Value.Text) : null;

    private static DateOnly? Day(int month, Token day, DateOnly seen) =>
        Nearest(month, int.Parse(day.Text, CultureInfo.InvariantCulture), seen);

    /// <summary>a/b as day/month or month/day, whichever falls nearer the day the ad was seen.</summary>
    private static DateOnly? NumberedDate(int a, int b, DateOnly seen)
    {
        var monthFirst = Nearest(a, b, seen);
        var dayFirst = Nearest(b, a, seen);
        if (monthFirst is null)
            return dayFirst;
        if (dayFirst is null)
            return monthFirst;
        return Distance(monthFirst.Value, seen) <= Distance(dayFirst.Value, seen) ? monthFirst : dayFirst;
    }

    /// <summary>The date with this month and day nearest to <paramref name="seen"/>, in its year or the ones either side.</summary>
    private static DateOnly? Nearest(int month, int day, DateOnly seen)
    {
        if (month is < 1 or > 12 || day < 1)
            return null;
        DateOnly? best = null;
        for (var year = seen.Year - 1; year <= seen.Year + 1; year++)
        {
            if (day > DateTime.DaysInMonth(year, month))
                continue;
            var candidate = new DateOnly(year, month, day);
            if (best is null || Distance(candidate, seen) < Distance(best.Value, seen))
                best = candidate;
        }

        return best;
    }

    private static int Distance(DateOnly a, DateOnly b) => Math.Abs(a.DayNumber - b.DayNumber);

    /// <summary>
    /// Day words that apply to the whole ad (today, tonight, tomorrow) and weekdays, which apply only
    /// to a time or date right after them: "FRI 17 ST" is Friday, "Goth Friday w DJs" names an event.
    /// </summary>
    private static (OpeningDay Day, Dictionary<Span, DayOfWeek> Weekdays) FindDays(
        string text, List<Token> tokens, List<Span> spans)
    {
        var day = OpeningDay.None;
        var weekdays = new Dictionary<Span, DayOfWeek>();
        var spanAt = spans.ToDictionary(s => s.First);

        for (var i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i];
            DayOfWeek? weekday = null;
            var after = i + 1;

            if (t.Kind == Kind.Word)
            {
                var lower = t.Text.ToLowerInvariant();
                // "2NIGHT" and "2ORROW" are a number and a word
                var two = At(tokens, i - 1) is { Kind: Kind.Number, Text: "2" } number && Adjacent(number, t) && !JoinedToPrevious(tokens, i - 1);
                if (lower is "today" or "tonight" or "tonite" || (two && lower is "night" or "nite"))
                    day = day == OpeningDay.None ? OpeningDay.Today : day;
                else if (lower == "tomorrow" || (two && lower is "orrow" or "morrow"))
                    day = day == OpeningDay.None ? OpeningDay.Tomorrow : day;
                else
                    weekday = WeekdayOf(lower);
            }
            else if (t.Kind == Kind.Cjk)
            {
                var rest = text.AsSpan(t.Start);
                if (rest.StartsWith("本日", StringComparison.Ordinal) || rest.StartsWith("今日", StringComparison.Ordinal)
                    || rest.StartsWith("今夜", StringComparison.Ordinal))
                {
                    day = day == OpeningDay.None ? OpeningDay.Today : day;
                }
                else if (rest.StartsWith("明日", StringComparison.Ordinal))
                {
                    day = day == OpeningDay.None ? OpeningDay.Tomorrow : day;
                }
                else if (JapaneseWeekday(rest) >= 0)
                {
                    weekday = (DayOfWeek)JapaneseWeekday(rest);
                    after = i + 2;
                    if (At(tokens, after) is { Kind: Kind.Cjk, Text: "日" })
                        after++;
                }
            }

            if (weekday is null)
                continue;

            // Skip up to two of . , @ - "at" between the weekday and its time.
            for (var skipped = 0; skipped < 2 && (IsDaySeparator(At(tokens, after)) || IsWord(At(tokens, after), "at")); skipped++)
                after++;
            if (spanAt.TryGetValue(after, out var span))
                weekdays.TryAdd(span, weekday.Value);
        }

        return (day, weekdays);
    }

    /// <summary>A weekday name or its plural ("Tues", "Mondays"), lower-cased, or null.</summary>
    private static DayOfWeek? WeekdayOf(string lower) =>
        Weekdays.TryGetValue(lower, out var w) || (lower.EndsWith('s') && Weekdays.TryGetValue(lower[..^1], out w)) ? w : null;

    /// <summary>The weekday of 金曜 and the like at the start of <paramref name="rest"/>, in DayOfWeek order, or -1.</summary>
    private static int JapaneseWeekday(ReadOnlySpan<char> rest) =>
        rest is [_, '曜', ..] ? JapaneseWeekdays.IndexOf(rest[0], StringComparison.Ordinal) : -1;

    private static bool IsDaySeparator(Token? t) => IsSymbol(t, '.') || IsSymbol(t, ',') || IsSymbol(t, '@') || IsSymbol(t, '-');
}
