using Jaunt.Core.Text;

namespace Jaunt.Core.Listings;

/// <summary>What a listing offers, for filtering. A listing usually has several.</summary>
/// <remarks>
/// Saved filters store these by number, so never change a member's value or give a removed
/// member's bit to a new one; renaming is safe.
/// </remarks>
[Flags]
public enum Interests
{
    None = 0,

    /// <summary>Clubs and DJs.</summary>
    Clubs = 1 << 0,

    /// <summary>Bars and taverns.</summary>
    Bars = 1 << 1,

    /// <summary>Cafes and food.</summary>
    Cafes = 1 << 2,

    /// <summary>Live music, open stage, comedy and theatre.</summary>
    LiveShows = 1 << 3,

    /// <summary>Games, contests and giveaways, other than gambling.</summary>
    Games = 1 << 4,

    /// <summary>Betting gil on chance: casino games, deathroll, raffles.</summary>
    Gambling = 1 << 11,

    Roleplay = 1 << 5,

    /// <summary>Spas and baths.</summary>
    Spa = 1 << 6,

    Art = 1 << 7,
    Photography = 1 << 8,
    Tarot = 1 << 9,

    /// <summary>Chill, AFK and open house, including venues open around the clock.</summary>
    Chill = 1 << 10,
}

/// <summary>A listing's interests and whether it counts as not safe for work.</summary>
/// <param name="Described">Those of <paramref name="Interests"/> that only a description gives, not a name, an ad or a source's tag.</param>
public readonly record struct Tagging(Interests Interests, bool Nsfw, Interests Described = Interests.None);

/// <summary>
/// Tags listings with <see cref="Interests"/> from developer-maintained keyword lists and the
/// sources' own tags, and decides whether each counts as NSFW. The rules are in <c>docs/design.md</c>
/// under "Tags and SFW".
/// </summary>
/// <remarks>
/// Text is read in one pass into words, each looked up in a dictionary, plus one substring search
/// per Japanese keyword, so the cost stays linear in the text's length. No regex.
/// </remarks>
public static class ListingTags
{
    // Words and phrases (words separated by single spaces) in lower case, matched as whole words; a
    // word ending in "s" also matches without it. Keywords with Japanese characters are matched as
    // substrings, since Japanese has no spaces between words.
    internal static readonly (string Keyword, Interests Interests)[] Keywords =
    [
        .. Each(Interests.Clubs,
            "nightclub", "dj", "dance", "dancing", "dancer", "rave", "edm", "techno", "house music",
            "twitch tv", "disco", "party", "emo night", "emonight", "クラブ", "ダンス"),
        .. Each(Interests.Bars,
            "bar", "tavern", "pub", "saloon", "lounge", "inn", "drink", "cocktail", "brewery", "speakeasy", "booze",
            "バー", "酒場", "居酒屋", "酒処"),
        .. Each(Interests.Cafes,
            "cafe", "café", "coffee", "tea", "teahouse", "bakery", "restaurant", "food", "dining", "diner",
            "bistro", "dinner", "ramen", "maidcafe", "喫茶", "珈琲", "カフェ", "レストラン", "飲食店", "食べ物"),
        .. Each(Interests.LiveShows,
            "bard", "open stage", "open mic", "live music", "concert", "singer", "singing", "band", "karaoke",
            "performance", "performer", "musician", "rock show", "comedy", "comedian", "stand up", "standup",
            "improv", "theater", "theatre", "ライブ", "演奏"),
        .. Each(Interests.Games,
            "game", "triple triad", "truth or dare", "trivia", "mahjong", "bingo", "tournament", "fightclub",
            "fight club", "fight ring", "fight pit", "fight night", "fight bar", "fight den", "fighting club",
            "fighting ring", "fighting arena", "fighting venue", "sparring ring", "brawl", "brawling", "wrestling",
            "duel", "bloodsport", "deathmatch", "giveaway", "prize", "ビンゴ"),
        .. Each(Interests.Gambling,
            "gamba", "gambling", "gamble", "casino", "blackjack", "black jack", "bj", "deathroll", "drt", "roulette", "poker",
            "holdem", "raffle", "50/50", "カジノ", "ギャンブル"),
        .. Each(Interests.Roleplay,
            "rp", "roleplay", "role play", "rper", "ic", "in character", "ロールプレイ"),
        .. Each(Interests.Spa,
            "spa", "bath", "bathhouse", "onsen", "sauna", "hot spring", "massage", "温泉", "銭湯", "風呂"),
        .. Each(Interests.Art,
            "art", "artist", "gallery", "exhibition", "painting", "drawing", "美術", "ギャラリー"),
        .. Each(Interests.Photography,
            "photo", "photography", "photographer", "photoshoot", "gpose", "screenshot", "撮影", "写真"),
        .. Each(Interests.Tarot,
            "tarot", "fortune", "fortune telling", "card reading", "占い", "タロット"),
        .. Each(Interests.Chill,
            "afk", "24/7", "chill", "chillout", "hangout", "hang out", "open house", "relax", "relaxing", "cozy",
            "cosy", "quiet", "library", "雑談", "読書", "見学", "まったり", "放置"),
    ];

