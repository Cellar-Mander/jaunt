using Jaunt.Core.Browser;

namespace Jaunt.Core.Listings;

/// <summary>
/// A listing kept between sessions, with the user's marks on it. Only the fields as the source sent
/// them, when it was last seen and the marks are saved; the rest is derived when read.
/// </summary>
public sealed class CachedListing
{
    private string title = "";
    // One reference, so a reader on another thread never pairs one ad's title with another's line
    private AdTitle? adTitle;
    // One reference, so a reader on another thread never pairs one text with another's normalisation
    private Normalisation? normalised;
    private bool favourite;
    private bool visited;
    private bool hidden;

    public required ListingSource Source { get; init; }

    /// <summary>The listing's ID within its source.</summary>
    public required string Id { get; init; }

    /// <summary>
    /// The title, or for FFXIV Venues, Partake and the FFXIV RP Event Calendar the name or title as
    /// sent, which <see cref="ShownTitle"/> reads. A Party Finder ad is titled by
    /// the event or venue at its address that its text names (<see cref="KnownNames"/>), else from its text
    /// (<see cref="ListingDetails.Title"/>), worked out on first read after the text or the cached events or venues change, so
    /// loading the cache doesn't title every ad. An ad with no text, as one known only from its
    /// mark, is titled from what is set, which is the title it was saved with.
    /// </summary>
    public string Title
    {
        get => Source.IsAd() ? Titled().Title : title;
        set => title = value;
    }

    /// <summary>
    /// For a Party Finder ad, the line its title is taken from, whole, as the title may be only the
    /// name the line leads with; otherwise <see cref="Title"/>.
    /// </summary>
    public string TitleLine => Source.IsAd() ? Titled().Line : title;

    private AdTitle Titled()
    {
        var from = Description.Length > 0 ? Description : title;
        var parser = Owner?.Parser;
        var known = Owner?.KnownNames;
        var titled = adTitle;
        // Again once the cache has its parser, as marks are loaded before it
        if (titled is null || !ReferenceEquals(titled.From, from) || !ReferenceEquals(titled.Parser, parser) || !string.Equals(titled.ListedOn, ListedOn, StringComparison.Ordinal))
        {
            // A saved title is already a first line, normalised, perhaps cut or only the name
            var line = Description.Length > 0 ? ListingDetails.FirstLine(Normalised) : title;
            titled = new AdTitle(from, parser, ListedOn, line);
        }
        else if (ReferenceEquals(titled.Known, known) && titled.Seen == (FirstSeen, LastSeen))
        {
            return titled;
        }

        // Only the known names or when it was seen changed, or all of it: what was read from the same text is kept
        titled = Description.Length > 0 ? Named(titled, known) : titled with
        {
            Known = known,
            Seen = (FirstSeen, LastSeen),
            Title = AdNames.Find(titled.Line, null, parser is null ? null : parser.NamesOnlyWorlds) ?? titled.Line,
        };
        adTitle = titled;
        return titled;
    }

    /// <summary>
    /// The ad titled by the event or venue at its address that its text names (<see cref="KnownNames.Find"/>), else
    /// by what is read from the text, which is read only then and once.
    /// </summary>
    private AdTitle Named(AdTitle ad, KnownNames? known)
    {
        var (placed, place) = (ad.Placed, ad.Place);
        var read = ad.Read;
        string? name = null;
        var seen = (First: FirstSeen, Last: LastSeen);
        // One ad the parser fails on is titled by its first line, as one it finds no name in, rather than stopping every reader of its title
        try
        {
            if (known is not null)
            {
                if (!placed)
                {
                    // Set first, so text the parser fails on isn't read again. The cache has names only once it has a parser
                    placed = true;
                    place = ad.Parser!.Parse(Normalised, ad.ListedOn) is [var listedAt, ..] ? AddressKey.Of(listedAt) : null;
                }

                if (place is { } at)
                    name = known.Find(at, Normalised.Text, seen.First ?? seen.Last, seen.Last);
            }

            if (name is null)
                read ??= (Owner?.TitleAd ?? ListingDetails.Title)(Normalised, ad.Parser, ad.ListedOn, DateOnly.FromDateTime(LastSeen.UtcDateTime));
        }
        catch (Exception e)
        {
            Owner?.TextFailed?.Invoke(e);
            read ??= ListingDetails.Shorten(ad.Line);
        }

        return ad with { Known = known, Seen = seen, Placed = placed, Place = place, Read = read, Title = name ?? read! };
    }

