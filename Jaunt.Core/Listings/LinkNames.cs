using System.Collections.Frozen;
using Jaunt.Core.Text;

namespace Jaunt.Core.Listings;

/// <summary>
/// A venue name an ad's own site link gives it: the run of the ad's words whose letters spell the
/// link's host slug, as "The Warden's Grace" for <c>thewardensgrace.carrd.co</c>. Only a carrd page
/// (<c>carrd.co</c>, <c>crd.co</c>) or a domain of the venue's own counts; chat, stream, short-link
/// and other shared sites never name the venue (<see cref="SharedHosts"/>). The rules are in
/// <c>docs/design.md</c> under "Listing browser", "Names from site links".
/// </summary>
public static class LinkNames
{
    /// <summary>The most ad words a name spelling a slug may take.</summary>
    private const int MaxWords = 5;

    /// <summary>The longest name taken, in characters; a longer one is more likely a sentence than a name.</summary>
    private const int MaxLength = 40;

    /// <summary>The fewest letters of a slug a name must spell when it spells only the start of it.</summary>
    private const int MinPrefix = 4;

    private static readonly string[] SiteHosts = [".carrd.co", ".crd.co"];

    /// <summary>
    /// Two-label hosts that are someone else's site, never a venue's own, as ads link them: Discord,
    /// Twitch, Partake, short links, social and video sites, game and raid tools. A host of three or more
    /// labels counts only on carrd, so subdomains of these need no entry.
    /// </summary>
    internal static readonly FrozenSet<string> SharedHosts = FrozenSet.Create(StringComparer.OrdinalIgnoreCase,
    [
        "discord.gg", "discord.com", "discordapp.com", "disboard.org", "dyno.gg",
        "twitch.tv", "twitch.com", "t.tv", "kick.com", "youtube.com", "youtu.be", "streamable.com",
        "prtk.gg", "partake.gg", "ffxivvenues.com", "rphub.co",
        "bit.ly", "tinyurl.com", "tiny.cc", "x.gd", "t.co", "ffxiv.link", "lit.link", "linktr.ee", "me-l.co", "ourl.jp", "l1nq.com",
        "x.com", "twitter.com", "bsky.app", "instagram.com", "tiktok.com", "tumblr.com", "reddit.com", "facebook.com",
        "carrd.co", "crd.co", "google.com", "imgur.com", "pastebin.com", "ko-fi.com", "vgen.co", "strawpoll.com", "timeful.app",
        "finalfantasyxiv.com", "finalfantasy.com", "wtfdig.info", "raidplan.io", "tomestone.gg",
    ]);

    /// <summary>
    /// The name the ad's site links give it: the first run of ad words that spells a link's slug, or null.
    /// No other name is read from an ad, so one for an event at a venue is named for the venue.
    /// </summary>
    /// <param name="text">The ad's normalised text, all of it.</param>
    /// <param name="links">The ad's links (<see cref="WebLinks.Find(NormalisedText)"/>).</param>
    public static string? Find(string text, IReadOnlyList<WebLink> links)
    {
        List<(int, int)>? inLinks = null;
        foreach (var link in links)
        {
            if (Slug(link.Uri) is { } slug && Spelled(text, slug, inLinks ??= LinkSpans(text, links)) is { } spelled)
                return spelled;
        }

        return null;
    }