    // "Club" counts as Clubs only when no "club" in the text follows one of these words, which name
    // other kinds of club: "The Wildwood Club ... social club" is a social club. A lone "s" between
    // them is an apostrophe's ("gentleman's club").
    private static readonly HashSet<string> OtherClubKinds = new(StringComparer.Ordinal)
    {
        "social", "host", "hostess", "gentleman", "gentlemen", "gentlemens", "strip", "book", "fight", "fighting",
        "supper", "members", "criminal",
    };

    // Keywords that say little in a description: taverns serve food, cafes serve drinks, streets are quiet and
    // music "dances". "Game" after "in" isn't one either (InterestsOfDescription).
    private static readonly HashSet<string> NotInDescriptions = new(StringComparer.Ordinal)
    {
        "food", "foods", "drink", "drinks", "quiet", "dances",
    };

    // What ends a clause of a description, for the words a negation or "run by" covers
    private static readonly char[] ClauseEnds = ['.', ',', ';', ':', '!', '?', '(', ')', '—', '–', '\n'];

    // The tags FFXIV Venues owners and Partake hosts choose from, matched ignoring case
    internal static readonly Dictionary<string, Interests> SourceTagInterests = new(StringComparer.OrdinalIgnoreCase)
    {
        // FFXIV Venues
        ["Nightclub"] = Interests.Clubs,
        ["Twitch DJ"] = Interests.Clubs,
        ["Sync DJ"] = Interests.Clubs,
        ["Dancers"] = Interests.Clubs,
        ["Bar"] = Interests.Bars,
        ["Drink"] = Interests.Bars,
        ["Tavern"] = Interests.Bars,
        ["Lounge"] = Interests.Bars,
        ["Inn"] = Interests.Bars,
        ["Cafe"] = Interests.Cafes,
        ["Food"] = Interests.Cafes,
        ["Restaurant"] = Interests.Cafes,
        ["Maid cafe"] = Interests.Cafes,
        ["Bards"] = Interests.LiveShows,
        ["Open stage"] = Interests.LiveShows,
        ["Performances"] = Interests.LiveShows,
        ["Shows and Performances"] = Interests.LiveShows,
        ["Gambling"] = Interests.Gambling,
        ["Casino"] = Interests.Gambling,
        ["Deathroll"] = Interests.Gambling,
        ["Blackjack"] = Interests.Gambling,
        ["Roulette"] = Interests.Gambling,
        ["Texas holdem"] = Interests.Gambling,
        ["Bingo"] = Interests.Games,
        ["Triple triad"] = Interests.Games,
        ["Truth or dare"] = Interests.Games,
        ["Giveaways"] = Interests.Games,
        ["Other Games"] = Interests.Games,
        ["Fightclub"] = Interests.Games,
        ["RP Heavy"] = Interests.Roleplay,
        ["IC RP Only"] = Interests.Roleplay,
        ["Bath house"] = Interests.Spa,
        ["Artists"] = Interests.Art,
        ["Photography"] = Interests.Photography,
        ["Tarot"] = Interests.Tarot,
        ["24/7 open house"] = Interests.Chill,
        ["Library"] = Interests.Chill,

        // Partake
        ["Nightlife & Entertainment"] = Interests.Clubs,
        ["Mature Nightlife"] = Interests.Clubs,
        ["Live DJs"] = Interests.Clubs,
        ["Bars & Lounges"] = Interests.Bars,
        ["Cafes & Dining"] = Interests.Cafes,
        ["Cafes, Taverns & Inns"] = Interests.Cafes | Interests.Bars,
        ["Live Performances"] = Interests.LiveShows,
        ["Performance & Shows"] = Interests.LiveShows,
        ["Gambling Available"] = Interests.Gambling,
        ["Casino & Gambling"] = Interests.Gambling,
        ["Includes giveaways"] = Interests.Games,
        ["Tournaments & Competitions"] = Interests.Games,
        ["Casual RP"] = Interests.Roleplay,
        ["Heavy RP"] = Interests.Roleplay,
        ["Fully IC"] = Interests.Roleplay,
        ["Mixed IC/OOC"] = Interests.Roleplay,
        ["Roleplay & Story"] = Interests.Roleplay,
        ["Spa & Relaxation"] = Interests.Spa,
        ["Creative & Showcase"] = Interests.Art,
        ["Photography Services"] = Interests.Photography,
        ["Community & Hangouts"] = Interests.Chill,
    };

