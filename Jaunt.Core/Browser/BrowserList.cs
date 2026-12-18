using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Jaunt.Core.Display;
using Jaunt.Core.Listings;
using Jaunt.Core.Text;

namespace Jaunt.Core.Browser;

/// <summary>
/// One entry as the browser shows it: its title, addresses and links, world, schedule, what is
/// shown of a Partake or RP calendar event, and an ad's text or a description for About, with
/// <see cref="AboutCut"/> when the description was cut short. A merged entry's
/// <see cref="Listing"/> is the member whose title it shows, and <see cref="Members"/> lists them all.
/// </summary>
public sealed record BrowserRow(
    CachedListing Listing,
    string Title,
    ListingDetails Details,
    string? World,
    ListingSchedule Schedule,
    string? About,
    Partake.Shown? Event = null,
    RpEventCalendar.Shown? CalendarEvent = null,
    bool AboutCut = false)
{
    public (ListingSource, string) Key => (Listing.Source, Listing.Id);

    /// <summary>The rows of the listings shown as this entry, title first; set when the list is rebuilt.</summary>
    public IReadOnlyList<BrowserRow> Members { get; init; } = [];

    /// <summary>The openings listed, earliest first; set when the list is rebuilt.</summary>
    public IReadOnlyList<Occurrence> Listed { get; init; } = [];

    /// <summary>
    /// The title of each opening in <see cref="Listed"/>, for a venue merged with other listings, as a listed
    /// event gives its openings their own; empty when all have <see cref="Title"/>, which is the first opening's.
    /// </summary>
    public IReadOnlyList<string> OpeningTitles { get; init; } = [];

    /// <summary>The title of the opening at <paramref name="index"/> in <see cref="Listed"/>.</summary>
    public string TitleOf(int index) => OpeningTitles.Count > 0 ? OpeningTitles[index] : Title;

    /// <summary>The entry as its marks see it; set when the list is rebuilt.</summary>
    // Stryker disable once String : every listed row's marks are set when the list is rebuilt, so this default is never read
    public MarkEntry Marks { get; init; } = new([], [], "", "", []);

    /// <summary>The place whose marks the entry carries, or null; set when the list is rebuilt and when a button marks one.</summary>
    public PlaceMark? Place { get; set; }

    /// <summary>
    /// For an ad titled by only the name its first line leads with, or by that line cut short, the
    /// line whole, for the title's tooltip; null when the title is the whole line or not an ad's.
    /// </summary>
    public string? TitleLine { get; init; }

    /// <summary>Its members' interests and NSFW combined; set when the list is rebuilt.</summary>
    public Tagging Tagging { get; init; }

    /// <summary>What search looks in: its titles as shown, About and interest labels, <see cref="SearchQuery.Fold"/>ed; set when the list is rebuilt.</summary>
    public IReadOnlyList<string> SearchFields { get; init; } = [];
}

/// <summary>
/// What the detail pane shows of <see cref="BrowserRow"/> that takes formatting or a search to work out:
/// the status line of its first opening, its first <see cref="BrowserList.MaxAddresses"/> addresses and places as Location
/// shows them, whether its free-text location named a place, the Lifestream request for the first, which link Open page and the footer's Discord take (or -1),
/// its sources, its age or rating with SFW or NSFW ("18+ · SFW"), its interests' labels,
/// what Copy link copies, the Party Finder ad the footer's Party Finder opens, if it can, and the
/// opening Add to calendar adds with its start as the tooltip shows it, if any; and whether the first
/// address is in a region the character can't travel to (<see cref="RegionFilter.CanTravel"/>).
/// </summary>
#pragma warning disable CA1819 // Arrays, as the detail pane indexes them every frame and an interface's indexer is a slower call
public sealed record DetailView(
    BrowserRow Row, string? Status, bool Open, AddressLine[] Addresses, bool LocationPlaced, TravelRequest? Travel, int Page, int Discord,
    ListingSource[] Sources, string Rating, string[] Tags, CopyLink Copy, ulong? PartyFinderAd,
    CalendarEvent? Calendar, string CalendarWhen, bool OutOfReach);
#pragma warning restore CA1819

/// <summary>
/// An address or place outside housing as Location shows it: the text shown, the text Copy copies
/// (what Lifestream reads), whether the world is the one the ad is listed on, and the housing address
/// or place Map opens the map at, if any.
/// </summary>
public sealed record AddressLine(string Shown, string Copied, bool ListedWorld, HousingAddress? Address, GamePlace? Place = null);

/// <summary>
/// The listing browser's list: which cached listings list, at which openings (<see cref="Schedules.Listed"/>),
/// in the region picked (<see cref="RegionFilter"/>), merged where they are one place or ad (<see cref="Duplicates"/>),
/// and which of those the search and filters let through, grouped by day. Parses ad text, locations and
/// venue and event fields once per change, and works the list out again only when it is out of date
/// (<see cref="Stale"/>). Use from one thread.
/// </summary>
public sealed class BrowserList
{
    /// <summary>The most addresses and places Location lists for one entry, addresses first.</summary>
    public const int MaxAddresses = 6;

    private readonly ListingCache cache;
    private readonly Gazetteer gazetteer;
    private readonly AddressParser parser;
    private readonly GamePlaces places;
    private readonly ConfigurationBase configuration;
    private readonly RegionFilter regions;
    private readonly Func<IReadOnlySet<string>> blacklist;
    private readonly Action saveCache;
    private readonly Action saveConfiguration;
    private readonly Func<string, string> fold;
    private readonly Action<Exception?> parseFailed;
    private readonly TimeZoneInfo zone;

    /// <summary>Reads an ad's opening times (<see cref="Schedules.ParseAd(NormalisedText, DateTimeOffset)"/>); tests swap it for one that throws.</summary>
    internal Func<NormalisedText, DateTimeOffset, IReadOnlyList<OpeningTime>> ParseTimes { get; init; } = Schedules.ParseAd;

    /// <summary>Reads an ad's addresses and links (<see cref="ListingDetails.Parse(AddressParser, NormalisedText, string?)"/>); tests swap it for one that throws.</summary>
    internal Func<AddressParser, NormalisedText, string?, ListingDetails> ParseDetails { get; init; } = ListingDetails.Parse;

    /// <summary>Reads what the list shows for a calendar event, its location included (<see cref="RpEventCalendar.Show(CachedListing, AddressParser, Forwarders?)"/>); tests swap it for one that throws.</summary>
    internal Func<CachedListing, AddressParser, Forwarders?, RpEventCalendar.Shown> ShowEvent { get; init; } = RpEventCalendar.Show;

    /// <summary>Reads what the list shows for a venue, its address included (<see cref="FfxivVenues.Show(CachedListing, Gazetteer)"/>); tests swap it for one that throws.</summary>
    internal Func<CachedListing, Gazetteer, FfxivVenues.Shown> ShowVenue { get; init; } = FfxivVenues.Show;

    /// <summary>Places an ad's times (<see cref="Schedules.ForAd(IReadOnlyList{OpeningTime}, DateTimeOffset, PartyFinderRegion, bool, DateTimeOffset, TimeZoneInfo?, DateTimeOffset?)"/>); tests swap it for one that throws.</summary>
    internal Func<IReadOnlyList<OpeningTime>, DateTimeOffset, PartyFinderRegion, bool, DateTimeOffset, TimeZoneInfo?, DateTimeOffset?, ListingSchedule> ScheduleAd { get; init; } = Schedules.ForAd;

    /// <summary>Reads a listing's interests and NSFW (<see cref="ListingTags.Of(CachedListing)"/>); tests swap it for one that throws.</summary>
    internal Func<CachedListing, Tagging> TagListing { get; init; } = ListingTags.Of;

