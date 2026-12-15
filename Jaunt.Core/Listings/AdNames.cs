using System.Globalization;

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
        "open", "now", "tonight", "today", "only", "immersive", "heavy", "opening", "venuead", "hiring", "recruiting", "non", "afk",
        "eu", "na", "oce", "jp",
    };

    // What an ad is about, which labels it when a bracket holds only these, as "[ART] The Prancing Moogle's ...",
    // though no tag in a name: "PRIMAL ART CLUB", "Zalera FC"
    private static readonly HashSet<string> Topics = new(StringComparer.OrdinalIgnoreCase)
    {
        "art", "fc", "cwls",
    };

    // Words that make "is" of a following 's, as "It's" or "that's": no possessive, so a sentence, not a name, goes on there
    private static readonly HashSet<string> Contracted = new(StringComparer.OrdinalIgnoreCase)
    {
        "it", "that", "let", "here", "there", "what", "who", "where", "how", "he", "she",
    };

    // What a number before them counts, which ends the name before the number: "RAVISH 3 Hours of TECHNO", "CELESTIAL 3 Year Anniversary"
    private static readonly HashSet<string> Counted = new(StringComparer.OrdinalIgnoreCase) { "year", "hours", "venues" };

    // Words that make a tag of the opening after them, as "Soft Opening" or "GRAND REOPENING", though no tag alone: "The Grand Hotel"
    private static readonly HashSet<string> OpeningKinds = new(StringComparer.OrdinalIgnoreCase) { "grand", "soft" };

    // Words a name stops before: the ad goes on to say it is open, when, or who plays
    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        // "open", "now", "tonight" and the like are tags, which end a name too
        "opens", "present", "presents", "presenting",
        "is", "until", "till", "til", "host", "hosts", "ft", "feat",
        "mon", "tue", "wed", "thu", "fri", "sat", "sun", "monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday",
    };

    // Words an ad opens with to invite people in before naming the place: "Come by the Teahouse"
    private static readonly HashSet<string> Invitations = new(StringComparer.OrdinalIgnoreCase)
    {
        "come", "join", "visit", "welcome", "follow", "stop", "swing", "head", "step", "please",
    };

    // Small words an invitation passes over before the name, even written with a capital
    private static readonly HashSet<string> Linking = new(StringComparer.OrdinalIgnoreCase)
    {
        "to", "the", "by", "us", "our", "in", "into", "for", "a", "an", "and", "my", "over", "on", "down", "out",
    };

    // Kinds of venue an ad may put before its name as a label: "BAR A DEMON'S DEN"
    private static readonly HashSet<string> VenueTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "bar", "club", "nightclub", "cafe", "café", "tavern", "pub", "inn", "lounge", "bathhouse", "spa", "teahouse", "restaurant", "casino", "venue",
    };

    private static readonly HashSet<string> ClockSuffixes = new(StringComparer.OrdinalIgnoreCase)
    {
        "am", "pm", "a", "p", "st", "est", "cst", "pst", "et", "edt", "cdt", "pdt", "mst", "ct", "pt", "gmt", "bst", "cet", "aest", "aedt",
    };

    private static readonly string[] Weekdays = ["mon", "tue", "wed", "thu", "fri", "sat", "sun"];

    private const string Openers = "[【「『《(（{<";
    private const string Closers = "]】」』》)）}>";
    // Only these brackets hold a name; ( and { hold tags or asides
    private const string NameOpeners = "[【「『《";
    private const string Separators = "|｜/!！。:：,()（）[]{}\"“”≪≫《》<>【】「」『』•†";
    private static readonly char[] Decoration = [.. "-~*=♡★☆♥♦✦✧·.:,&+/"];

    /// <summary>The name the ad's first line leads with, or null if it gives none.</summary>
    /// <param name="line">The first line of the ad's normalised text.</param>
    /// <param name="parsed">
    /// Where in the ad's normalised text the parsers read an address, a time or a date, which can't be
    /// part of a name: each is read as a separator.
    /// </param>
    /// <param name="namesOnlyWorlds">
    /// Whether a bracket's text names only worlds or data centres, as "[Cuchulainn]": one leading the
    /// line labels where the ad is listed rather than naming it. Null to read such a bracket as any other.
    /// </param>
    public static string? Find(string line, IReadOnlyList<Range>? parsed = null, Func<string, bool>? namesOnlyWorlds = null)
    {
        if (parsed is not null)
            line = Masked(line, parsed);
        var worlds = namesOnlyWorlds ?? (_ => false);

        if (HasJapanese(line))
            return Bracketed(line[PastWorlds(line, worlds)..]);

        var at = 0;
        var pastWorld = false;
        while (true)
        {
            at = SkipDecoration(line, at);
            if (at >= line.Length || Openers.IndexOf(line[at], StringComparison.Ordinal) < 0)
                break;
            var close = line.IndexOf(Closers[Openers.IndexOf(line[at], StringComparison.Ordinal)], at + 1);
            if (close == -1)
                break;
            var inner = line[(at + 1)..close];
            if (worlds(inner))
            {
                pastWorld = true;
                at = close + 1;
                continue;
            }
            // A bracket with a rating, age or time in it labels the ad, as in [Cafe RP] or [9PM ST],
            // unless only tags follow a separator in it: {Name - Open Tonight}. One in ( or < is an aside,
            // but one in < in capitals after the world names the ad, as [Cuchulainn] <BLACK IVY>;
            // without the world it is as often a free company's tag, as <UMBRA> Order Obscura.
            // One with only a venue type in it labels the ad too, as [ BAR ] or (Cafe/AFK), as does one of only its topic, as [ART].
            if (!HasTag(inner) && !IsLabel(inner) && !IsTopic(inner) && (NameOpeners.Contains(line[at], StringComparison.Ordinal) || pastWorld && line[at] == '<' && !inner.Any(char.IsLower)))
                return Fit(inner);
            if (!LeadsToSlash(inner) && Segments(inner, 0).ToList() is [var lead, _, ..] parts && !IsLabel(lead) && !worlds(lead) && parts.Skip(1).All(IsTags) && FirstNamed(inner) is { } named)
                return named;
            at = close + 1;
        }

        return FirstNamed(line[at..]);
    }

    /// <summary>The name in the first segment that gives one: one that is only tags or a time is passed over.</summary>
    private static string? FirstNamed(string text)
    {
        foreach (var segment in Segments(text, 0))
        {
            // A segment of only tags names nothing, as Named passes over tags
            if (Named(segment) is { Length: > 0 } named)
            {
                // A lone venue type or tag is no name: "Bathhouse Open 24/7 | [The Dead Of Night]" is named in its brackets
                return VenueTypes.Contains(named) || IsTags(named) ? Bracketed(text, untagged: true) : Fit(named);
            }
            // An invitation that names nothing is prose; what follows it is no name either
            if (segment.Split(' ', StringSplitOptions.RemoveEmptyEntries).SkipWhile(IsTags).FirstOrDefault() is { } first && Invitations.Contains(first))
                return null;
        }

        return null;
    }

    /// <summary>The segment's name, or "event @ venue" when it gives both and they are short.</summary>
    private static string Named(string segment)
    {
        var words = segment.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        // Tags and a time before the name, as in "18+ OPEN tonight at 9pm EST Name"
        var skip = 0;
        while (skip < words.Length && (IsTags(words[skip]) || Stops(words, skip) || ClockSuffixes.Contains(words[skip]) || IsOpeningKind(words, skip) || IsOpeningOf(words, skip)))
            skip++;
        // "Come by the Honeysuckle Teahouse", "Follow the stars to MIDNIGHT ECHOES": the name starts at
        // the first word with a capital after the invitation and the small words that join it on
        if (skip < words.Length && Invitations.Contains(words[skip]))
        {
            var name = skip + 1;
            while (name < words.Length && (Linking.Contains(words[name]) && !(IsThe(words[name]) && StartsUpper(words, name + 1)) || !StartsUpper(words, name)))
                name++;
            skip = name;
        }
        // A number before a venue type is the name's own: "404 Bar", "226 CLUB". One or two digits are an age or an hour.
        else if (skip > 0 && skip < words.Length && VenueTypes.Contains(words[skip].Trim(Decoration)) && words[skip - 1] is { Length: > 2 } number && number.All(char.IsAsciiDigit))
            skip--;

        for (var i = skip; i < words.Length; i++)
        {
            // "at" joins an event to a venue only before a capital: "Cafe at the End" is one name
            if (words[i] == "@" || string.Equals(words[i], "at", StringComparison.OrdinalIgnoreCase) && !StartsWithDigit(words, i + 1) && StartsUpper(words, i + 1))
            {
                // A part in lower case is the sentence going on, not a name: "Come see us @ primal ..."
                var before = Capitalised(Cut(words[skip..i]));
                var after = Capitalised(Cut(words[(i + 1)..]));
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
        // A venue type before an article and a name in capitals labels it: "BAR A DEMON'S DEN" is A DEMON'S DEN.
        // Without the article the type is the name's own word, as in "CLUB SKYFALL".
        if (words.Length > 2 && VenueTypes.Contains(words[0].Trim(Decoration)) && IsCapitals(words[0]) && words[1] is "A" or "AN" or "THE" && IsCapitals(words[2]))
            words = words[1..];
        // A rating or age after the name ends it, as in "Name 18+ NSFW"
        var end = 0;
        while (end < words.Length && !Stops(words, end) && (end == 0 || !IsTag(words, end)) && !IsOpeningKind(words, end))
            end++;
        // "on" or "at" left last goes on to a place cut away, as the address in "Night 2 of our Weekend of Gift Giving on Crystal > Mateus";
        // left alone it names nothing, so a later segment may
        if (end > 0 && words[end - 1] is "on" or "at")
            end--;
        // "The DRUNKEN BARD Bards Choice Night", "A DEMON'S DEN Live DJs": the run in capitals may follow "The" or "A"
        var lead = end > 1 && (IsThe(words[0]) || words[0] == "A") && IsCapitals(words[1]) ? 1 : 0;
        if (end - lead > 2 && IsCapitals(words[lead]))
        {
            var caps = lead + 1;
            while (caps < end && (IsCapitals(words[caps]) || !words[caps].Any(char.IsLetter)))
                caps++;
            end = caps;
        }

        var name = string.Join(' ', words, 0, end).Trim(Decoration).Trim();
        if (name.Length <= MaxLength)
            return name;
        // Too long for a name: "Lucid Dream's sushi and bathhouse your favorite venue" is Lucid Dream's.
        // "It's" and the like start a sentence instead: "The Maid's Basin has been reborn. It's gone spicy" is The Maid's Basin has been reborn.
        for (var i = 0; i + 1 < end; i++)
        {
            if (!words[i].EndsWith("'s", StringComparison.OrdinalIgnoreCase) && !words[i].EndsWith("’s", StringComparison.OrdinalIgnoreCase))
                continue;
            // Leading the span it leaves no name, and the span stays too long, so the title is the line, not a later part
            if (Contracted.Contains(words[i][..^2]))
                return i == 0 ? name : string.Join(' ', words, 0, i).Trim(Decoration).Trim();
            if (char.IsLower(words[i + 1][0]))
                return string.Join(' ', words, 0, i + 1).Trim(Decoration).Trim();
        }

        return name;
    }

    /// <summary>
    /// Whether the word is "grand" or "soft" before an opening, which together tag the ad: "Soft Opening | Nova District",
    /// "TECH-X CLUB GRAND OPENING". Not after a word in lower case, as the sentence "invite you to the grand reopening" goes on.
    /// </summary>
    private static bool IsOpeningKind(string[] words, int i) =>
        i + 1 < words.Length && OpeningKinds.Contains(words[i]) && (i == 0 || !char.IsLower(words[i - 1][0]))
        && words[i + 1].TrimEnd(Trailing).ToLowerInvariant() is "open" or "opening" or "reopening";

    /// <summary>Whether the word is "of" after an opening, as "GRAND OPENING OF ANTIQUE Cafe" goes on to the name.</summary>
    private static bool IsOpeningOf(string[] words, int i) =>
        i > 0 && string.Equals(words[i], "of", StringComparison.OrdinalIgnoreCase) && string.Equals(words[i - 1], "opening", StringComparison.OrdinalIgnoreCase);

    private static bool Stops(string[] words, int i)
    {
        var word = words[i];
        // Punctuation run on, as in "OPEN@" or "now!", doesn't hide the word
        if (StopWords.Contains(word.TrimEnd(Trailing)))
            return true;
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
        // No word holds a colon, or starts with a dash, as both split segments
        if (rest.Length == 0)
            return i + 1 < words.Length && ClockSuffixes.Contains(words[i + 1]);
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
            if (!IsDash(line, i) && !Separators.Contains(line[i], StringComparison.Ordinal))
                continue;
            yield return line[start..i].Trim();
            start = i + 1;
        }

        yield return line[start..].Trim();
    }

    private static bool IsDash(string line, int i) =>
        line[i] is '-' or '–' or '—' or '~' && (i > 0 && line[i - 1] == ' ' || i + 1 < line.Length && line[i + 1] == ' ');

    /// <summary>
    /// Whether the text's first segment ends at a slash, which joins it to the next as one more of a kind,
    /// as "Relax/AFK" or "Immersive RP/SFW": the text before it is a tag too, though no tag word.
    /// </summary>
    private static bool LeadsToSlash(string text)
    {
        var i = 0;
        while (i < text.Length && !IsDash(text, i) && !Separators.Contains(text[i], StringComparison.Ordinal))
            i++;
        return i < text.Length && text[i] == '/';
    }

    /// <summary>Whether the text is only tags: ratings, ages, "open now" and the like, or nothing.</summary>
    private static bool IsTags(string text)
    {
        foreach (var word in Words(text))
        {
            // A word is all digits or has none (Words splits where they meet), so its first character tells
            if (!char.IsAsciiDigit(word[0]) && !TagWords.Contains(word))
                return false;
        }

        return true;
    }

    /// <summary>
    /// Whether the text only labels the ad: tags, ages and venue types, as "Cafe/AFK". Text with no word
    /// in it labels nothing but names nothing either, so it counts too, as HasTag counts it a tag.
    /// A longer number with a venue type is a name, as "Club 1999".
    /// </summary>
    private static bool IsLabel(string text)
    {
        // Split only where letters and digits end, so "Cafe724" is a name, not a venue type and a number
        var words = new string([.. text.Select(c => char.IsLetterOrDigit(c) ? c : ' ')]).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.All(w => VenueTypes.Contains(w) || TagWords.Contains(w) || w.Length <= 2 && w.All(char.IsAsciiDigit));
    }

    /// <summary>Whether the text is only what the ad is about, as "ART" or "FC": with a venue type it is a name, as "Art Cafe".</summary>
    private static bool IsTopic(string text) => Words(text).All(Topics.Contains);

    /// <summary>Whether any word of the text is a tag, an age or a time, or the text has no words.</summary>
    private static bool HasTag(string text) =>
        !Words(text).Any() || Words(text).Any(w => TagWords.Contains(w) || w.Length <= 2 && char.IsAsciiDigit(w[0]) || IsTime([w], 0));

    /// <summary>
    /// Whether the word is a tag or an age, as "18+" or "NSFW"; a word of only punctuation, as "&amp;", is not.
    /// A bare number goes on in a name, as "Night 2 of our Weekend" or "FACTORY 54", unless it is an age,
    /// counts what follows, or is an hour left last where a separator cut its minutes or range away:
    /// "Simple Pleasures 18 Bath Lounge", "CELESTIAL 3 Year Anniversary", "Starlit Hall 8:30 EST".
    /// </summary>
    private static bool IsTag(string[] words, int i)
    {
        var word = words[i];
        if (!Words(word).Any() || !IsTags(word))
            return false;
        if (!word.All(char.IsAsciiDigit) || word is "18" or "21")
            return true;
        return i + 1 < words.Length ? Counted.Contains(words[i + 1].TrimEnd(Trailing)) : word.Length <= 2 && int.Parse(word, CultureInfo.InvariantCulture) <= 12;
    }

    private static IEnumerable<string> Words(string text)
    {
        // Split where letters meet digits too, so "NSFW18+" is two tags
        var start = -1;
        for (var i = 0; i <= text.Length; i++)
        {
            var letter = i < text.Length && char.IsLetterOrDigit(text[i]);
            if (letter && start >= 0 && char.IsAsciiDigit(text[i]) != char.IsAsciiDigit(text[i - 1]))
            {
                yield return text[start..i];
                start = i;
            }
            else if (letter && start < 0)
                start = i;
            else if (!letter && start >= 0)
            {
                yield return text[start..i];
                start = -1;
            }
        }
    }

    /// <summary>Where the line goes on after the brackets leading it that name only worlds or label it, as "【RP】【Typhon】".</summary>
    private static int PastWorlds(string line, Func<string, bool> worlds)
    {
        var at = SkipDecoration(line, 0);
        while (at < line.Length && Openers.IndexOf(line[at], StringComparison.Ordinal) is var kind and >= 0
            && line.IndexOf(Closers[kind], at + 1) is var close and > 0 && (worlds(line[(at + 1)..close]) || IsLabel(line[(at + 1)..close])))
            at = SkipDecoration(line, close + 1);
        return at;
    }

    private static int SkipDecoration(string line, int at)
    {
        while (at < line.Length && (line[at] == ' ' || Array.IndexOf(Decoration, line[at]) >= 0))
            at++;
        return at;
    }

    private static readonly char[] Trailing = [.. ".,!?@:;~*"];

    private static bool IsThe(string word) => string.Equals(word, "the", StringComparison.OrdinalIgnoreCase);

    private static bool StartsUpper(string[] words, int i) => i < words.Length && (char.IsUpper(words[i][0]) || char.IsAsciiDigit(words[i][0]));

    private static bool StartsWithDigit(string[] words, int i) => i < words.Length && char.IsAsciiDigit(words[i][0]);

    /// <summary>A word in capitals: two or more letters, none of them lower case.</summary>
    private static bool IsCapitals(string word) => word.Count(char.IsLetter) >= 2 && !word.Any(char.IsLower);

    /// <summary>The first bracketed text that fits as a name and isn't only tags, as Japanese ads put a name in 【】 or 「」.</summary>
    /// <param name="untagged">Pass over a bracket with any tag, age or time in it, as [18+ Lala-friendly] or [9PM ST].</param>
    private static string? Bracketed(string line, bool untagged = false)
    {
        for (var at = 0; at < line.Length; at++)
        {
            var kind = NameOpeners.IndexOf(line[at], StringComparison.Ordinal);
            if (kind < 0)
                continue;
            var close = line.IndexOf(Closers[kind], at + 1);
            if (close == -1)
                return null;
            if (Fit(line[(at + 1)..close]) is { } name && !IsTags(name) && !IsLabel(name) && !(untagged && HasTag(name)))
                return name;
            at = close;
        }

        return null;
    }

    private static string Masked(string line, IReadOnlyList<Range> parsed)
    {
        var chars = line.ToCharArray();
        foreach (var range in parsed)
        {
            var (start, length) = range.GetOffsetAndLength(int.MaxValue);
            for (var i = start; i < Math.Min(start + length, chars.Length); i++)
                chars[i] = '|';
        }

        return new string(chars);
    }

    private static bool HasJapanese(string line) =>
        line.Any(c => c is >= '぀' and <= 'ヿ' or >= '一' and <= '鿿');

    private static string Capitalised(string part) => part.Length > 0 && char.IsLower(part[0]) ? "" : part;

    /// <summary>
    /// The name trimmed, or null if it is too short, too long, has no letter or starts in lower case,
    /// as a sentence's middle does ("late", "for a limited time").
    /// </summary>
    private static string? Fit(string? name)
    {
        // Decoration around a name, matched or not, as "›› PILLOWTALK ‹‹": all but what can end a name
        name = name?.Trim();
        while (name is { Length: > 0 } && !char.IsLetterOrDigit(name[0]) && name[0] is not ('\'' or '’'))
            name = name[1..].TrimStart();
        // The loop above leaves the name empty or starting with what this one keeps, so this never empties it
        if (name is { Length: > 0 })
        {
            while (!char.IsLetterOrDigit(name[^1]) && name[^1] is not ('\'' or '’' or '!' or '?' or ')'))
                name = name[..^1].TrimEnd();
        }
        return name is { Length: >= 2 and <= MaxLength } && name.Any(char.IsLetter) && !char.IsLower(name[0]) ? name : null;
    }
}