    // Single words, and phrases by their first word with the rest of their words
    private static readonly Dictionary<string, Interests> Words = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, List<(string[] Tail, Interests Interests)>> Phrases = new(StringComparer.Ordinal);
    private static readonly List<(string Keyword, Interests Interests)> Substrings = [];

    // Words saying the listing is age-restricted, with the age. Japanese ones are matched as substrings.
    // Words ending "18+" or "21+" count too (EndsWithAge).
    private static readonly Dictionary<string, int> AgeWords = new(StringComparer.Ordinal) { ["+18"] = 18, ["+21"] = 21, ["r18"] = 18 };
    private static readonly string[] AgePhrases = ["r 18", "adults only", "adult only"];
    private static readonly string[] AgeSubstrings = ["18禁", "成人向け"];

    // Words and phrases only adult venues use in the ads they were checked against, as whole words: "court" alone
    // names places ("Fawn Court") and "strips" are food, so neither is here. A word ending "nsfw" counts too.
    private static readonly HashSet<string> AdultWords = new(StringComparer.Ordinal)
    {
        "courts", "courtesan", "courtesans", "escort", "escorts", "lewd", "lingerie", "redlight", "strip",
    };

    private static readonly string[][] AdultPhrases =
        [["red", "light"], ["adult", "venue"], ["adult", "lounge"], ["adult", "entertainment"], ["sub", "dom"]];

    static ListingTags()
    {
        foreach (var (keyword, interests) in Keywords)
        {
            // Stryker disable once Linq : every keyword is either all Japanese or has no Japanese
            if (keyword.Any(IsJapanese))
            {
                Substrings.Add((keyword, interests));
                // Stryker disable once Statement : a Japanese keyword has no spaces, so as a word it matches only a whole run of text, which the substring search already finds
                continue;
            }

            var words = keyword.Split(' ');
            if (words.Length == 1)
            {
                Words[keyword] = Words.GetValueOrDefault(keyword) | interests;
                // Stryker disable once Statement : a one-word keyword added as a phrase has no tail, so it matches exactly where the word does
                continue;
            }

            if (!Phrases.TryGetValue(words[0], out var list))
                Phrases[words[0]] = list = [];
            list.Add((words[1..], interests));
        }
    }