    /// <summary>Reads the zone an ad's unzoned times are in at a venue's or event's address (<see cref="Duplicates.UnstatedZone"/>); tests swap it for one that throws.</summary>
    internal Func<IReadOnlyList<OpeningTime>, DateTimeOffset, TimeZoneInfo?, IReadOnlyCollection<DateTimeOffset>, TimeZoneInfo?> UnstatedZone { get; init; } = Duplicates.UnstatedZone;

    /// <summary>Reads the places outside housing an ad names (<see cref="GamePlaces.InAd"/>); tests swap it for one that throws.</summary>
    internal Func<GamePlaces, string, string?, IReadOnlyList<GamePlace>> PlacesInAd { get; init; } = static (places, text, listedOn) => places.InAd(text, listedOn);

    // Parsed once per ad text or event location and world, and derived once per venue's fields, so
    // drawing doesn't re-parse every frame
    private readonly Dictionary<(ListingSource, string), (string Text, string? ListedOn, ListingDetails Details)> parsed = [];
    private readonly Dictionary<(ListingSource, string), (string Text, DateOnly Seen, IReadOnlyList<OpeningTime> Times)> adTimes = [];
    private readonly Dictionary<string, (string Name, FfxivVenues.Fields? Fields, FfxivVenues.Shown Shown)> shownVenues = [];
    private readonly Dictionary<string, (CalendarFields Fields, RpEventCalendar.Shown Shown)> shownEvents = [];
    private readonly Dictionary<(ListingSource, string), (TaggedFields Fields, Tagging Tagging)> taggings = [];
    // The ads parsed off the caller's thread for the first list, as parsing a full cache in one frame
    // stalls the game (AdParses)
    private Task? firstParse;
    private volatile IReadOnlyList<AdParses.Parse>? firstParses;
    // Then each listing's row, worked out a few milliseconds at a time to warm the memos, and how many have been
    private List<CachedListing>? warming;
    private int warmingAt;
    // The region being warmed, and those that are: the one listed and the one the player is in, if any.
    // Others go cold, as fetches add listings there that nothing parses until it is picked
    private TravelRegion? warmingFor;
    private readonly HashSet<TravelRegion> warm = [];
    private TravelRegion? visiting;
    // Ads put up in another region that a warm region's rebuild met unparsed, parsed off the caller's thread,
    // as one fetch brings every region's; and those whose parse came back, by their text, which the next
    // rebuild parses as usual if the parse left them out
    private Task? foreignParse;
    private volatile IReadOnlyList<AdParses.Parse>? foreignParses;
    private IReadOnlyList<AdParses.Ad> foreignBatch = [];
    private readonly Dictionary<(ListingSource, string), string> foreignTried = [];
    // Ads that list nothing, until when they go on doing so, by the fields that would change were they
    // seen again; for the cooldown in quietFor. An ad's region is its world's, so it never changes. Most cached ads are such, so a rebuild passes them by
    private readonly Dictionary<(ListingSource, string), (string Text, DateTimeOffset LastSeen, DateTimeOffset? FirstSeen, DateTimeOffset Until)> quietAds = [];
    private int? quietFor;

    // Every entry listed before the filters, hidden ones too, and the keys of their listings
    private readonly RegionEntries shown = new();
    // The same for the region the player is in while another is listed, for CheckVisits
    private readonly RegionEntries visited = new();
    // The search box's text last parsed, and what it parsed to
    private string? searchParsed;
    private SearchQuery query = SearchQuery.Empty;

    // Each listed row by its listing, for the detail pane; a listing listed twice (open now and next) is one row
    private readonly Dictionary<(ListingSource, string), BrowserRow> rowsByKey = [];
    // While the list is worked out, the soonest time the clock changes it
    private DateTimeOffset nextChange;

    /// <summary>
    /// A region's entries before the filters, and what they were worked out from: they are again when the
    /// clock reaches <see cref="NextRebuild"/> (<see cref="ListChanges"/>), MinValue to force it, or when
    /// the cache, the region, the blacklist or a setting they read changes.
    /// </summary>
    private sealed class RegionEntries
    {
        public List<BrowserRow> Rows { get; } = [];

        public DateTimeOffset NextRebuild { get; set; }

        public int Changes { get; set; }

        public TravelRegion? Region { get; set; }

        public IReadOnlySet<string>? Blacklist { get; set; }

        public (int CooldownMinutes, TimeFormat Time, DateFormat Date) Settings { get; set; }

        /// <summary>The listings left out of this build for a throw, and of the one before, so a listing failing build after build is told of once.</summary>
        public HashSet<(ListingSource, string)> Failing { get; set; } = [];

        public HashSet<(ListingSource, string)> FailedBefore { get; set; } = [];
    }

    /// <summary>
    /// The fields <see cref="ListingTags.Of"/> reads. Recording a fetch assigns new objects, so a
    /// reference check finds every change; it reads an ad's text, not its title.
    /// </summary>
    private readonly record struct TaggedFields(string Title, string Description, FfxivVenues.Fields? Venue, string? Rating, IReadOnlyList<string> SourceTags, ListingAbout? About)
    {
        public static TaggedFields Of(CachedListing listing) =>
            new(
                // Stryker disable once Conditional,String : an ad is tagged from its text, which Description already compares
                listing.Source.IsAd() ? "" : listing.Title,
                listing.Description, listing.Venue, listing.Rating, listing.SourceTags, listing.About);

        public bool Same(TaggedFields other) =>
            ReferenceEquals(Title, other.Title) && ReferenceEquals(Description, other.Description) && ReferenceEquals(Venue, other.Venue)
            && ReferenceEquals(Rating, other.Rating) && ReferenceEquals(SourceTags, other.SourceTags) && ReferenceEquals(About, other.About);
    }

    /// <summary>
    /// A calendar event's fields that <see cref="RpEventCalendar.Show"/> reads. Recording a fetch assigns
    /// new objects, so a reference check finds every change. Where its forwarder links lead is checked
    /// apart, by its own codes (<see cref="Forwarders.LeadSomewhere"/>), so a site found for one event
    /// doesn't show every other again.
    /// </summary>
    private readonly record struct CalendarFields(
        string Title, string? Location, string? ListedOn, string? Rating, IReadOnlyList<string> LinkTexts, ListingAbout? About)
    {
        public static CalendarFields Of(CachedListing listing) =>
            new(listing.Title, listing.Location, listing.ListedOn, listing.Rating, listing.LinkTexts, listing.About);

        public bool Same(CalendarFields other) =>
            ReferenceEquals(Title, other.Title) && ReferenceEquals(Location, other.Location) && ReferenceEquals(ListedOn, other.ListedOn)
            && ReferenceEquals(Rating, other.Rating) && ReferenceEquals(LinkTexts, other.LinkTexts);
    }

    /// <param name="cache">The listings to list; marks matched to places are saved through <paramref name="saveCache"/>.</param>
    /// <param name="gazetteer">Worlds, for the address parser and to correct venues' and events' worlds when shown.</param>
    /// <param name="places">The zones outside housing that ads and locations name, for Location.</param>
    /// <param name="configuration">The settings and filters the list reads, and the selection it forgets once unlisted.</param>
    /// <param name="regions">The region to list, and the character's own, for which addresses it can travel to.</param>
    /// <param name="blacklist">
    /// The players blacklisted (<see cref="Blacklist.Players"/>), whose ads and shouts are neither listed nor
    /// merged; another object once they change.
    /// </param>
    /// <param name="saveCache">Saves the listing cache, after a mark changes.</param>
    /// <param name="saveConfiguration">Saves the settings, after the selection is forgotten.</param>
    /// <param name="fold">Third-party text as the font can draw it, for titles, About and search.</param>
    /// <param name="parseFailed">
    /// Told why the first list's ads couldn't be parsed ahead, as they then are as the list is worked out, or
    /// why one listing's text, times, tags, event or venue address couldn't be read, once per text, as it is then listed
    /// with no times or no addresses, tagged by its source's rating alone, an event as sent and a venue not at all.
    /// </param>
    /// <param name="zone">The zone days and day headings are in.</param>
    public BrowserList(
        ListingCache cache, Gazetteer gazetteer, GamePlaces places, ConfigurationBase configuration, RegionFilter regions,
        Func<IReadOnlySet<string>> blacklist, Action saveCache, Action saveConfiguration, Func<string, string> fold, Action<Exception?> parseFailed, TimeZoneInfo zone)
    {
        this.cache = cache;
        this.gazetteer = gazetteer;
        parser = new AddressParser(gazetteer);
        this.places = places;
        this.configuration = configuration;
        this.regions = regions;
        this.blacklist = blacklist;
        this.saveCache = saveCache;
        this.saveConfiguration = saveConfiguration;
        this.fold = fold;
        this.parseFailed = parseFailed;
        this.zone = zone;
    }