    /// <param name="ListedOn">The world it is listed on, as the parser reads an address that names none as on it.</param>
    private sealed record AdTitle(string From, Text.AddressParser? Parser, string? ListedOn, string Line)
    {
        /// <summary>The names the title was last looked for among.</summary>
        public KnownNames? Known { get; init; }

        /// <summary>When the ad was put up and last seen, as the title was last looked for.</summary>
        public (DateTimeOffset? First, DateTimeOffset Last) Seen { get; init; }

        /// <summary>Whether <see cref="Place"/> has been read, as it is once there are names to look for at it.</summary>
        public bool Placed { get; init; }

        /// <summary>The ad's first address, which the browser lists it at; null when it gives none.</summary>
        public AddressKey? Place { get; init; }

        /// <summary>The title read from the text; null while a known name has made reading it unneeded.</summary>
        public string? Read { get; init; }

        // Stryker disable once String : set before the title is ever read
        public string Title { get; init; } = "";
    }

    /// <summary>The title as the windows show and sort it, derived from <see cref="Title"/> for sources that send raw names.</summary>
    public string ShownTitle => Source switch
    {
        ListingSource.FfxivVenues => FfxivVenues.Title(Title),
        ListingSource.Partake => Partake.Title(Title),
        ListingSource.RpEventCalendar => RpEventCalendar.Title(Title),
        _ => Title,
    };

    /// <summary>The ad's text as the source last sent it, glyphs included, for the parsers.</summary>
    public string Description { get; set; } = "";

    /// <summary>
    /// <see cref="Description"/> after <see cref="Text.PartyFinderText.Normalise(string)"/>, worked out on
    /// first read after the text changes, so each parser of an ad reads the same normalisation.
    /// </summary>
    public Text.NormalisedText Normalised
    {
        get
        {
            var description = Description;
            var memo = normalised;
            if (memo is null || !ReferenceEquals(memo.From, description))
            {
                memo = new Normalisation(description, Normalise(description));
                normalised = memo;
            }

            return memo.Text;
        }
    }

    // One text the normaliser fails on is read as sent, with nothing boxed, rather than stopping every reader of it
    private Text.NormalisedText Normalise(string description)
    {
        try
        {
            return (Owner?.NormaliseAd ?? Text.PartyFinderText.Normalise)(description);
        }
        catch (Exception e)
        {
            Owner?.TextFailed?.Invoke(e);
            return new Text.NormalisedText(description, []);
        }
    }

    private sealed record Normalisation(string From, Text.NormalisedText Text);

    /// <summary>The world the source last listed it on, if it says; addresses that name no world use it.</summary>
    public string? ListedOn { get; set; }

    /// <summary>
    /// Who posted a Party Finder ad or shout, as a hash of their name and home world
    /// (<see cref="Blacklist.KeyOf"/>); null when the source doesn't say, and for other sources.
    /// </summary>
    public string? Poster { get; set; }

    /// <summary>
    /// A venue's fields as FFXIV Venues last sent them, which <see cref="FfxivVenues.Show"/> reads;
    /// null for other sources.
    /// </summary>
    public FfxivVenues.Fields? Venue { get; set; }

    /// <summary>
    /// The links as the source wrote them, for sources whose links are checked only when shown
    /// (Partake: <see cref="Partake.Show"/> keeps http and https ones). Empty for other sources.
    /// </summary>
    public IReadOnlyList<string> LinkTexts { get; set; } = [];

    /// <summary>The data centre as the source gives it, for sources that say (Partake).</summary>
    public string? DataCentre { get; set; }