    /// <summary>The interests and SFW or NSFW of one cached listing, from the fields its source sent.</summary>
    public static Tagging Of(CachedListing listing)
    {
        switch (listing.Source)
        {
            case ListingSource.FfxivVenues:
                {
                    var fields = listing.Venue;
                    var interests = FromSourceTags(fields?.Tags) | Read(listing.Title).Interests;
                    return new Tagging(interests, fields?.Sfw == false);
                }

            case ListingSource.Partake:
                {
                    var text = Read(listing.Title);
                    var adult = string.Equals(listing.Rating?.Trim(), "ADULT", StringComparison.OrdinalIgnoreCase);
                    return new Tagging(FromSourceTags(listing.SourceTags) | text.Interests, text.Nsfw ?? adult);
                }

            case ListingSource.RpEventCalendar:
                {
                    var (name, taggedRating) = RpEventCalendar.WithoutRatingTag(listing.Title);
                    var rating = string.IsNullOrWhiteSpace(listing.Rating) ? taggedRating : listing.Rating.Trim();
                    var text = Read(name);
                    var adultsOnly = string.Equals(rating, "Adults Only", StringComparison.OrdinalIgnoreCase);
                    var named = Interests.Roleplay | text.Interests;
                    var described = listing.About is { } about ? InterestsOfDescription(about.Text) & ~named : Interests.None;
                    return new Tagging(named | described, text.Nsfw ?? adultsOnly, described);
                }

            default:
                {
                    var text = Read(listing.Normalised);
                    return new Tagging(text.Interests, text.Nsfw ?? (text.AgeRestricted || text.Adult));
                }
        }
    }

    /// <summary>
    /// The tagging of a listing <see cref="Of"/> fails on, from its source's fields alone: no interests but a
    /// calendar event's roleplay, and NSFW only as the source sends it (a venue not SFW, a Partake event rated
    /// ADULT, a calendar event rated Adults Only); an ad, whose source sends none, as SFW.
    /// </summary>
    internal static Tagging AsSent(CachedListing listing) => new(
        listing.Source == ListingSource.RpEventCalendar ? Interests.Roleplay : Interests.None, listing.Source switch
        {
            ListingSource.FfxivVenues => listing.Venue?.Sfw == false,
            ListingSource.Partake => string.Equals(listing.Rating?.Trim(), "ADULT", StringComparison.OrdinalIgnoreCase),
            ListingSource.RpEventCalendar => string.Equals(listing.Rating?.Trim(), "Adults Only", StringComparison.OrdinalIgnoreCase),
            _ => false,
        });

    /// <summary>
    /// The age or content rating a listing gives, for the detail pane: the rating its source sent
    /// (Partake's "Mature", the RP calendar's "Teen"), else an age restriction in its text ("18+");
    /// null when it gives none. FFXIV Venues has no rating field.
    /// </summary>
    public static string? AgeOf(CachedListing listing)
    {
        switch (listing.Source)
        {
            case ListingSource.FfxivVenues:
                return null;

            case ListingSource.Partake:
                {
                    // Sent in capitals ("MATURE")
                    var rating = listing.Rating?.Trim();
                    return string.IsNullOrEmpty(rating) ? AgeText(Read(listing.Title).MinAge)
                        : string.Concat(rating[..1].ToUpperInvariant(), rating[1..].ToLowerInvariant());
                }

            case ListingSource.RpEventCalendar:
                {
                    var (name, taggedRating) = RpEventCalendar.WithoutRatingTag(listing.Title);
                    var rating = string.IsNullOrWhiteSpace(listing.Rating) ? taggedRating : listing.Rating.Trim();
                    return rating ?? AgeText(Read(name).MinAge);
                }

            default:
                return AgeText(Read(listing.Description).MinAge);
        }
    }

    private static string? AgeText(int minAge) => minAge > 0 ? $"{minAge}+" : null;

    /// <summary>
    /// The tagging of listings shown as one: every member's interests, and NSFW when any member is,
    /// as NSFW always wins over SFW.
    /// </summary>
    public static Tagging Combine(IEnumerable<Tagging> members)
    {
        Interests interests = Interests.None, named = Interests.None;
        var nsfw = false;
        foreach (var tagging in members)
        {
            interests |= tagging.Interests;
            named |= tagging.Interests & ~tagging.Described;
            nsfw |= tagging.Nsfw;
        }

        return new Tagging(interests, nsfw, interests & ~named);
    }