    /// <summary>The listed entries the search and filters let through, by day, as last worked out.</summary>
    public IReadOnlyList<DayGroup<BrowserRow>> Groups { get; private set; } = [];

    /// <summary>Entries listed, each once however many of its openings are listed.</summary>
    public int ListingCount { get; private set; }

    /// <summary>Entries listed before the filters, hidden ones too.</summary>
    public int UnfilteredCount => shown.Rows.Count;

    /// <summary>Whether no character was logged in when the list was last worked out.</summary>
    public bool LoggedOut { get; private set; }

    /// <summary>Whether the last rebuild (<see cref="Refresh"/>) listed another region than the one before it, or none, so the list was replaced whole.</summary>
    public bool ListedAnotherRegion { get; private set; }

    /// <summary>Whether a region's list has been worked out since a character last logged in, so there is one to show while another is warmed.</summary>
    public bool Built => shown.Region is not null;

    /// <summary>
    /// Whether the list can be worked out without a long frame (<see cref="WarmStep"/>): its region's
    /// memos are warm, and those of the region the player is in, or no character is logged in.
    /// </summary>
    public bool Warmed => Cold() is null;

    /// <summary>The next region to warm, if any.</summary>
    private TravelRegion? Cold()
    {
        if (regions.Current is not { } current)
            return null;
        if (!warm.Contains(current))
            return current;
        return visiting is { } there && !warm.Contains(there) ? there : null;
    }

    /// <summary>The listing last selected in the browser, or null.</summary>
    public (ListingSource, string)? SelectedKey =>
        configuration.SelectedSource is { } source && configuration.SelectedId is { } id ? (source, id) : null;

    /// <summary>The entry the filters let through that shows the listing, if any.</summary>
    public bool TryGetRow((ListingSource, string) key, [MaybeNullWhen(false)] out BrowserRow row) => rowsByKey.TryGetValue(key, out row);

    /// <summary>Whether the listing is shown by an entry the filters let through.</summary>
    public bool Lists((ListingSource, string) key) => rowsByKey.ContainsKey(key);

    /// <summary>Forgets the selection.</summary>
    public void ClearSelection()
    {
        configuration.SelectedSource = null;
        configuration.SelectedId = null;
        saveConfiguration();
    }

    /// <summary>Makes the next <see cref="Refresh"/> work the list out again, as after a mark changes.</summary>
    public void Invalidate() => shown.NextRebuild = DateTimeOffset.MinValue;

    /// <summary>
    /// Whether the list must be worked out again: the clock reached a time it could change at, or the
    /// cache, the region, the blacklist, or a setting it reads changed since it was.
    /// </summary>
    public bool Stale(DateTimeOffset now) => Stale(shown, regions.Current, now);

    private bool Stale(RegionEntries entries, TravelRegion? travel, DateTimeOffset now) =>
        now >= entries.NextRebuild
        || cache.Changes != entries.Changes
        || !ReferenceEquals(travel, entries.Region)
        || !ReferenceEquals(blacklist(), entries.Blacklist)
        || entries.Settings != (configuration.RefreshCooldownMinutes, configuration.TimeFormat, configuration.DateFormat);

    /// <summary>Works the list out again if it is out of date (<see cref="Stale"/>); returns whether it did.</summary>
    public bool Refresh(DateTimeOffset now)
    {
        if (!ForeignParsed() && !Stale(now))
            return false;
        Rebuild(now);
        return true;
    }

    /// <summary>
    /// Works out the region's listed rows and groups them by day. Forgets the selection when its listing
    /// is no longer listed, whatever the filters, unless that is for being in another region.
    /// </summary>
    private void Rebuild(DateTimeOffset now)
    {
        var travel = regions.Current;
        LoggedOut = travel is null;
        ListedAnotherRegion = !ReferenceEquals(travel, shown.Region);
        Build(shown, travel, now);
        if (travel is null)
        {
            rowsByKey.Clear();
            ListingCount = 0;
            Groups = [];
            return;
        }

        // A listing the filters leave out stays selected, so it shows again once they let it through
        if (SelectedKey is { } selected && !shown.Rows.Any(row => row.Members.Any(m => m.Key == selected)) && !InAnotherRegion(selected, travel))
            ClearSelection();

        ApplyFilters(now);
        // Stryker disable once Statement : forgetting only frees memory, as each memo is checked against its listing's fields before use
        Forget();
        // Stryker disable once Statement : a region left warm only has its new listings parsed as it is listed
        warm.RemoveWhere(r => !ReferenceEquals(r, travel) && !ReferenceEquals(r, visiting));
    }

    /// <summary>Whether the cache holds the listing in a region other than <paramref name="travel"/>, where it would list if picked.</summary>
    private bool InAnotherRegion((ListingSource Source, string Id) key, TravelRegion travel) =>
        cache.Find(key.Source, key.Id) is { } listing && !Includes(travel, listing) && regions.Regions.Any(r => Includes(r.Region, listing));

    /// <summary>
    /// Whether the region lists the listing: a venue by its world as shown, as that corrects misspellings,
    /// and an ad by its first address's world (<see cref="AdWorld"/>).
    /// </summary>
    private bool Includes(TravelRegion travel, CachedListing listing) =>
        listing.Source == ListingSource.FfxivVenues ? travel.Includes(ShownVenue(listing))
        : listing.Source.IsAd() ? travel.IncludesWorld(AdWorld(listing, Parsed(listing, listing.Description, listing.ListedOn)))
        : travel.Includes(listing);

    /// <summary>
    /// Whether a listing's region is told by its address, read as its row is worked out (<see cref="RowFor"/>),
    /// rather than by the world it is listed on: a venue's, and an ad's, as ads are put up on any world in reach.
    /// </summary>
    private static bool InRegionByAddress(ListingSource source) => source == ListingSource.FfxivVenues || source.IsAd();

    /// <summary>The world of an ad's first address, the one its row shows, or null when it has none.</summary>
    // Stryker disable once NullCoalescing : the parser gives an address the ad's world when its text names none
    private static string? AdWorld(CachedListing listing, ListingDetails details) =>
        details.Addresses.Count > 0 ? details.Addresses[0].World ?? listing.ListedOn : null;

