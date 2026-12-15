using Jaunt.Core.Browser;
using Jaunt.Core.Display;
using Jaunt.Core.Listings;
using Jaunt.Core.Text;

namespace Jaunt.Core.Tests;

public partial class BrowserListTests
{
    // A Saturday evening
    private static readonly DateTimeOffset Now = new(2026, 11, 14, 20, 0, 0, TimeSpan.Zero);

    private const string TavernAd = "Tavern night Siren Empyreum W16 P20 come by";

    private readonly ListingCache cache = new();
    private readonly TestConfiguration configuration = new();
    private TravelRegion? region = TestGazetteer.Instance.TravelRegion("Siren");
    private readonly RegionFilter regions;
    private readonly Blacklist blacklist = new();
    private int cacheSaves;
    private int configurationSaves;
    private int parseFailures;

    private sealed class TestConfiguration : ConfigurationBase;

    public BrowserListTests() => regions = new RegionFilter(TestGazetteer.Instance, () => region);

    private BrowserList List() => new(
        cache, TestGazetteer.Instance, TestGamePlaces.Create(), configuration, regions,
        () => blacklist.Players, () => cacheSaves++, () => configurationSaves++, text => text, _ => parseFailures++, TimeZoneInfo.Utc);

    private static BrowserList Refreshed(BrowserList list)
    {
        list.Refresh(Now);
        return list;
    }

    private static List<BrowserRow> Rows(BrowserList list) =>
        [.. list.Groups.SelectMany(g => g.Entries).Select(e => e.Item).Distinct()];

    private CachedListing Ad(string id, string text, string world = "Siren", ListingSource source = ListingSource.InGamePartyFinder) =>
        cache.SeenAd(source, id, text, world, Now.AddMinutes(-5));

    private CachedListing Venue(string id, string title, int plot = 20, DateTimeOffset? opens = null, IReadOnlyList<string?>? tags = null)
    {
        var listing = cache.Seen(ListingSource.FfxivVenues, id, title, Now.AddHours(-1));
        listing.Venue = VenueFields(plot, opens ?? Now.AddHours(-1), tags);
        return listing;
    }

    private static FfxivVenues.Fields VenueFields(int plot, DateTimeOffset opens, IReadOnlyList<string?>? tags = null) =>
        new(new FfxivVenues.Location("Siren", "Empyreum", 16, plot, 0, 0, false), null, null,
            [new FfxivVenues.Opening(6, new(19, 0, false), new(23, 0, false), new(0, 1), new(opens, opens.AddHours(4)))], Tags: tags);

    [Fact]
    public void ListsOnlyAdsWithAnAddressInTheRegion()
    {
        Ad("here", TavernAd);
        Ad("no-address", "Tavern night come by, all welcome");
        Ad("elsewhere", "Tavern night Moogle Empyreum W16 P20 come by", world: "Moogle");

        var list = Refreshed(List());

        var row = Assert.Single(Rows(list));
        Assert.Equal("here", row.Listing.Id);
        Assert.Equal((1, 1), (list.ListingCount, list.UnfilteredCount));
        Assert.True(list.Lists((ListingSource.InGamePartyFinder, "here")));
        Assert.False(list.Lists((ListingSource.InGamePartyFinder, "no-address")));
    }

    [Fact]
    public void LoggedOutListsNothingUntilTheCacheOrRegionChanges()
    {
        Ad("here", TavernAd);
        region = null;

        var list = Refreshed(List());

        Assert.True(list.LoggedOut);
        Assert.Empty(list.Groups);
        Assert.False(list.Stale(Now.AddDays(30)));

        region = TestGazetteer.Instance.TravelRegion("Siren");
        Assert.True(list.Refresh(Now));
        Assert.False(list.LoggedOut);
        Assert.Single(Rows(list));
    }

    [Fact]
    public void AdsWithTheSameTextShowAsOneEntry()
    {
        Ad("a", TavernAd);
        Ad("b", TavernAd, source: ListingSource.Shout);

        var list = Refreshed(List());

        var row = Assert.Single(Rows(list));
        Assert.Equal(2, row.Members.Count);
        Assert.Equal(1, list.ListingCount);
        Assert.True(list.TryGetRow((ListingSource.Shout, "b"), out var byShout));
        Assert.Same(row, byShout);
    }