    /// <summary>
    /// The free-text location as the source gives it (Partake, the FFXIV RP Event Calendar), for the
    /// address parser. Null for sources whose addresses are structured or in <see cref="Description"/>.
    /// </summary>
    public string? Location { get; set; }

    /// <summary>When a dated event starts, for sources that list them (Partake).</summary>
    public DateTimeOffset? StartsAt { get; set; }

    /// <summary>When a dated event ends; always after <see cref="StartsAt"/> when both are set.</summary>
    public DateTimeOffset? EndsAt { get; set; }

    /// <summary>The times the source last said it is open, earliest first, for sources that list occurrences.</summary>
    public IReadOnlyList<ListingOpening> Openings { get; set; } = [];

    /// <summary>
    /// The day the source's moderators last checked it, for sources that validate listings (the FFXIV
    /// RP Event Calendar); null if never or for other sources.
    /// </summary>
    public DateOnly? LastValidated { get; set; }

    /// <summary>
    /// The content rating the source gives, as sent (the RP calendar's "Teen" or "Mature", Partake's
    /// "MATURE"); null if none. Kept for filtering and shown in the detail pane (<see cref="ListingTags"/>). For the RP
    /// calendar, <see cref="RpEventCalendar.Show"/> falls back to the name's rating tag.
    /// </summary>
    public string? Rating { get; set; }

    /// <summary>
    /// The tags the source gives, as sent, for sources that keep them outside their own fields
    /// (Partake). Empty for other sources; FFXIV Venues' are in <see cref="Venue"/>.
    /// </summary>
    public IReadOnlyList<string> SourceTags { get; set; } = [];

    /// <summary>
    /// The venue's or event's own description, cleaned when read (<see cref="ListingAbout.Clean"/>), for
    /// sources that give one (FFXIV Venues, Partake, the FFXIV RP Event Calendar); null for ads, whose
    /// text is <see cref="Description"/>, and for listings without one.
    /// </summary>
    public ListingAbout? About { get; set; }

    /// <summary>A Partake event's images' file names on Partake's CDN as sent; empty for other sources.</summary>
    public IReadOnlyList<string> Attachments { get; set; } = [];

    /// <summary>
    /// The addresses of the images a Partake event's description shows, as written, which
    /// <see cref="ListingAbout.Clean"/> leaves out of About; empty for other sources.
    /// </summary>
    public IReadOnlyList<string> DescriptionImages { get; set; } = [];

    /// <summary>When any source last listed it.</summary>
    public DateTimeOffset LastSeen { get; set; }

    /// <summary>
    /// For a Party Finder ad, when it was first seen with its current text, which a closing time on
    /// its own counts from (<see cref="Schedules.ForAd(IReadOnlyList{Text.OpeningTime}, DateTimeOffset, Text.PartyFinderRegion, bool, DateTimeOffset, TimeZoneInfo?, DateTimeOffset?)"/>);
    /// null for other sources.
    /// </summary>
    public DateTimeOffset? FirstSeen { get; set; }

    /// <summary>
    /// A single event rather than a recurring venue or event. One-offs can't reliably be matched to a
    /// later listing, so they expire even when marked.
    /// </summary>
    public bool OneOff { get; set; }

    public bool Favourite
    {
        get => favourite;
        set => SetMark(ref favourite, value);
    }

    public bool Visited
    {
        get => visited;
        set => SetMark(ref visited, value);
    }

    public bool Hidden
    {
        get => hidden;
        set => SetMark(ref hidden, value);
    }

    /// <summary>Favourite, visited and hidden listings are never cleared, and expire only if one-off.</summary>
    public bool IsMarked => Favourite || Visited || Hidden;

    /// <summary>The cache holding it, told when a mark changes so the marks are saved; null while it is in none.</summary>
    internal ListingCache? Owner { get; set; }

    /// <summary>
    /// Whether a source has listed it (or the cache file it was read from had it); false for one known
    /// only from the saved marks, which no source cache file holds.
    /// </summary>
    internal bool Recorded { get; set; }

    private void SetMark(ref bool mark, bool value)
    {
        if (mark == value)
            return;
        mark = value;
        Owner?.MarksChanged();
    }
}