    /// <summary>
    /// Works out a region's entries, parsing only ad text, locations and venue and event fields that
    /// changed, and when the clock next changes them (<see cref="ListChanges"/>). An xivpf ad the game has
    /// also sent shows once, as the in-game copy.
    /// </summary>
    private void Build(RegionEntries entries, TravelRegion? travel, DateTimeOffset now)
    {
        entries.Rows.Clear();
        (entries.FailedBefore, entries.Failing) = (entries.Failing, entries.FailedBefore);
        entries.Failing.Clear();
        entries.Region = travel;
        var blacklisted = blacklist();
        entries.Blacklist = blacklisted;
        entries.Settings = (configuration.RefreshCooldownMinutes, configuration.TimeFormat, configuration.DateFormat);
        if (travel is null)
        {
            entries.NextRebuild = DateTimeOffset.MaxValue;
            entries.Changes = cache.Changes;
            return;
        }

        nextChange = ListChanges.NextDay(now, zone);

        var adRegion = AdRegion(travel);
        QuietFor(configuration.RefreshCooldownMinutes);
        var rows = new List<(BrowserRow Row, AddressKey? Address)>();
        var foreign = new List<AdParses.Ad>();
        var replaced = PartyFinderAds.Replaced(cache.Listings, configuration.RefreshCooldownMinutes);
        foreach (var listing in cache.Listings)
        {
            if (replaced.Contains(listing))
                continue;

            // A venue's world is checked once it is shown, as that corrects misspellings, and an ad's once
            // its address is read. Hidden listings and places are merged too, so hiding a venue also hides
            // the ads listed as it
            if (!InRegionByAddress(listing.Source) && !travel.Includes(listing))
                continue;

            if (listing.Poster is { } poster && blacklisted.Contains(poster))
                continue;

            if (warm.Contains(travel) && listing.Source.IsAd() && !travel.Includes(listing) && !ReadAhead(listing, now)
                && !Xivpf.ShownInGame(cache, listing) && !Xivpf.ShownFromXivpf(cache, listing))
            {
                foreign.Add(AdParses.Ad.Of(listing));
                continue;
            }

            // A backstop behind the finer guards in the reads: a listing whose row throws is left out rather than stopping the list
            try
            {
                if (RowFor(listing, travel, adRegion, now) is { } row)
                    rows.Add((row, row.Details.Addresses.Count > 0 ? AddressKey.Of(row.Details.Addresses[0]) : null));
            }
            catch (Exception e)
            {
                Failed(entries, listing, e);
            }
        }

        if (foreign.Count > 0 && foreignParse is null)
        {
            var cooldown = configuration.RefreshCooldownMinutes;
            foreignBatch = foreign;
            foreignParse = Task.Run(() => foreignParses = AdParses.Run(foreign, parser, adRegion, cooldown, now, ParseTimes, ParseDetails));
        }

        var candidates = new List<MergeCandidate<BrowserRow>>(rows.Count);
        var (venueZones, starts) = AddressZones(rows);
        foreach (var (unzoned, address) in rows)
        {
            try
            {
                var row = WithAddressZone(unzoned, address, venueZones, starts, adRegion, now);
                ChangesAt(ListChanges.Next(row.Schedule, now), now);
                var listed = Schedules.Listed(row.Schedule, now);
                if (listed.Count > 0)
                    candidates.Add(new MergeCandidate<BrowserRow>(row, address, row.Schedule, listed, row.Listing.Source.IsAd() ? row.Listing.Description : null));
            }
            catch (Exception e)
            {
                Failed(entries, unzoned.Listing, e);
            }
        }

        var merged = new List<BrowserRow>(candidates.Count);
        foreach (var group in Duplicates.Merge(candidates, now))
        {
            // An entry whose filters' or marks' fields throw is left out, as one listing's row would be
            try
            {
                merged.Add(Entry(group, now));
            }
            catch (Exception e)
            {
                Failed(entries, group.Members[0].Listing, e);
            }
        }

        var matched = PlaceMarks.Match(cache, [.. merged.Select(m => m.Marks)], travel);
        if (cache.MarksUnsaved)
            saveCache();
        for (var i = 0; i < merged.Count; i++)
        {
            var row = merged[i];
            row.Place = matched[i];
            entries.Rows.Add(row);
        }

        entries.NextRebuild = nextChange;
        // Counted last, so marks matched above don't make the list out of date
        entries.Changes = cache.Changes;
    }

    /// <summary>Tells of a listing left out of the build for a throw, unless it was left out of the build before too, or already is of this one.</summary>
    private void Failed(RegionEntries entries, CachedListing listing, Exception e)
    {
        var key = (listing.Source, listing.Id);
        if (entries.Failing.Add(key) && !entries.FailedBefore.Contains(key))
            parseFailed(e);
    }

    /// <summary>The region whose default zone reads the times of ads seen from <paramref name="travel"/>.</summary>
    public static PartyFinderRegion AdRegion(TravelRegion travel) =>
        RegionFilter.KindOf(travel) ?? PartyFinderRegion.Europe;

    /// <summary>
    /// One step of making a region's first list cheap to work out: true once the ads <see cref="Refresh"/> would
    /// read are parsed on another thread (<see cref="AdParses"/>) and every listing's row has been worked out
    /// once, about <paramref name="milliseconds"/> a call, so the memos it fills are warm; or while no
    /// character is logged in, as the list is then empty. The parse reads copies of the ads' fields; an ad
    /// whose text, world or times seen have changed since misses the memos and is parsed again as usual.
    /// </summary>
    public bool WarmStep(DateTimeOffset now, int milliseconds)
    {
        // With no character logged in the list is empty
        if (Cold() is not { } travel)
            return true;

        if (!ReferenceEquals(travel, warmingFor))
            (warmingFor, warming, firstParse, warmingAt) = (travel, null, null, 0);

        var adRegion = AdRegion(travel);
        var cooldown = configuration.RefreshCooldownMinutes;
        // Stryker disable once Statement : a rebuild forgets quiet ads worked out for another cooldown itself
        QuietFor(cooldown);
        if (warming is null)
        {
            if (firstParse is null)
            {
                var ads = new List<AdParses.Ad>();
                // Stryker disable once Block,Logical,Boolean,Statement : which ads are parsed ahead only warms memos; the list parses any it misses
                foreach (var listing in cache.Listings)
                {
                    if (listing.Source.IsAd() && !adTimes.ContainsKey((listing.Source, listing.Id))
                        && !Xivpf.ShownInGame(cache, listing) && !Xivpf.ShownFromXivpf(cache, listing))
                        ads.Add(AdParses.Ad.Of(listing));
                }

                firstParse = Task.Run(() => firstParses = AdParses.Run(ads, parser, adRegion, cooldown, now, ParseTimes, ParseDetails));
                return false;
            }

            if (!firstParse.IsCompleted)
                return false;

            // Stryker disable once Statement : remembering the parse only warms memos, and a failure is only logged
            if (firstParses is { } parses)
                Remember(parses);
            else
                parseFailed(firstParse.Exception?.GetBaseException());
            firstParses = null;
            warming = [.. cache.Listings];
            return false;
        }

        // Rows only fill the memos here; the list is worked out once all are warm
        // Stryker disable once Arithmetic : the budget only spreads warming over calls
        var stop = Stopwatch.GetTimestamp() + (Stopwatch.Frequency * milliseconds / 1000);
        // Stryker disable once Equality : stopping a tick later or sooner only moves where warming pauses
        while (warmingAt < warming.Count && Stopwatch.GetTimestamp() < stop)
        {
            var listing = warming[warmingAt++];
            // Stryker disable once Logical,Boolean,Equality,Statement,Block : rows here only warm memos; the list works each out again, and tells of a throw
            try
            {
                if ((InRegionByAddress(listing.Source) || travel.Includes(listing)) && RowFor(listing, travel, adRegion, now) is not null)
                    TaggingOf(listing);
            }
            catch (Exception)
            {
                // The list tells of it when it leaves the listing out
            }
        }

        if (warmingAt < warming.Count)
            return false;
        (warmingFor, warming) = (null, null);
        warm.Add(travel);
        return Warmed;
    }

    /// <summary>
    /// Whether ads put up in another region, met unparsed by a rebuild, have been parsed since, so the list
    /// must be worked out again to show those whose address is in its region.
    /// </summary>
    private bool ForeignParsed()
    {
        if (foreignParse is not { IsCompleted: true } done)
            return false;
        if (foreignParses is { } parses)
            Remember(parses);
        else
            parseFailed(done.Exception?.GetBaseException());
        foreach (var ad in foreignBatch)
            foreignTried[(ad.Source, ad.Id)] = ad.Description;
        (foreignParse, foreignParses, foreignBatch) = (null, null, []);
        // Stryker disable once Statement,Initializer : the region the player is in only shows such ads a rebuild later
        visited.NextRebuild = DateTimeOffset.MinValue;
        return true;
    }

