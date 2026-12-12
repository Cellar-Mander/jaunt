namespace Jaunt.Core.Listings;

/// <summary>
/// The venue name or event title a Party Finder ad leads with, for its title, worked out from the
/// first line of its normalised text. Null when no short, clean name can be read, so the title
/// falls back to the line itself.
/// </summary>
public static class AdNames
{
    /// <summary>The longest name taken, in characters; a longer one is more likely a sentence than a name.</summary>
    public const int MaxLength = 40;

    // Words that label an ad rather than name it: ratings, open now, region, recruiting
    private static readonly HashSet<string> TagWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "rp", "sfw", "nsfw", "sfwrp", "nsfwrp", "ooc", "ic", "lgbt", "lgbtq", "lgbtqia", "mature",
        "open", "now", "tonight", "today", "only", "immersive", "heavy", "opening", "venuead", "hiring",
        "eu", "na", "oce", "jp",
    };

    // Words a name stops before: the ad goes on to say it is open, when, or who plays
    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "open", "opens", "opening", "now", "tonight", "today", "present", "presents", "presenting",
        "until", "till", "til", "host", "hosts", "w/", "ft", "ft.", "feat", "feat.",
        "mon", "tue", "wed", "thu", "fri", "sat", "sun", "monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday",
    };

    // After "is", these say what the venue is doing, not what it is called
    private static readonly HashSet<string> AfterIs = new(StringComparer.OrdinalIgnoreCase) { "open", "now", "back", "having", "hosting" };

    private static readonly HashSet<string> ClockSuffixes = new(StringComparer.OrdinalIgnoreCase)
    {
        "am", "pm", "a", "p", "st", "est", "cst", "pst", "et", "edt", "cdt", "pdt", "mst", "ct", "pt", "gmt", "bst", "cet", "aest", "aedt",
    };

    private static readonly string[] Weekdays = ["mon", "tue", "wed", "thu", "fri", "sat", "sun"];

    private const string Openers = "[【「『《(（{";
    private const string Closers = "]】」』》)）}";
    // Only these brackets hold a name; ( and { hold tags or asides
    private const string NameOpeners = "[【「『《";
    private const string Separators = "|｜/!！。:：,()（）[]{}\"“”≪≫《》<>【】「」『』•†";
    private static readonly char[] Decoration = [.. "-~*=♡★☆♥♦✦✧·.:,&+/"];

    /// <summary>The name the ad's first line leads with, or null if it gives none.</summary>
    /// <param name="line">The first line of the ad's normalised text.</param>
    public static string? Find(string line)
    {
        if (HasJapanese(line))
            return Bracketed(line);

        var at = 0;
        while (true)
        {
            at = SkipDecoration(line, at);
            if (at >= line.Length || Openers.IndexOf(line[at], StringComparison.Ordinal) < 0)
                break;
            var close = line.IndexOf(Closers[Openers.IndexOf(line[at], StringComparison.Ordinal)], at + 1);
            if (close < 0)
                break;
            var inner = line[(at + 1)..close];
            // A bracket with a rating, age or time in it labels the ad, as in [Cafe RP] or [9PM ST]
            if (!HasTag(inner))
                return NameOpeners.Contains(line[at], StringComparison.Ordinal) ? Fit(inner) : null;
            at = close + 1;
        }

        // The first segment that names something: one that is only tags or a time is passed over
        foreach (var segment in Segments(line, at))
        {
            if (!IsTags(segment) && Named(segment) is { Length: > 0 } named)
                return Fit(named);
        }

        return null;
    }

    /// <summary>The segment's name, or "event @ venue" when it gives both and they are short.</summary>
    private static string Named(string segment)
    {
        var words = segment.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        // Tags and a time before the name, as in "18+ OPEN tonight at 9pm EST Name"
        var skip = 0;
        while (skip < words.Length && (IsTags(words[skip]) || Stops(words, skip) || ClockSuffixes.Contains(words[skip])))
            skip++;
        for (var i = skip; i < words.Length; i++)
        {
            if (words[i] == "@" || string.Equals(words[i], "at", StringComparison.OrdinalIgnoreCase) && !StartsWithDigit(words, i + 1))
            {
                var before = Cut(words[skip..i]);
                var after = Cut(words[(i + 1)..]);
                if (before.Length == 0 || after.Length == 0)
                    return before.Length == 0 ? after : before;
                // Joined by the word as written, so a name with "at" in it reads as before
                return before.Length + after.Length + words[i].Length + 2 <= MaxLength ? $"{before} {words[i]} {after}" : after;
            }
        }

        return Cut(words[skip..]);
    }

    /// <summary>The words up to the first that says the ad has moved on from the name, then the leading run in capitals.</summary>
    private static string Cut(string[] words)
    {
        // A rating or age after the name ends it, as in "Name 18+ NSFW"
        var end = 0;
        while (end < words.Length && !Stops(words, end) && (end == 0 || !IsTag(words[end])))
            end++;
        if (end > 2 && IsCapitals(words[0]))
        {
            var caps = 1;
            while (caps < end && (IsCapitals(words[caps]) || !words[caps].Any(char.IsLetter)))
                caps++;
            end = caps;
        }

        return string.Join(' ', words, 0, end).Trim(Decoration).Trim();
    }

    private static bool Stops(string[] words, int i)
    {
        var word = words[i];
        if (StopWords.Contains(word.TrimEnd('.')))
            return true;
        if (string.Equals(word, "is", StringComparison.OrdinalIgnoreCase))
            return i + 1 < words.Length && AfterIs.Contains(words[i + 1]);
        if (string.Equals(word, "from", StringComparison.OrdinalIgnoreCase) || string.Equals(word, "at", StringComparison.OrdinalIgnoreCase))
            return StartsWithDigit(words, i + 1);
        if (string.Equals(word, "this", StringComparison.OrdinalIgnoreCase) || string.Equals(word, "on", StringComparison.OrdinalIgnoreCase))
            return i + 1 < words.Length && Weekdays.Any(d => words[i + 1].StartsWith(d, StringComparison.OrdinalIgnoreCase));
        return IsTime(words, i);
    }

    /// <summary>A clock time (9pm, 8:30 EST), a range of hours (8-11), or an amount (50M).</summary>
    private static bool IsTime(string[] words, int i)
    {
        var word = words[i];
        var digits = 0;
        while (digits < word.Length && char.IsAsciiDigit(word[digits]))
            digits++;
        if (digits == 0)
            return false;
        var rest = word[digits..];
        if (rest is "m" or "M")
            return true;
        if (digits > 2)
            return false;
        if (rest.Length >= 3 && rest[0] == ':' && char.IsAsciiDigit(rest[1]) && char.IsAsciiDigit(rest[2]))
            rest = rest[3..];
        if (rest.Length == 0)
            return i + 1 < words.Length && (ClockSuffixes.Contains(words[i + 1]) || words[i + 1].StartsWith('-'));
        if (rest[0] == '-')
            return rest.Length > 1 && char.IsAsciiDigit(rest[1]);
        // 1st, 21st: an ordinal, not 1 server time
        if (rest.StartsWith("st", StringComparison.Ordinal) && word[digits - 1] == '1' && !(digits == 2 && word[0] == '1'))
            return false;
        // 9pm, 8PM-12AM, 9p-1aEST: the letters straight after the hour
        var letters = 0;
        while (letters < rest.Length && char.IsAsciiLetter(rest[letters]))
            letters++;
        return ClockSuffixes.Contains(rest[..letters]);
    }

    /// <summary>The line from <paramref name="at"/> split at separators and at dashes beside a space.</summary>
    private static IEnumerable<string> Segments(string line, int at)
    {
        var start = at;
        for (var i = at; i < line.Length; i++)
        {
            var c = line[i];
            var dash = c is '-' or '–' or '—' or '~' && (i > 0 && line[i - 1] == ' ' || i + 1 < line.Length && line[i + 1] == ' ');
            if (!dash && !Separators.Contains(c, StringComparison.Ordinal))
                continue;
            yield return line[start..i].Trim();
            start = i + 1;
        }

        yield return line[start..].Trim();
    }

    /// <summary>Whether the text is only tags: ratings, ages, "open now" and the like, or nothing.</summary>
    private static bool IsTags(string text)
    {
        foreach (var word in Words(text))
        {
            if (!word.All(char.IsAsciiDigit) && !TagWords.Contains(word))
                return false;
        }

        return true;
    }

    /// <summary>Whether any word of the text is a tag, an age or a time, or the text has no words.</summary>
    private static bool HasTag(string text) =>
        !Words(text).Any() || Words(text).Any(w => TagWords.Contains(w) || w.Length <= 2 && w.All(char.IsAsciiDigit) || IsTime([w], 0));

    /// <summary>Whether the word is a tag or an age, as "18+" or "NSFW"; a word of only punctuation, as "&amp;", is not.</summary>
    private static bool IsTag(string word) => Words(word).Any() && IsTags(word);

    private static IEnumerable<string> Words(string text)
    {
        var start = -1;
        for (var i = 0; i <= text.Length; i++)
        {
            var letter = i < text.Length && char.IsLetterOrDigit(text[i]);
            if (letter && start < 0)
                start = i;
            else if (!letter && start >= 0)
            {
                yield return text[start..i];
                start = -1;
            }
        }
    }

    private static int SkipDecoration(string line, int at)
    {
        while (at < line.Length && (line[at] == ' ' || Array.IndexOf(Decoration, line[at]) >= 0))
            at++;
        return at;
    }

    private static bool StartsWithDigit(string[] words, int i) => i < words.Length && char.IsAsciiDigit(words[i][0]);

    /// <summary>A word in capitals: two or more letters, none of them lower case.</summary>
    private static bool IsCapitals(string word) => word.Count(char.IsLetter) >= 2 && !word.Any(char.IsLower);

    /// <summary>The first bracketed text that fits as a name and isn't only tags, as Japanese ads put a name in 【】 or 「」.</summary>
    private static string? Bracketed(string line)
    {
        for (var at = 0; at < line.Length; at++)
        {
            var kind = NameOpeners.IndexOf(line[at], StringComparison.Ordinal);
            if (kind < 0)
                continue;
            var close = line.IndexOf(Closers[kind], at + 1);
            if (close < 0)
                return null;
            if (Fit(line[(at + 1)..close]) is { } name && !IsTags(name))
                return name;
            at = close;
        }

        return null;
    }

    private static bool HasJapanese(string line) =>
        line.Any(c => c is >= '぀' and <= 'ヿ' or >= '一' and <= '鿿');

    /// <summary>The name trimmed, or null if it is too short, too long or has no letter.</summary>
    private static string? Fit(string? name)
    {
        name = name?.Trim(Decoration).Trim();
        return name is { Length: >= 2 and <= MaxLength } && name.Any(char.IsLetter) ? name : null;
    }
}