    /// <summary>What a text says.</summary>
    /// <param name="Nsfw">True when it says NSFW, false when it says SFW and not NSFW, null when it says neither.</param>
    /// <param name="MinAge">The age restriction it gives ("18+", "R18", "18禁" are 18; "21+" is 21), the highest if several; 0 if none.</param>
    /// <param name="Adult">Whether it names something adult venues offer ("courts", "strip DRT").</param>
    internal readonly record struct TextSignals(Interests Interests, bool? Nsfw, int MinAge, bool Adult)
    {
        /// <summary>Whether it gives an age restriction.</summary>
        public bool AgeRestricted => MinAge > 0;
    }

    /// <summary>
    /// The interests of an event's description, whose keywords may say what the venue isn't or who runs it.
    /// Left out, besides <see cref="NotInDescriptions"/>: the word after "no" ("no bard to be seen"), and the rest
    /// of the clause after "not a" ("isn't another café with a bard") or "run by" ("Managed by the Miqo'te Bard").
    /// </summary>
    internal static Interests InterestsOfDescription(string description)
    {
        var kept = new List<string>();
        foreach (var clause in PartyFinderText.Normalise(description).Text.Split(ClauseEnds))
        {
            var words = Split(clause);
            for (var i = 0; i < words.Count; i++)
            {
                var before = i > 0 ? words[i - 1].ToLowerInvariant() : null;
                var word = words[i].ToLowerInvariant();
                // The "t" is that of "isn't" or "aren't"
                if ((before is "not" or "t" && word is "a" or "an" or "another")
                    || (before is "managed" or "run" or "ran" or "owned" && word == "by"))
                    break;
                if (before != "no" && !(before == "in" && word == "game") && !NotInDescriptions.Contains(word))
                    kept.Add(words[i]);
            }
        }

        return Read(new NormalisedText(string.Join(' ', kept), [])).Interests;
    }

    /// <summary>Reads a listing's text, Party Finder glyphs included, for keywords and SFW, NSFW, age and adult words.</summary>
    internal static TextSignals Read(string raw) => Read(PartyFinderText.Normalise(raw));

    /// <summary>As <see cref="Read(string)"/>, from text already normalised (<see cref="PartyFinderText.Normalise(string)"/>).</summary>
    internal static TextSignals Read(NormalisedText normalised)
    {
        var text = normalised.Text.ToLowerInvariant();
        var words = Split(text);
        var interests = Interests.None;
        bool sfw = false, nsfw = false, adult = false, club = false, otherClub = false;
        var age = 0;
        for (var i = 0; i < words.Count; i++)
        {
            var word = words[i];
            if (word == "nsfw")
                nsfw = true;
            else if (word == "sfw")
                sfw = true;
            else if (AdultWords.Contains(word) || word.EndsWith("nsfw", StringComparison.Ordinal))
                adult = true;
            if (AgeWords.TryGetValue(word, out var wordAge))
                age = Math.Max(age, wordAge);
            else if (EndsWithAge(word, "21+"))
                age = 21;
            else if (EndsWithAge(word, "18+"))
                age = Math.Max(age, 18);

            if (word is "club" or "clubs")
            {
                var before = i > 0 && words[i - 1] == "s" ? i - 2 : i - 1;
                if (before >= 0 && OtherClubKinds.Contains(words[before]))
                    otherClub = true;
                else
                    club = true;
            }

            interests |= Lookup(word);
            if (Phrases.TryGetValue(word, out var phrases))
            {
                foreach (var (tail, phraseInterests) in phrases)
                {
                    if (Follows(words, i + 1, tail))
                        interests |= phraseInterests;
                }
            }
        }

        if ((club && !otherClub) || HasRunOnDj(normalised.Text))
            interests |= Interests.Clubs;

        // Each of these means 18
        foreach (var phrase in AgePhrases)
        {
            if (HasPhrase(words, phrase.Split(' ')))
                age = Math.Max(age, 18);
        }

        foreach (var phrase in AdultPhrases)
            adult |= HasPhrase(words, phrase);

        foreach (var keyword in AgeSubstrings)
        {
            if (text.Contains(keyword, StringComparison.Ordinal))
                age = Math.Max(age, 18);
        }
        foreach (var (keyword, keywordInterests) in Substrings)
        {
            if (text.Contains(keyword, StringComparison.Ordinal))
                interests |= keywordInterests;
        }

        return new TextSignals(interests, nsfw ? true : sfw ? false : null, age, adult);
    }