    /// <summary>
    /// Whether an ad's row can be worked out without parsing it: its times are, and its address too unless it
    /// lists nothing for now; or a parse off the caller's thread left it out, so it is parsed as usual.
    /// </summary>
    private bool ReadAhead(CachedListing listing, DateTimeOffset now)
    {
        var key = (listing.Source, listing.Id);
        if (foreignTried.TryGetValue(key, out var tried) && string.Equals(tried, listing.Description, StringComparison.Ordinal))
            return true;
        // The quiet and address memos are of the text the times were read from, as the times are read first
        return adTimes.TryGetValue(key, out var times) && times.Seen == DateOnly.FromDateTime(listing.LastSeen.UtcDateTime)
            && (QuietUntil(listing, now) is not null || KnownParse(listing) is not null);
    }

    /// <summary>Puts what <see cref="AdParses.Run"/> parsed in the memos <see cref="RowFor"/> reads.</summary>
    private void Remember(IReadOnlyList<AdParses.Parse> parses)
    {
        foreach (var (ad, times, details, quietUntil) in parses)
        {
            var key = (ad.Source, ad.Id);
            adTimes[key] = (ad.Description, DateOnly.FromDateTime(ad.LastSeen.UtcDateTime), times);
            if (details is not null)
                parsed[key] = (ad.Description, ad.ListedOn, details);
            if (quietUntil is { } until)
                quietAds[key] = (ad.Description, ad.LastSeen, ad.FirstSeen, until);
        }
    }

    /// <summary>Forgets the quiet ads when the cooldown they were worked out for changes.</summary>
    private void QuietFor(int cooldown)
    {
        if (quietFor == cooldown)
            // Stryker disable once Statement : clearing the quiet ads again only loses work
            return;
        quietAds.Clear();
        quietFor = cooldown;
    }

    /// <summary>
    /// Until when the ad goes on listing nothing, as last worked out (<see cref="AdParses.QuietUntil"/>),
    /// or null when that has passed, was never worked out, or the ad has been seen again since.
    /// </summary>
    private DateTimeOffset? QuietUntil(CachedListing listing, DateTimeOffset now) =>
        quietAds.TryGetValue((listing.Source, listing.Id), out var quiet) && now < quiet.Until
        && quiet.LastSeen == listing.LastSeen && quiet.FirstSeen == listing.FirstSeen
        && string.Equals(quiet.Text, listing.Description, StringComparison.Ordinal)
            ? quiet.Until
            : null;

    /// <summary>Brings <see cref="nextChange"/> forward to <paramref name="at"/> if that is sooner and after <paramref name="now"/>.</summary>
    private void ChangesAt(DateTimeOffset? at, DateTimeOffset now) => nextChange = ListChanges.Earliest(nextChange, at, now) ?? nextChange;

    /// <summary>
    /// Lists the entries the search and filters let through, grouped by day, with their count; cheap
    /// enough to run on every keystroke.
    /// </summary>
    public void ApplyFilters(DateTimeOffset now)
    {
        var filters = configuration.Filters;
        if (!ReferenceEquals(searchParsed, filters.Search))
        {
            query = SearchQuery.Parse(filters.Search);
            searchParsed = filters.Search;
        }

        rowsByKey.Clear();
        var count = 0;
        var entries = new List<BrowserEntry<BrowserRow>>();
        foreach (var row in shown.Rows)
        {
            var entry = new FilterEntry(
                row.Tagging, EntryMarks.Has(row.Marks, row.Place, EntryMark.Favourite), EntryMarks.Has(row.Marks, row.Place, EntryMark.Visited),
                EntryMarks.Has(row.Marks, row.Place, EntryMark.Hidden), row.SearchFields);
            if (!ListingFilters.Shows(filters, query, entry))
                continue;
            count++;
            foreach (var member in row.Members)
                rowsByKey[member.Key] = row;
            var key = $"{(int)row.Listing.Source}:{row.Listing.Id}";
            for (var i = 0; i < row.Listed.Count; i++)
                entries.Add(new BrowserEntry<BrowserRow>(row, row.TitleOf(i), key, row.Listed[i], row.Schedule.AlwaysOpen));
        }

        ListingCount = count;
        Groups = DayGroups.Group(entries, now, zone);
    }

    /// <summary>
    /// Marks visited each entry open now at the player's address (<see cref="AutoVisits.Check"/>) in the
    /// list last worked out, or while that is of another region, in the entries of the one the player is
    /// in; and makes the list out of date if any was marked.
    /// </summary>
    /// <returns>Whether it checked; false until the player's region is warm (<see cref="WarmStep"/>).</returns>
    public bool CheckVisits(AutoVisits visits, DateTimeOffset now)
    {
        var there = gazetteer.TravelRegion(visits.Here?.World);
        var entries = shown;
        visiting = null;
        if (there is not null && !ReferenceEquals(there, shown.Region))
        {
            visiting = there;
            if (!Warmed)
                return false;
            entries = visited;
            if (Stale(visited, there, now))
                Build(visited, there, now);
        }

        var marked = false;
        foreach (var row in entries.Rows)
        {
            var place = row.Place;
            if (!visits.Check(cache, row.Marks, ref place, row.Listed, now))
                continue;
            row.Place = place;
            marked = true;
        }

        if (!marked)
            return true;
        // Other entries at the same place show the change too, and Hide visited takes it out of the list
        // Stryker disable once Statement : marking a place visited changes the cache, which makes the list out of date anyway
        Invalidate();
        saveCache();
        return true;
    }

    /// <summary>The zone of the venue at each address, and the starts venues and events list there, for <see cref="WithAddressZone"/>.</summary>
    private static (Dictionary<AddressKey, TimeZoneInfo> VenueZones, Dictionary<AddressKey, HashSet<DateTimeOffset>> Starts) AddressZones(
        List<(BrowserRow Row, AddressKey? Address)> rows)
    {
        var venueZones = new Dictionary<AddressKey, TimeZoneInfo>();
        var starts = new Dictionary<AddressKey, HashSet<DateTimeOffset>>();
        foreach (var (row, address) in rows)
        {
            if (address is not { } key || row.Listing.Source is not (ListingSource.FfxivVenues or ListingSource.Partake))
                continue;
            if (row.Listing.Source == ListingSource.FfxivVenues && FfxivVenues.Zone(row.Listing.Venue) is { } venueZone)
                venueZones.TryAdd(key, venueZone);
            if (!starts.TryGetValue(key, out var set))
                starts[key] = set = [];
            foreach (var occurrence in row.Schedule.Occurrences)
            {
                if (occurrence.Start is { } start)
                    set.Add(start);
            }
        }

        return (venueZones, starts);
    }

    /// <summary>
    /// The row, with an ad's times that state no zone read in the zone of a venue or event at its
    /// address (<see cref="Duplicates.UnstatedZone"/>) rather than the region default.
    /// </summary>
    private BrowserRow WithAddressZone(
        BrowserRow row, AddressKey? address, Dictionary<AddressKey, TimeZoneInfo> venueZones, Dictionary<AddressKey, HashSet<DateTimeOffset>> starts,
        PartyFinderRegion adRegion, DateTimeOffset now)
    {
        if (address is not { } key || !starts.TryGetValue(key, out var there) || !row.Listing.Source.IsAd())
            return row;

        var listing = row.Listing;
        var times = AdTimes(listing);
        if (UnstatedZone(times, listing.LastSeen, venueZones.GetValueOrDefault(key), there) is not { } unstated)
            return row;

        var stillListed = Schedules.StillListed(listing.Source, listing.LastSeen, now, configuration.RefreshCooldownMinutes);
        return row with { Schedule = AdSchedule(listing, ref times, adRegion, stillListed, now, unstated) };
    }