    [Fact]
    public void AVenueAndAnAdAtItsAddressShowAsOneEntryTitledByTheVenue()
    {
        Venue("v", "The Tavern");
        Ad("a", TavernAd);
        Venue("other", "Next Door", plot: 21);

        var rows = Rows(Refreshed(List()));

        Assert.Equal(2, rows.Count);
        var tavern = Assert.Single(rows, r => r.Members.Count == 2);
        Assert.Equal((ListingSource.FfxivVenues, "The Tavern"), (tavern.Listing.Source, tavern.Title));
        // An ad's address, as it can name the room
        Assert.Same(tavern.Members.Single(m => m.Listing.Source.IsAd()).Details.Addresses[0], tavern.Details.Addresses[0]);
        Assert.Equal(["The Tavern", "Next Door"], rows.Select(r => r.Title).Order().Reverse());
    }

    [Theory]
    // Titled by its line trimmed, so the line is kept whole for the title's tooltip
    [InlineData("[SFW RP] Tipsy Whispers Siren Empyreum W16 P20 come by", "Tipsy Whispers Siren Empyreum W16 P20 come by", "[SFW RP] Tipsy Whispers Siren Empyreum W16 P20 come by")]
    // Titled by the whole line, so there is nothing more to show
    [InlineData("Siren Empyreum W16 P20", "Siren Empyreum W16 P20", null)]
    public void AnAdsRowKeepsItsLineWhenItsTitleIsShorter(string text, string title, string? line)
    {
        Ad("a", text);

        var row = Assert.Single(Rows(Refreshed(List())));

        Assert.Equal((title, line), (row.Title, row.TitleLine));
    }

    [Fact]
    public void AdsShownAsOneEntryKeepTheirLine()
    {
        const string text = "[SFW RP] Tipsy Whispers | Siren Empyreum W16 P20 come by";
        Ad("a", text);
        Ad("b", text, source: ListingSource.Shout);

        var row = Assert.Single(Rows(Refreshed(List())));

        Assert.Equal(2, row.Members.Count);
        Assert.Equal(text, row.TitleLine);
    }

    [Fact]
    public void AnEntryTitledByAVenueHasNoAdLine()
    {
        Venue("v", "The Tavern");
        Ad("a", "[SFW RP] Tipsy Whispers | Siren Empyreum W16 P20 come by");

        var row = Assert.Single(Rows(Refreshed(List())));

        Assert.Equal(2, row.Members.Count);
        Assert.Null(row.TitleLine);
    }

    [Fact]
    public void SearchNarrowsTheListButKeepsTheSelection()
    {
        Venue("v", "The Tavern");
        Venue("other", "Next Door", plot: 21);
        (configuration.SelectedSource, configuration.SelectedId) = (ListingSource.FfxivVenues, "other");
        var list = Refreshed(List());

        configuration.Filters.Search = "tavern";
        list.ApplyFilters(Now);

        Assert.Equal("The Tavern", Assert.Single(Rows(list)).Title);
        Assert.Equal((1, 2), (list.ListingCount, list.UnfilteredCount));
        Assert.Equal((ListingSource.FfxivVenues, "other"), list.SelectedKey);
        Assert.Equal(0, configurationSaves);
    }

    [Fact]
    public void ForgetsTheSelectionOnceItsListingIsNoLongerListed()
    {
        Ad("here", TavernAd);
        (configuration.SelectedSource, configuration.SelectedId) = (ListingSource.Xivpf, "gone");

        var list = Refreshed(List());

        Assert.Null(list.SelectedKey);
        Assert.Equal((null, null), (configuration.SelectedSource, configuration.SelectedId));
        Assert.Equal(1, configurationSaves);
    }

    [Fact]
    public void IsStaleOnlyOnceSomethingItReadsChanges()
    {
        Ad("here", TavernAd);
        var list = Refreshed(List());
        Assert.False(list.Stale(Now));
        Assert.False(list.Refresh(Now));

        list.Invalidate();
        Assert.True(list.Refresh(Now));

        Ad("more", TavernAd);
        Assert.True(list.Refresh(Now));

        region = TestGazetteer.Instance.TravelRegion("Moogle");
        Assert.True(list.Refresh(Now));

        configuration.RefreshCooldownMinutes++;
        Assert.True(list.Refresh(Now));

        configuration.TimeFormat = TimeFormat.TwentyFourHour;
        Assert.True(list.Stale(Now));
    }

    [Fact]
    public void WarmingParsesEveryListingThenListsThem()
    {
        Ad("here", TavernAd);
        Venue("v", "Next Door", plot: 21);
        var list = List();

        // Waits only for the parse on another thread; a budget this large warms every row in one step
        Assert.True(SpinWait.SpinUntil(() => list.WarmStep(Now, 60_000), TimeSpan.FromMinutes(1)));

        Assert.True(list.Warmed);
        Assert.True(list.Refresh(Now));
        Assert.Equal(2, list.ListingCount);
    }
}