    /// <summary>
    /// Whether a word starts with "DJ" or ends with "DJ" or "DJs", told from the rest of the word by a digit or by
    /// its capitals: "DJSeikat", "4DJs" and "SyncDJs" do; "Djinn", "DJINN" and "adjacent" don't. Takes the text as
    /// written, not lower-cased.
    /// </summary>
    /// <remarks>"DJ" in the middle of a word doesn't count: in the captured ads that is a Discord invite's code.</remarks>
    private static bool HasRunOnDj(string text)
    {
        for (var i = 0; (i = text.IndexOf("dj", i, StringComparison.OrdinalIgnoreCase)) >= 0; i += 2)
        {
            var end = i + 2;
            var plural = end < text.Length && text[end] is 's' or 'S' ? end + 1 : end;
            if ((IsWordEdge(text, i) && IsPartEdge(text, end)) || (IsPartEdge(text, i) && IsWordEdge(text, plural)))
                return true;
        }

        return false;
    }

    /// <summary>Whether the text's start or end, or a character that is no letter or digit, is on either side of <paramref name="i"/>.</summary>
    private static bool IsWordEdge(string text, int i) =>
        i == 0 || i == text.Length || !char.IsLetterOrDigit(text[i - 1]) || !char.IsLetterOrDigit(text[i]);

    /// <summary>
    /// Whether a new part of a word starts at <paramref name="i"/>: at the word's edge, beside a digit or a letter
    /// without case (Japanese), or at a capital that follows a small letter or is followed by one ("DJ|Seikat").
    /// </summary>
    private static bool IsPartEdge(string text, int i)
    {
        if (IsWordEdge(text, i) || !HasCase(text[i - 1]) || !HasCase(text[i]))
            return true;
        return char.IsUpper(text[i]) && (char.IsLower(text[i - 1]) || (i + 1 < text.Length && char.IsLower(text[i + 1])));
    }

    private static bool HasCase(char c) => char.IsUpper(c) || char.IsLower(c);

    /// <summary>
    /// Whether a word ends in an age such as "18+" not run on from another digit: "18+", "Plot13/18+" and
    /// "Funk18+" do, "118+" doesn't. Words end after a "+" (<see cref="Split"/>), so "18+ONLY" is "18+".
    /// </summary>
    private static bool EndsWithAge(string word, string age) =>
        word.EndsWith(age, StringComparison.Ordinal) && (word.Length == age.Length || !char.IsAsciiDigit(word[^(age.Length + 1)]));

    /// <summary>The interests of one word, as a whole or without a final "s".</summary>
    private static Interests Lookup(string word)
    {
        if (Words.TryGetValue(word, out var interests))
            return interests;
        // Stryker disable once Equality : for the word "s" the rest is empty, and no keyword is empty
        var hasRest = word.Length > 1;
        if (hasRest && word[^1] == 's' && Words.TryGetValue(word[..^1], out var singular))
            return singular;
        return Interests.None;
    }

    private static Interests FromSourceTags(IEnumerable<string?>? tags)
    {
        var interests = Interests.None;
        foreach (var tag in tags ?? [])
        {
            if (tag is not null && SourceTagInterests.TryGetValue(tag.Trim(), out var tagInterests))
                interests |= tagInterests;
        }

        return interests;
    }