    /// <summary>
    /// The entry for listings shown as one: the title of the member <see cref="Duplicates.TitleRank"/>
    /// puts first, or of a listed event while it is on at a venue (<see cref="OpeningTitles"/>), the addresses and world of the one <see cref="Duplicates.AddressRank"/> does among
    /// those naming a plot or apartment, every member's links once each, and the About of the
    /// member <see cref="Duplicates.AboutRank"/> puts first, ties going to the one that stops being listed soonest.
    /// </summary>
    private BrowserRow Entry(MergedListing<BrowserRow> merged, DateTimeOffset now)
    {
        if (merged.Members.Count == 1)
        {
            var only = merged.Members[0];
            return Filterable(only with { Members = merged.Members, Listed = merged.Listed, Marks = MarksOf(only, merged.Members) });
        }

        var byTitle = merged.Members.OrderBy(m => Duplicates.TitleRank(m.Listing.Source)).ToList();
        var byAddressRank = merged.Members
            .OrderBy(m => m.Details.Addresses.Count == 0 || AddressKey.Of(m.Details.Addresses[0]) is not { WardOnly: false })
            .ThenBy(m => Duplicates.AddressRank(m.Listing.Source));
        // Stryker disable once Linq : a merged entry always has members
        var byAddress = byAddressRank.First();
        var links = Duplicates.Links(byTitle.Select(m => m.Details.Links));

        // A shout, then an ad or event, is about the opening listed, so its text wins over a venue's standing description
        var about = byTitle.OrderBy(m => Duplicates.AboutRank(m.Listing.Source))
            .ThenBy(m => Schedules.ListedUntil(m.Listing.Source, m.Listing.LastSeen, configuration.RefreshCooldownMinutes))
            .FirstOrDefault(m => m.About is { Length: > 0 });
        var first = byTitle[0];
        var row = new BrowserRow(
            first.Listing, first.Title, byAddress.Details with { Links = links },
            byAddress.World, merged.Schedule, about?.About,
            byTitle.Select(m => m.Event).FirstOrDefault(e => e is not null),
            byTitle.Select(m => m.CalendarEvent).FirstOrDefault(e => e is not null),
            about?.AboutCut ?? false)
        {
            Members = byTitle,
            Listed = merged.Listed,
            TitleLine = first.TitleLine,
        };
        // Marks are the place's, whatever event is on, so they keep the venue's name
        var titles = OpeningTitles(byTitle, merged.Listed, now);
        return Filterable(row with { Marks = MarksOf(row, byTitle), OpeningTitles = titles, Title = titles.Count > 0 ? titles[0] : row.Title });
    }

    /// <summary>
    /// The title of each opening of a venue's entry: of the one event listed as on during it whose name says
    /// more than the venue's (<see cref="KnownNames.EventTitle"/>), else the venue's. Empty when it has no venue.
    /// </summary>
    private static IReadOnlyList<string> OpeningTitles(List<BrowserRow> members, IReadOnlyList<Occurrence> listed, DateTimeOffset now)
    {
        var venues = members.Where(m => m.Listing.Source == ListingSource.FfxivVenues).Select(m => m.Listing).ToList();
        var events = members.Where(m => m.Listing.Source is ListingSource.Partake or ListingSource.RpEventCalendar).ToList();
        if (venues.Count == 0)
            return [];
        return [.. listed.Select(when => KnownNames.EventTitle(
            events.Where(e => e.Schedule.Occurrences.Any(o => Duplicates.Overlap(o, when, now))).Select(e => e.Listing), venues) ?? members[0].Title)];
    }

    /// <summary>The entry with what the filters read: its members' tagging and the texts search looks in.</summary>
    private BrowserRow Filterable(BrowserRow row)
    {
        var tagging = ListingTags.Combine(row.Members.Select(m => TaggingOf(m.Listing)));
        var fields = new List<string>(row.Members.Count + 2);
        foreach (var member in row.Members)
        {
            var title = SearchQuery.Fold(Title(member.Title));
            if (!fields.Contains(title))
                fields.Add(title);
        }

        if (row.About is { Length: > 0 } about)
            fields.Add(SearchQuery.Fold(about));
        fields.AddRange(ListingFilters.LabelsOf(tagging.Interests));
        return row with { Tagging = tagging, SearchFields = fields };
    }

    /// <summary>A listing's interests and NSFW, worked out once per change to the fields they come from.</summary>
    private Tagging TaggingOf(CachedListing listing)
    {
        var key = (listing.Source, listing.Id);
        var fields = TaggedFields.Of(listing);
        // Stryker disable once Boolean : a memo miss only works the tagging out again
        if (!taggings.TryGetValue(key, out var entry) || !entry.Fields.Same(fields))
        {
            Tagging tagging;
            // One listing the tagger fails on is tagged by its source's rating fields alone rather than stopping the list
            try
            {
                tagging = TagListing(listing);
            }
            catch (Exception e)
            {
                tagging = ListingTags.AsSent(listing);
                parseFailed(e);
            }

            entry = (fields, tagging);
            taggings[key] = entry;
        }

        return entry.Tagging;
    }

    /// <summary>
    /// The entry as its marks see it: its listings, every plot or apartment its members give (the one
    /// it shows first), its title and first address as shown, and its links.
    /// </summary>
    private MarkEntry MarksOf(BrowserRow row, IReadOnlyList<BrowserRow> members)
    {
        var keys = new List<AddressKey>();
        // Stryker disable once Linq : the row's first address is always one of its members' first addresses
        var shownFirst = row.Details.Addresses.Take(1);
        foreach (var address in shownFirst.Concat(members.SelectMany(m => m.Details.Addresses.Take(1))))
        {
            if (AddressKey.Of(address) is { WardOnly: false } key && !keys.Contains(key))
                keys.Add(key);
        }

        var shown = row.Details.Addresses.Count > 0 ? AddressText.Format(row.Details.Addresses[0]) : "";
        return new MarkEntry([.. members.Select(m => m.Listing)], keys, Title(row.Title), shown, [.. row.Details.Links.Select(l => l.Uri)]);
    }

