namespace Jaunt.Core.Listings;

/// <summary>
/// The first line of an ad's normalised text, as its title, less what is certainly no part of a name at
/// its start and end: brackets of only worlds or tags, and the addresses and times the parsers read. It
/// is never cut at a word, as no word tells a name from a sentence. The rules are in
/// <c>docs/design.md</c> under "Listing browser", "Ingest".
/// </summary>
internal static class AdLine
{
    // Words that label an ad in a bracket of their own, as "[SFW RP]" or "(18+)": only those real ads use so, and "now", so "OPEN NOW" alone is no title
    private static readonly HashSet<string> TagWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "rp", "18", "21", "sfw", "nsfw", "immersive", "heavy", "lgbtq", "lgbtqia", "ooc", "only", "non", "afk", "open", "now",
    };

    private const string Openers = "[【「『《(（{<";
    private const string Closers = "]】」』》)）}>";
    private const string Quotes = "\"“”≪≫";

    // What sets a time or address off from the words beside it. Not ":" or "/", which join: "Open: 9pm", "Fri/Sat"
    private const string Separators = "|｜•·@!！?？。";

    // Dropped from an edge with what they set off, as a lone "|" or "-" is
    private static readonly char[] Leftover = [.. " |｜•·@,、-–—~:/"];

    // A part of the line that is no name: a parsed address or time, or a label in brackets
    private readonly record struct Part(int Start, int End, bool Bracket);

    /// <summary>The line without what is certainly no name at its ends, or whole when nothing else is left.</summary>
    /// <param name="line">The first line of the ad's normalised text.</param>
    /// <param name="parsed">Where in the ad's normalised text the parsers read an address, a time or a date.</param>
    /// <param name="namesOnlyWorlds">Whether a text names only worlds or data centres.</param>
    public static string Trim(string line, IReadOnlyList<Range> parsed, Func<string, bool> namesOnlyWorlds)
    {
        var parts = Parts(line, parsed, namesOnlyWorlds);
        // From each end inwards, over parts with no word between them, to the last that is set off from what stays
        var start = 0;
        for (int i = 0, at = 0; i < parts.Count && GapEnd(line, at) == parts[i].Start; i++)
        {
            at = parts[i].End;
            if (parts[i].Bracket || IsSetOff(line[at..GapEnd(line, at)], i + 1 < parts.Count && GapEnd(line, at) == parts[i + 1].Start))
                start = at;
        }

        var end = line.Length;
        for (int i = parts.Count - 1, at = end; i >= 0 && GapStart(line, at) == parts[i].End; i--)
        {
            at = parts[i].Start;
            if (parts[i].Bracket || IsSetOff(line[GapStart(line, at)..at], i > 0 && GapStart(line, at) == parts[i - 1].End))
                end = at;
        }

        // The two meet, or pass each other, when the whole line is parts, which leaves nothing
        var kept = line[start..Math.Max(start, end)];
        if (start > 0)
            kept = kept.TrimStart([.. Leftover, '!', '.']);
        if (end < line.Length)
            kept = kept.TrimEnd(Leftover);
        return kept.Any(char.IsLetter) && !IsLabel(kept, namesOnlyWorlds) ? kept : line;
    }

    /// <summary>The parsed ranges in the line and the brackets that only label it, in order; a bracket takes in the ranges inside it.</summary>
    private static List<Part> Parts(string line, IReadOnlyList<Range> parsed, Func<string, bool> namesOnlyWorlds)
    {
        var parts = new List<Part>();
        var masked = line.ToCharArray();
        foreach (var range in parsed)
        {
            var start = range.Start.Value;
            var end = Math.Min(range.End.Value, line.Length);
            // Stryker disable once Equality : a parsed range is never empty, and never starts at the line break, so start is never end
            if (start >= end)
                continue;
            parts.Add(new Part(start, end, false));
            Array.Fill(masked, ' ', start, end - start);
        }

        for (var at = 0; at < line.Length; at++)
        {
            if (Openers.IndexOf(masked[at], StringComparison.Ordinal) is var kind and >= 0 && Array.IndexOf(masked, Closers[kind], at) is var close and > 0
                && line[at..close].Any(char.IsLetterOrDigit) && IsLabel(new string(masked, at, close - at), namesOnlyWorlds))
            {
                parts.RemoveAll(p => p.End > at && p.End <= close);
                parts.Add(new Part(at, close + 1, true));
                at = close;
            }
        }

        parts.Sort((a, b) => a.Start.CompareTo(b.Start));
        return parts;
    }

    /// <summary>Where the marks and spaces from <paramref name="at"/> on end: at a word, a bracket or a quote.</summary>
    private static int GapEnd(string line, int at)
    {
        while (at < line.Length && IsGap(line[at]))
            at++;
        return at;
    }

    /// <summary>Where the marks and spaces up to <paramref name="at"/> start: after a word, a bracket or a quote.</summary>
    private static int GapStart(string line, int at)
    {
        while (at > 0 && IsGap(line[at - 1]))
            at--;
        return at;
    }

    private static bool IsGap(char c) =>
        !char.IsLetterOrDigit(c) && !Openers.Contains(c, StringComparison.Ordinal) && !Closers.Contains(c, StringComparison.Ordinal) && !Quotes.Contains(c, StringComparison.Ordinal);

    /// <summary>
    /// Whether the marks between a time or address and what is beside it set it off, rather than it going on
    /// from a sentence, as in "open until 3am". A comma or dash joins two of them: "Fri, Sat", "8pm - 2am".
    /// </summary>
    private static bool IsSetOff(string gap, bool betweenParts) =>
        gap.Any(c => Separators.Contains(c, StringComparison.Ordinal)) || !betweenParts && (gap.Contains(',', StringComparison.Ordinal) || gap.Length > 1 && gap.Any(c => c is '-' or '–' or '—' or '~'));

    /// <summary>Whether each word of the text is a tag or names a world, as "RP | Mateus".</summary>
    private static bool IsLabel(string text, Func<string, bool> namesOnlyWorlds)
    {
        var words = new string([.. text.Select(c => char.IsLetterOrDigit(c) ? c : ' ')]);
        return words.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(TagWords.Contains) || namesOnlyWorlds(text)
            || text.Split(['|', '/', ',', '-']) is { Length: > 1 } pieces && pieces.All(p => IsLabel(p, namesOnlyWorlds));
    }
}