    /// <summary>
    /// The letters and digits of the site's own name, in lower case, without "ffxiv" or "xiv" at either
    /// end: the subdomain of a carrd page, or the domain of a two-label host not in
    /// <see cref="SharedHosts"/>. Null for any other link, or a slug too short to spell.
    /// </summary>
    public static string? Slug(Uri uri)
    {
        if (!WebLinks.IsWeb(uri))
            return null;
        var host = uri.Host;
        if (host.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
            host = host[4..];
        var first = host.IndexOf('.', StringComparison.Ordinal);
        // Stryker disable once Equality : a host starting with a dot leaves an empty label, too short for a slug either way
        if (first <= 0)
            return null;
        string label;
        if (first == host.LastIndexOf('.'))
        {
            if (SharedHosts.Contains(host))
                return null;
            label = host[..first];
        }
        else if (SiteHosts.Any(s => host.Length - s.Length == first && host.EndsWith(s, StringComparison.OrdinalIgnoreCase)))
            label = host[..first];
        else
            return null;

        var slug = Letters(label);
        foreach (var game in (string[])["ffxiv", "xiv"])
        {
            if (slug.StartsWith(game, StringComparison.Ordinal))
                slug = slug[game.Length..];
            if (slug.EndsWith(game, StringComparison.Ordinal))
                slug = slug[..^game.Length];
        }

        return slug.Length >= MinPrefix ? slug : null;
    }

    /// <summary>
    /// The first run of up to <see cref="MaxWords"/> words outside the links whose letters spell the slug,
    /// else the longest that spells at least half of its start and ends where the words do, or null. Words
    /// in a run are joined only by spaces, dashes, dots, apostrophes or "&amp;", so a run never crosses a
    /// separator such as "|"; no word in it is a lone letter but "a", as "P hox ie" splits a name,
    /// and none spelling the whole slug is over <see cref="MaxLength"/>.
    /// One word alone must start in a capital or digit and not run on into another capitalised word:
    /// "draw" in a sentence or "Vermillion" of "Vermillion Star Society" names nothing.
    /// </summary>
    private static string? Spelled(string text, string slug, List<(int Start, int End)> inLinks)
    {
        var minPrefix = Math.Max(MinPrefix, (slug.Length + 1) / 2);
        string? best = null;
        var bestLength = 0;
        for (var start = 0; start < text.Length; start++)
        {
            if (!char.IsLetterOrDigit(text[start]) || start > 0 && IsWordChar(text[start - 1]) || InLink(start, inLinks))
                continue;

            var matched = 0;
            var end = start;
            var words = 0;
            // Whether the words stop after the run, at a separator, a link or the end, rather than going on unspelled
            var ended = false;
            for (var at = start; words < MaxWords;)
            {
                var wordEnd = WordEnd(text, at);
                if (Spell(text, at, wordEnd, slug, matched) is not ({ } through, var spelledTo) || through - matched == 1 && char.IsLetter(text[at]) && text[at] is not ('a' or 'A'))
                    break;
                (matched, end) = (through, spelledTo);
                words++;
                at = NextWord(text, wordEnd);
                ended = at < 0 || InLink(at, inLinks);
                if (matched == slug.Length)
                {
                    // One too long for a title leaves the search going on
                    if ((words > 1 || Alone(text, start, at, ended)) && Fits(text[start..end]) is { } whole)
                        return whole;
                    break;
                }

                if (ended)
                    break;
            }

            if (ended && matched < slug.Length && matched >= minPrefix && matched > bestLength && (words > 1 || Alone(text, start, 0, true)) && Fits(text[start..end]) is { } fit)
                (best, bestLength) = (fit, matched);
        }

        return best;
    }

    /// <summary>Whether one word alone may be a name: it starts in a capital or digit, and the next word, at <paramref name="next"/>, doesn't.</summary>
    private static bool Alone(string text, int start, int next, bool ended) =>
        !char.IsLower(text[start]) && (ended || !char.IsUpper(text[next]));

    /// <summary>
    /// How much of the slug is spelled after the word from <paramref name="at"/> to <paramref name="end"/>,
    /// on from <paramref name="matched"/> letters, and where the word's part in it ends; null when the
    /// word's letters don't go on with the slug. An "'s" past the slug's end is the sentence's, left out:
    /// "the Starlight Initiative's" spells starlightinitiative.
    /// </summary>
    private static (int? Matched, int End) Spell(string text, int at, int end, string slug, int matched)
    {
        for (var i = at; i < end; i++)
        {
            var c = text[i];
            if (!char.IsLetterOrDigit(c))
                continue;
            if (matched == slug.Length && i == end - 1 && c is 's' or 'S' && text[i - 1] is '\'' or '’')
                return (matched, i - 1);
            if (matched == slug.Length || char.ToLowerInvariant(c) != slug[matched])
                return (null, at);
            matched++;
        }

        return (matched, end);
    }

    /// <summary>Where the word from <paramref name="at"/> ends: letters, digits and apostrophes.</summary>
    private static int WordEnd(string text, int at)
    {
        while (at < text.Length && IsWordChar(text[at]))
            at++;
        return at;
    }

    /// <summary>The start of the word after <paramref name="end"/>, or -1 when what lies between ends the run.</summary>
    private static int NextWord(string text, int end)
    {
        while (end < text.Length && text[end] is ' ' or '-' or '.' or '&' or '\'' or '’')
            end++;
        return end < text.Length && char.IsLetterOrDigit(text[end]) ? end : -1;
    }

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c is '\'' or '’';

    /// <summary>Where the ad writes its links, whose words are the link's own, not the ad's.</summary>
    private static List<(int Start, int End)> LinkSpans(string text, IReadOnlyList<WebLink> links)
    {
        var spans = new List<(int, int)>();
        foreach (var link in links)
        {
            for (var found = text.IndexOf(link.Text, StringComparison.Ordinal); found >= 0; found = text.IndexOf(link.Text, found + link.Text.Length, StringComparison.Ordinal))
                spans.Add((found, found + link.Text.Length));
        }

        return spans;
    }

    private static bool InLink(int at, List<(int Start, int End)> spans)
    {
        foreach (var (start, end) in spans)
        {
            if (at < start)
                continue;
            // Stryker disable once Equality : no word starts where a link ends: the character before is the link's, so only a non-ASCII letter can, which spells no slug
            if (at < end)
                return true;
        }

        return false;
    }

    /// <summary>The run trimmed of decoration, or null when too long for a name (<see cref="MaxLength"/>).</summary>
    private static string? Fits(string run)
    {
        var name = run.TrimEnd(' ', '-', '.', '&', '\'', '’');
        return name.Length <= MaxLength ? name : null;
    }

    private static string Letters(string text) =>
        string.Create(text.Count(char.IsLetterOrDigit), text, static (span, source) =>
        {
            var i = 0;
            foreach (var c in source)
            {
                if (char.IsLetterOrDigit(c))
                    span[i++] = char.ToLowerInvariant(c);
            }
        });
}