    /// <summary>The row for a listing, or null when it isn't one the browser lists (such as an ad with no address).</summary>
    private BrowserRow? RowFor(CachedListing listing, TravelRegion travel, PartyFinderRegion adRegion, DateTimeOffset now)
    {
        switch (listing.Source)
        {
            case ListingSource.FfxivVenues:
                {
                    var venue = ShownVenue(listing);
                    if (venue.Address is not { } address || !travel.Includes(venue))
                        return null;
                    return new BrowserRow(listing, venue.Title, new ListingDetails([address], WebLinks(venue.Links)), address.World,
                        Schedules.ForVenue(listing.Venue, now), Described(listing), AboutCut: listing.About?.Cut ?? false);
                }

            case ListingSource.Partake:
                {
                    // Shown without an address too: the location is free text the parser may not read
                    var item = Partake.Show(listing, gazetteer);
                    var location = Parsed(listing, item.Location, item.World);
                    return new BrowserRow(listing, item.Title, location with { Links = WebLinks(item.Links) }, item.World,
                        Schedules.ForEvent(listing.StartsAt, listing.EndsAt), Described(listing), Event: item,
                        AboutCut: listing.About?.Cut ?? false);
                }

            case ListingSource.RpEventCalendar:
                {
                    var fields = CalendarFields.Of(listing);
                    // Stryker disable once Boolean : a memo miss only shows the event again
                    if (!shownEvents.TryGetValue(listing.Id, out var calendar) || !calendar.Fields.Same(fields)
                        || cache.Forwards.LeadSomewhere(calendar.Shown.ForwarderCodes))
                    {
                        RpEventCalendar.Shown shown;
                        // One event the parser fails on is listed as sent, its location as text, as one in the open world
                        try
                        {
                            shown = ShowEvent(listing, parser, cache.Forwards);
                        }
                        catch (Exception e)
                        {
                            shown = RpEventCalendar.AsSent(listing);
                            parseFailed(e);
                        }

                        calendar = (fields, shown);
                        shownEvents[listing.Id] = calendar;
                    }

                    // Events in the open world have only a location, which the detail shows as text
                    var calendarEvent = calendar.Shown;
                    if (calendarEvent.Address is null && calendarEvent.Location is null)
                        return null;
                    var details = new ListingDetails(calendarEvent.Address is { } at ? [at] : [], WebLinks(calendarEvent.Links));
                    return new BrowserRow(listing, calendarEvent.Title, details, calendarEvent.Address?.World ?? listing.ListedOn,
                        Schedules.ForOpenings(listing.Openings, listing.OneOff), Described(listing), CalendarEvent: calendarEvent,
                        AboutCut: listing.About?.Cut ?? false);
                }

            case ListingSource.InGamePartyFinder or ListingSource.Xivpf or ListingSource.Shout:
                {
                    if (Xivpf.ShownInGame(cache, listing) || Xivpf.ShownFromXivpf(cache, listing))
                        return null;
                    // An ad whose address is already read lists in no other region, whatever the time, so it never changes this list
                    if (KnownParse(listing) is { } known && !travel.IncludesWorld(AdWorld(listing, known)))
                        return null;
                    if (QuietUntil(listing, now) is { } quiet)
                    {
                        ChangesAt(quiet, now);
                        return null;
                    }

                    var times = AdTimes(listing);
                    var stillListed = Schedules.StillListed(listing.Source, listing.LastSeen, now, configuration.RefreshCooldownMinutes);
                    var schedule = AdSchedule(listing, ref times, adRegion, stillListed, now, null);
                    // Most cached ads are no longer listed, so this spares parsing their addresses; their region
                    // isn't known, so they count as this one's until it is
                    if (Duplicates.ListsNothingAnywhere(times, schedule, now))
                    {
                        AdChangesAt(listing, schedule, now);
                        quietAds[(listing.Source, listing.Id)] = (listing.Description, listing.LastSeen, listing.FirstSeen,
                            AdParses.QuietUntil(listing.Source, listing.LastSeen, configuration.RefreshCooldownMinutes, schedule, now));
                        return null;
                    }

                    var adDetails = Parsed(listing, listing.Description, listing.ListedOn);
                    // An ad lists in the region of the address it names, whichever world it was put up on
                    if (AdWorld(listing, adDetails) is not { } world || !travel.IncludesWorld(world))
                        return null;
                    AdChangesAt(listing, schedule, now);
                    if (Recruitment.OnlyRecruits(adDetails, times))
                        return null;
                    return new BrowserRow(listing, listing.Title, adDetails, world, schedule, About(listing))
                    {
                        TitleLine = string.Equals(listing.TitleLine, listing.Title, StringComparison.Ordinal) ? null : listing.TitleLine,
                    };
                }

            default:
                return null;
        }
    }

    /// <summary>
    /// Brings the list's next change forward to when the ad stops counting as listed, and to when one
    /// listing nothing now may list a time once it comes within range.
    /// </summary>
    private void AdChangesAt(CachedListing listing, ListingSchedule schedule, DateTimeOffset now)
    {
        ChangesAt(Schedules.ListedUntil(listing.Source, listing.LastSeen, configuration.RefreshCooldownMinutes), now);
        // Stryker disable once Statement : no input found where the ad is then dropped and this comes before the list's next change
        ChangesAt(ListChanges.Next(schedule, now), now);
    }

    /// <summary>The ad's addresses and links as last parsed, or null when its text or world has changed since or it never was.</summary>
    private ListingDetails? KnownParse(CachedListing listing) =>
        parsed.TryGetValue((listing.Source, listing.Id), out var entry)
        && string.Equals(entry.Text, listing.Description, StringComparison.Ordinal) && string.Equals(entry.ListedOn, listing.ListedOn, StringComparison.Ordinal)
            ? entry.Details
            : null;

    /// <summary>The venue's title, address and links as shown, derived once per change to its fields.</summary>
    private FfxivVenues.Shown ShownVenue(CachedListing listing)
    {
        // Recording a fetch assigns new name and field objects, so a reference check finds every change
        var venue = shownVenues.GetValueOrDefault(listing.Id);
        if (!ReferenceEquals(venue.Name, listing.Title) || !ReferenceEquals(venue.Fields, listing.Venue))
        {
            FfxivVenues.Shown shown;
            // One venue whose address fails is left out, as one with no address, rather than stopping the list
            try
            {
                shown = ShowVenue(listing, gazetteer);
            }
            catch (Exception e)
            {
                shown = new FfxivVenues.Shown(listing.ShownTitle, null, []);
                parseFailed(e);
            }

            venue = (listing.Title, listing.Venue, shown);
            shownVenues[listing.Id] = venue;
        }

        return venue.Shown;
    }

    // Stryker disable all : forgetting only frees memory, as each memo is checked against its listing's fields before use

    /// <summary>Forgets ads, venues and events the cache no longer holds (cleared or expired).</summary>
    private void Forget()
    {
        ForgetMissing(parsed);
        ForgetMissing(adTimes);
        ForgetMissing(quietAds);
        ForgetMissing(taggings);
        ForgetMissing(foreignTried);
        if (shownVenues.Count > cache.Count)
        {
            foreach (var key in shownVenues.Keys.Where(k => cache.Find(ListingSource.FfxivVenues, k) is null).ToList())
                shownVenues.Remove(key);
        }

        if (shownEvents.Count > cache.Count)
        {
            foreach (var key in shownEvents.Keys.Where(k => cache.Find(ListingSource.RpEventCalendar, k) is null).ToList())
                shownEvents.Remove(key);
        }
    }

    // Stryker disable all : forgetting only frees memory, as each memo is checked against its listing's fields before use
    private void ForgetMissing<T>(Dictionary<(ListingSource, string), T> memo)
    {
        if (memo.Count <= cache.Count)
            return;
        foreach (var key in memo.Keys.Where(k => cache.Find(k.Item1, k.Item2) is null).ToList())
            memo.Remove(key);
    }

    // Stryker restore all

    // Equals checks the reference first, so an unchanged ad costs no character comparison. Only an
    // ad's own text takes the second branch, so its normalisation is the listing's
    private ListingDetails Parsed(CachedListing listing, string text, string? listedOn)
    {
        var key = (listing.Source, listing.Id);
        // Stryker disable once Boolean : a memo miss only parses the text again
        if (!parsed.TryGetValue(key, out var entry)
            || !string.Equals(entry.Text, text, StringComparison.Ordinal) || !string.Equals(entry.ListedOn, listedOn, StringComparison.Ordinal))
        {
            ListingDetails details;
            // One ad the parser fails on is listed without addresses rather than stopping the list
            try
            {
                // Stryker disable once String : Partake's world as shown is never null
                details = listing.Source == ListingSource.Partake
                    ? new ListingDetails(Partake.Addresses(text, listedOn ?? "", parser), [])
                    : ParseDetails(parser, listing.Normalised, listedOn);
            }
            catch (Exception e)
            {
                details = new ListingDetails([], []);
                parseFailed(e);
            }

            entry = (text, listedOn, details);
            parsed[key] = entry;
        }

        return entry.Details;
    }

    /// <summary>An ad's opening times as written, parsed once per text and day seen.</summary>
    private IReadOnlyList<OpeningTime> AdTimes(CachedListing listing)
    {
        var key = (listing.Source, listing.Id);
        var seen = DateOnly.FromDateTime(listing.LastSeen.UtcDateTime);
        // Stryker disable once Boolean : a memo miss only parses the times again
        if (!adTimes.TryGetValue(key, out var entry) || entry.Seen != seen || !string.Equals(entry.Text, listing.Description, StringComparison.Ordinal))
        {
            IReadOnlyList<OpeningTime> times;
            // One ad the parser fails on is listed without times rather than stopping the list
            try
            {
                times = ParseTimes(listing.Normalised, listing.LastSeen);
            }
            catch (Exception e)
            {
                times = [];
                parseFailed(e);
            }

            entry = (listing.Description, seen, times);
            adTimes[key] = entry;
        }

        return entry.Times;
    }