    /// <summary>
    /// The text's words: runs of letters and digits, with "/" between digits ("24/7", "50/50") and "+"
    /// next to one ("18+", "+18", and "18 +" with spaces, but not "18-21+ST") kept, so "bar/club" and
    /// links ("twitch.tv/name") split into words.
    /// </summary>
    internal static List<string> Split(string text)
    {
        var words = new List<string>();
        var start = -1;
        for (var i = 0; i <= text.Length; i++)
        {
            // A "+" inside a word ends it, so "18+NSFW" is "18+" and "nsfw"
            if (start >= 0 && i - 1 > start && text[i - 1] == '+')
            {
                words.Add(text[start..i]);
                start = -1;
            }

            if (i < text.Length && InWord(text, i))
            {
                if (start < 0)
                    start = i;
                continue;
            }

            if (start >= 0)
            {
                words.Add(text[start..i]);
                start = -1;
            }
            else if (i < text.Length && text[i] == '+' && SpacedPlus(text, i, words))
            {
                // "18 +": the plus goes with the age before it
                words[^1] += "+";
            }
        }

        return words;
    }

    /// <summary>
    /// Whether the "+" at <paramref name="i"/> follows the last word, all digits, after only spaces, and
    /// no number follows it: "Dec 18 + 19" adds two dates.
    /// </summary>
    /// <remarks>Without spaces the character before is no digit either, or the "+" would be part of a word.</remarks>
    private static bool SpacedPlus(string text, int i, List<string> words)
    {
        var before = text.AsSpan(0, i).TrimEnd(' ');
        var after = text.AsSpan(i + 1).TrimStart(' ');
        return before.Length > 0 && char.IsAsciiDigit(before[^1]) && words[^1].All(char.IsAsciiDigit)
            && !(after.Length > 0 && char.IsAsciiDigit(after[0]));
    }

    private static bool InWord(string text, int i)
    {
        var c = text[i];
        if (char.IsLetterOrDigit(c))
            return true;
        var before = i > 0 && char.IsAsciiDigit(text[i - 1]);
        var after = i + 1 < text.Length && char.IsAsciiDigit(text[i + 1]);
        return c switch
        {
            '/' => before && after,
            '+' => (before || after) && !EndsTimeRange(text, i),
            _ => false,
        };
    }

    /// <summary>
    /// Whether the "+" at <paramref name="i"/> ends opening hours in server time ("18-21+ST"), so the number
    /// before it is no age. Both the range and the "ST" are needed: "P13-18+" is a plot and an age.
    /// </summary>
    private static bool EndsTimeRange(string text, int i) =>
        i >= 4 && text[i - 3] == '-' && char.IsAsciiDigit(text[i - 4])
        && text.AsSpan(i + 1).StartsWith("st", StringComparison.Ordinal)
        && (i + 3 == text.Length || !char.IsLetterOrDigit(text[i + 3]));

    private static bool Follows(List<string> words, int start, string[] rest)
    {
        if (start + rest.Length > words.Count)
            return false;
        for (var j = 0; j < rest.Length; j++)
        {
            if (!Matches(words[start + j], rest[j]))
                return false;
        }

        return true;
    }

    // A phrase's words may end in an extra "s" too ("hot springs", "card readings")
    private static bool Matches(string word, string keyword) =>
        word == keyword || (word.Length == keyword.Length + 1 && word[^1] == 's' && word.StartsWith(keyword, StringComparison.Ordinal));

    private static bool HasPhrase(List<string> words, string[] phrase)
    {
        for (var i = 0; i < words.Count; i++)
        {
            if (words[i] == phrase[0] && Follows(words, i + 1, phrase[1..]))
                return true;
        }

        return false;
    }

    // Stryker disable once Equality : U+3040 is unassigned, so no keyword contains it
    private static bool IsJapanese(char c) => c >= '\u3040';

    private static IEnumerable<(string, Interests)> Each(Interests interests, params string[] keywords) =>
        keywords.Select(k => (k, interests));
}
