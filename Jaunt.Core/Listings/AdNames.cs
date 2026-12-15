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

    // What an ad is about, which names nothing when a bracket holds only these, as "[FC] Starlit Cactuars"
    private static readonly HashSet<string> Topics = new(StringComparer.OrdinalIgnoreCase) { "art", "fc", "cwls" };

    // What a number before them counts, so the number is no part of the name: "CELESTIAL 3 Year Anniversary"
    private static readonly HashSet<string> Counted = new(StringComparer.OrdinalIgnoreCase) { "year", "hours", "venues" };

    // Where an ad says to go that is no venue, besides worlds: "The Velvet Room @ Goblet"
    private static readonly HashSet<string> Places = new(StringComparer.OrdinalIgnoreCase)
    {
        "mist", "goblet", "gob", "lavender", "lav", "lb", "shirogane", "shiro", "empyreum", "empy", "emp", "discord", "twitch",
    };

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

    // Kinds of venue, which label an ad when a bracket holds only these, as "[ BAR ]", and name nothing alone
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
            // A bracket of only worlds says where the ad is listed. One with a rating, age or time in it
            // labels the ad, as in [Cafe RP] or [9PM ST], as does one of only a venue type, as [ BAR ].
            // One in ( or < is an aside, or a free company's tag, as <UMBRA> Order Obscura.
            var world = worlds(inner);
            if (NameOpeners.Contains(line[at], StringComparison.Ordinal) && !world && !HasTag(inner) && !IsLabel(inner))
                return IsTopic(inner) ? null : Fit(inner);
            // The name may be in a bracket passed over, as {Midnight Echoes - Open Tonight} or [Cuchulainn] <BLACK IVY>,
            // so what follows it is not read as one
            if (LeadsToTags(inner, worlds) || pastWorld && line[at] == '<' && !inner.Any(char.IsLower))
                return null;
            pastWorld |= world;
            at = close + 1;
        }

        return NamedFirst(line[at..], worlds);
    }

    /// <summary>
    /// The name in the text's first segment. One that is only tags or a time gives none, so the title is
    /// the whole line: a later segment is as often more about the ad as its name.
    /// </summary>
    private static string? NamedFirst(string text, Func<string, bool> worlds)
    {
        var end = SegmentEnd(text);
        if (Named(text[..end], worlds) is not { } named || EndsInHour(named, text[end..]))
            return null;
        // A lone venue type or tag is no name: "Bathhouse Open 24/7 | [The Dead Of Night]" is named in its brackets
        return named.Length > 0 && (VenueTypes.Contains(named) || IsTags(named)) ? Bracketed(text, untagged: true) : Fit(named);
    }

    /// <summary>
    /// The segment's name, or the venue's when it gives "event @ venue": empty if it has none, and null
    /// if what reads as one is as likely a part of it or other text.
    /// </summary>
    private static string? Named(string segment, Func<string, bool> worlds)
    {
        var words = segment.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        // Tags and a time before the name, as in "18+ OPEN tonight at 9pm EST Name"
        var skip = 0;
        while (skip < words.Length && (IsTags(words[skip]) || ClockSuffixes.Contains(words[skip]) || IsOpeningKind(words, skip) || IsOpeningOf(words, skip)))
        {
            // A number, or a word that only a time makes a tag, may be the name's own: "404 Bar & Grill", "A Midnight Rose"
            if (IsNumber(words[skip]) && words[skip] is not ("18" or "21") && !(skip + 1 < words.Length && ClockSuffixes.Contains(words[skip + 1]))
                || ClockSuffixes.Contains(words[skip]) && !(skip > 0 && (char.IsAsciiDigit(words[skip - 1][^1]) || ClockSuffixes.Contains(words[skip - 1]))))
                return null;
            // A leading "@" is passed over as a tag is, but a place after it is still no venue
            if (words[skip] == "@" && IsPlace(words, skip + 1, worlds))
                return null;
            skip++;
        }

        // "Come by the Honeysuckle Teahouse", "Follow the stars to MIDNIGHT ECHOES": the name starts at
        // the first word with a capital after the invitation and the small words that join it on.
        // One in capitals may be the name's own, so only "STEP UP" is read, as a name.
        if (skip < words.Length && Invitations.Contains(words[skip]) && !(words[skip] == "STEP" && skip + 1 < words.Length && words[skip + 1] == "UP"))
        {
            if (IsCapitals(words[skip]))
                return null;
            var name = skip + 1;
            while (name < words.Length && (Linking.Contains(words[name]) && !(IsThe(words[name]) && StartsUpper(words, name + 1)) || !StartsUpper(words, name)))
                name++;
            skip = name;
        }

        for (var i = skip; i < words.Length; i++)
        {
            // "at" joins an event to a venue only before a capital: "Cafe at the End" is one name
            if (words[i] == "@" || string.Equals(words[i], "at", StringComparison.OrdinalIgnoreCase) && !StartsWithDigit(words, i + 1) && StartsUpper(words, i + 1))
            {
                // "At" may be a word of the name, as "Breakfast At Tiffany's", and a place after it leaves
                // the part before as likely the event's name as the venue's
                if (words[i] == "At" || IsPlace(words, i + 1, worlds))
                    return null;
                // A part in lower case is the sentence going on, not a name: "Come see us @ primal ..."
                if (Cut(words[(i + 1)..]) is not { } venue)
                    return null;
                return Capitalised(venue) is { Length: > 0 } after ? after : Cut(words[skip..i]) is { } before ? Capitalised(before) : null;
            }
        }

        return Cut(words[skip..]);
    }

    /// <summary>Whether the word is a world, district or site, as after "@": where to go, not the venue there.</summary>
    private static bool IsPlace(string[] words, int i, Func<string, bool> worlds) =>
        i < words.Length && words[i].Trim(Decoration) is var place && (Places.Contains(place) || worlds(place));

    /// <summary>The words up to the first that says the ad has moved on from the name, then the leading run in capitals. Null if a number in them counts something.</summary>
    private static string? Cut(string[] words)
    {
        // A rating or age after the name ends it, as in "Name 18+ NSFW"
        var end = 0;
        while (end < words.Length && !Stops(words, end) && (end == 0 || !IsTag(words[end])) && !IsOpeningKind(words, end))
        {
            if (IsNumber(words[end]) && end + 1 < words.Length && Counted.Contains(words[end + 1].TrimEnd(Trailing)))
                return null;
            end++;
        }

        // "on" or "at" left last goes on to a place cut away, as the address in "Night 2 of our Weekend of Gift Giving on Crystal > Mateus";
        // left alone it names nothing
        if (end > 0 && words[end - 1] is "on" or "at")
            end--;
        // "The DRUNKEN BARD Bards Choice Night", "Bingo @ A DEMON'S DEN Live DJs": the run in capitals may follow "The" or "A"
        var lead = end > 1 && (IsThe(words[0]) || words[0] == "A") && IsCapitals(words[1]) ? 1 : 0;
        if (end - lead > 2 && IsCapitals(words[lead]))
        {
            var caps = lead + 1;
            while (caps < end && (IsCapitals(words[caps]) || !words[caps].Any(char.IsLetter)))
                caps++;
            end = caps;
        }

        return string.Join(' ', words, 0, end).Trim(Decoration).Trim();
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

    /// <summary>Where the text's first separator or dash beside a space is, or its end.</summary>
    private static int SegmentEnd(string text)
    {
        var end = 0;
        while (end < text.Length && !IsDash(text, end) && !Separators.Contains(text[end], StringComparison.Ordinal))
            end++;
        return end;
    }

    /// <summary>
    /// Whether the text is a name and then only tags, as "Midnight Echoes - Open Tonight". A slash joins one
    /// more of a kind, as "Relax/AFK", so the text before it is a tag too.
    /// </summary>
    private static bool LeadsToTags(string text, Func<string, bool> worlds)
    {
        var end = SegmentEnd(text);
        return end < text.Length && text[end] != '/' && IsTags(text[end..]) && !IsLabel(text[..end]) && !worlds(text[..end]);
    }

    /// <summary>Whether the name ends in an hour whose range or minutes are cut away, as "Velvet Room 8" of "Velvet Room 8 - 11".</summary>
    private static bool EndsInHour(string named, string rest)
    {
        var last = named[(named.LastIndexOf(' ') + 1)..];
        return last.Length <= 2 && IsNumber(last) && rest.Length > 0 && (rest[0] == ':' || IsDash(rest, 0))
            && rest[1..].TrimStart() is { Length: > 0 } next && char.IsAsciiDigit(next[0]);
    }

    /// <summary>Whether the word is a bare number, as "404".</summary>
    private static bool IsNumber(string word) => word.All(char.IsAsciiDigit);

    private static bool IsDash(string line, int i) =>
        line[i] is '-' or '–' or '—' or '~' && (i > 0 && line[i - 1] == ' ' || i + 1 < line.Length && line[i + 1] == ' ');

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

    /// <summary>Whether a word names nothing alone: a tag, a kind of venue or opening, a weekday or a small word.</summary>
    internal static bool IsGeneric(string word) =>
        TagWords.Contains(word) || VenueTypes.Contains(word) || OpeningKinds.Contains(word) || StopWords.Contains(word) || Linking.Contains(word);

    /// <summary>Whether the text is only what the ad is about, as "FC"; with another word it is a name, as "Art Cafe".</summary>
    private static bool IsTopic(string text) => Words(text).All(Topics.Contains);

    /// <summary>Whether any word of the text is a tag, an age or a time, or the text has no words.</summary>
    private static bool HasTag(string text) =>
        !Words(text).Any() || Words(text).Any(w => TagWords.Contains(w) || w.Length <= 2 && char.IsAsciiDigit(w[0]) || IsTime([w], 0));

    /// <summary>
    /// Whether the word is a tag or an age, as "18+" or "NSFW"; a word of only punctuation, as "&amp;", is not.
    /// A bare number goes on in a name, as "Night 2 of our Weekend" or "FACTORY 54", unless it is an age: "Simple Pleasures 18 Bath Lounge".
    /// </summary>
    private static bool IsTag(string word) =>
        Words(word).Any() && IsTags(word) && (!word.All(char.IsAsciiDigit) || word is "18" or "21");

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
                return IsTopic(name) ? null : name;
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