    /// <summary>
    /// An ad's schedule from its times. One whose times can't be placed is from then on taken as stating
    /// none, open while it is listed, and told of once.
    /// </summary>
    private ListingSchedule AdSchedule(
        CachedListing listing, ref IReadOnlyList<OpeningTime> times, PartyFinderRegion region, bool listed, DateTimeOffset now, TimeZoneInfo? unstated)
    {
        try
        {
            return ScheduleAd(times, listing.LastSeen, region, listed, now, unstated, listing.FirstSeen);
        }
        catch (Exception e)
        {
            parseFailed(e);
            times = [];
            var key = (listing.Source, listing.Id);
            adTimes[key] = adTimes[key] with { Times = times };
            return Schedules.ForAd(times, listing.LastSeen, region, listed, now);
        }
    }

    /// <summary>A listing's title as the font can draw it, or "(untitled)".</summary>
    private string Title(string title) => title.Length > 0 ? fold(title) : "(untitled)";

    /// <summary>An ad's text for About, with the game's glyphs decoded.</summary>
    private string About(CachedListing listing) => fold(listing.Normalised.Text);

    /// <summary>A venue's or event's description for About, as the font can draw it; null when it has none.</summary>
    private string? Described(CachedListing listing) => listing.About is { } about ? fold(about.Text) : null;

    private static IReadOnlyList<WebLink> WebLinks(IEnumerable<Uri> links) => [.. links.Select(uri => new WebLink(uri.OriginalString, uri))];

    /// <summary>Works out <see cref="DetailView"/> for the entry; the status line is of the opening listed first.</summary>
    /// <param name="current">The region the character is in, travelled or not, for which Party Finder ads the game can open.</param>
    public DetailView DetailOf(BrowserRow row, DateTimeOffset now, CultureInfo locale, TravelRegion? current)
    {
        string? status = null;
        var open = false;
        if (row.Listed.Count > 0)
        {
            var first = row.Listed[0];
            var always = row.Schedule.AlwaysOpen;
            status = StatusText.Detail(first, always, now, zone, configuration.TimeFormat, configuration.DateFormat, locale);
            open = always || first.IsOpen(now);
        }

        var addresses = row.Details.Addresses;
        var links = row.Details.Links;
        var page = PageIndex(links);
        var discord = DiscordIndex(links);
        var (found, locationPlaced) = PlacesOf(row);
        var members = row.Members.Count > 0 ? row.Members : [row];
        var ad = PartyFinderAds.Openable(
            members.Select(m => m.Listing), now, configuration.RefreshCooldownMinutes, gazetteer, current);
        var sources = members.Select(m => m.Listing.Source).Distinct().ToList();
        var exported = CalendarExport.Exportable(row.Listed, row.Schedule.AlwaysOpen);
        // An ad xivpf collected is in the game's Party Finder too, which the footer opens from there while it can
        if (ad is not null && !sources.Contains(ListingSource.InGamePartyFinder))
            sources.Insert(Math.Max(0, sources.IndexOf(ListingSource.Xivpf)), ListingSource.InGamePartyFinder);
        AddressLine[] lines =
        [
            .. addresses.Take(MaxAddresses).Select(a => new AddressLine(AddressText.Display(a), AddressText.Format(a), a.WorldFrom == WorldSource.Listing, a)),
            .. found.Take(MaxAddresses - Math.Min(addresses.Count, MaxAddresses)).Select(p => new AddressLine(p.Display(), p.Copied(), p.ListedWorld, null, p)),
        ];
        CalendarEvent? calendarEvent = null;
        var calendarWhen = "";
        if (exported?.Start is { } start)
        {
            var local = TimeZoneInfo.ConvertTime(start, zone).DateTime;
            calendarWhen = $"{DisplayFormats.FormatDate(local, configuration.DateFormat, locale)} {DisplayFormats.FormatTime(local, configuration.TimeFormat, locale)}";
            calendarEvent = new CalendarEvent(
                CalendarExport.UidFor(row.Listing.Source.ToString(), row.Listing.Id, start), row.TitleOf(row.Listed.TakeWhile(o => !ReferenceEquals(o, exported)).Count()), start, exported.End,
                lines.Length > 0 ? lines[0].Shown : FreeLocation(row), row.About, page >= 0 ? links[page].Uri : null);
        }

        return new DetailView(
            row, status, open,
            lines,
            locationPlaced,
            addresses.Count > 0 ? TravelRequest.From(addresses[0]) : null,
            page, discord, [.. sources], RatingOf(row),
            [.. ListingFilters.LabelsOf(row.Tagging.Interests)],
            CopyLinks.Choose(links, [.. row.Members.Select(m => (m.Listing.Source, m.Listing.Id))]), ad,
            calendarEvent, calendarWhen,
            addresses.Count > 0 && regions.Home is { } home && gazetteer.TravelRegion(addresses[0].World) is { } to && !RegionFilter.CanTravel(home, to));
    }

    /// <summary>
    /// The places outside housing the entry's members name, each once, in member order: in a venue's or
    /// event's location, or in an ad's text; and whether the location shown as text (with no address)
    /// named any, as the places then stand in for it.
    /// </summary>
    private (List<GamePlace> Found, bool LocationPlaced) PlacesOf(BrowserRow row)
    {
        var found = new List<GamePlace>();
        var locationPlaced = false;
        var freeText = FreeLocation(row);
        foreach (var member in row.Members.Count > 0 ? row.Members : [row])
        {
            IReadOnlyList<GamePlace> named;
            // One member whose places throw names none rather than stopping the detail pane
            try
            {
                if (member.CalendarEvent is { } calendarEvent)
                    named = places.InLocation(calendarEvent.Location, member.World);
                else if (member.Event is { } item)
                    named = places.InLocation(item.Location, item.World);
                else if (member.Listing.Source.IsAd())
                    named = PlacesInAd(places, member.Listing.Normalised.Text, member.Listing.ListedOn);
                else
                    continue;
            }
            catch (Exception e)
            {
                parseFailed(e);
                continue;
            }

            if (named.Count > 0 && freeText is not null && ReferenceEquals(freeText, member.CalendarEvent?.Location ?? member.Event?.Location))
                locationPlaced = true;
            foreach (var place in named.Where(p => !found.Contains(p)))
                found.Add(place);
        }

        return (found, locationPlaced);
    }

    /// <summary>A location the parser couldn't read as an address, which Location shows as text; null when there are addresses.</summary>
    public static string? FreeLocation(BrowserRow row) =>
        row.Details.Addresses.Count == 0
            ? row.CalendarEvent?.Location ?? (row.Event is { Location.Length: > 0 } item ? item.Location : null)
            : null;

    /// <summary>
    /// Each age or rating the entry's members give, once each, then SFW or NSFW as the safety filter
    /// counts the entry ("18+ · SFW", "Mature · NSFW").
    /// </summary>
    private static string RatingOf(BrowserRow row)
    {
        var ages = row.Members.Select(m => ListingTags.AgeOf(m.Listing)).OfType<string>().Distinct();
        return string.Join(" · ", ages.Append(row.Tagging.Nsfw ? "NSFW" : "SFW"));
    }

    /// <summary>The first link that isn't a Discord invite, for Open page, or -1.</summary>
    private static int PageIndex(IReadOnlyList<WebLink> links)
    {
        for (var i = 0; i < links.Count; i++)
        {
            if (!Text.WebLinks.IsDiscordInvite(links[i].Uri))
                return i;
        }

        return -1;
    }

    /// <summary>The first Discord invite, for the footer, or -1.</summary>
    private static int DiscordIndex(IReadOnlyList<WebLink> links)
    {
        for (var i = 0; i < links.Count; i++)
        {
            if (Text.WebLinks.IsDiscordInvite(links[i].Uri))
                return i;
        }

        return -1;
    }
}
