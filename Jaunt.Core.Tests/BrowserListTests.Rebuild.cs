using System.Globalization;
using Jaunt.Core.Browser;
using Jaunt.Core.Listings;
using Jaunt.Core.Text;

namespace Jaunt.Core.Tests;

// What a rebuild keeps and forgets, when it is due, and which parse it reuses
public partial class BrowserListTests
{
    private CachedListing Event(ListingSource source, string id, string title, string? location, string? world = "Siren")
    {
        var listing = cache.Seen(source, id, title, Now.AddHours(-1), oneOff: true);
        listing.Location = location;
        listing.ListedOn = world;
        listing.StartsAt = Now.AddHours(-1);
        listing.EndsAt = Now.AddHours(2);
        listing.Openings = [new ListingOpening(Now.AddHours(-1), Now.AddHours(2))];
        return listing;
    }

    [Fact]
    public void ForgetsListingsGoneFromTheCacheAndTheirSelection()
    {
        Ad("here", TavernAd);
        (configuration.SelectedSource, configuration.SelectedId) = (ListingSource.InGamePartyFinder, "here");
        var list = Refreshed(List());

        cache.ClearUnmarked();
        list.Refresh(Now);

        Assert.Equal((0, 0), (list.ListingCount, list.UnfilteredCount));
        Assert.False(list.Lists((ListingSource.InGamePartyFinder, "here")));
        Assert.Null(list.SelectedKey);
    }

    [Fact]
    public void LoggingOutForgetsTheRowsListed()
    {
        Ad("here", TavernAd);
        var list = Refreshed(List());

        region = null;
        list.Refresh(Now);

        Assert.False(list.Lists((ListingSource.InGamePartyFinder, "here")));
        Assert.True(list.Stale(DateTimeOffset.MaxValue));
    }

    [Fact]
    public void FilteringOutAnEntryForgetsItsRow()
    {
        Ad("here", TavernAd);
        var list = Refreshed(List());

        configuration.Filters.Search = "nothing like it";
        list.ApplyFilters(Now);

        Assert.False(list.TryGetRow((ListingSource.InGamePartyFinder, "here"), out _));
    }

    [Fact]
    public void IsDueAgainWhenAVenueOpens()
    {
        var opens = Now.AddHours(2);
        Venue("v", "The Tavern", opens: opens);
        var list = Refreshed(List());

        Assert.False(list.Stale(opens.AddTicks(-1)));
        Assert.True(list.Stale(opens));
    }

    [Fact]
    public void IsDueAgainWhenAnAdStopsCountingAsListed()
    {
        var ad = Ad("here", TavernAd);
        var until = Schedules.ListedUntil(ad.Source, ad.LastSeen, configuration.RefreshCooldownMinutes);
        var list = Refreshed(List());

        Assert.False(list.Stale(until.AddTicks(-1)));
        Assert.True(list.Stale(until));
    }

    [Fact]
    public void IsDueAgainWhenAnAdsTimeComesWithinRange()
    {
        Ad("later", "Tavern night Siren Empyreum W16 P20 from 8:30pm ST");
        var list = Refreshed(List());

        var next = ListChanges.Next(
            Schedules.ForAd(Schedules.ParseAd(cache.Find(ListingSource.InGamePartyFinder, "later")!.Normalised, Now.AddMinutes(-5)),
                Now.AddMinutes(-5), PartyFinderRegion.NorthAmerica, listed: true, Now, firstSeen: Now.AddMinutes(-5)), Now);
        Assert.True(next < Now.AddMinutes(55));
        Assert.False(list.Stale(next!.Value.AddTicks(-1)));
        Assert.True(list.Stale(next.Value));
    }

    [Fact]
    public void ReadsAdTimesInTheRegionsDefaultZone()
    {
        Assert.Equal(PartyFinderRegion.NorthAmerica, BrowserList.AdRegion(TestGazetteer.Instance.TravelRegion("Siren")!));
        Assert.Equal(PartyFinderRegion.Europe, BrowserList.AdRegion(TestGazetteer.Instance.TravelRegion("Moogle")!));
        Assert.Equal(PartyFinderRegion.Europe, BrowserList.AdRegion(new TravelRegion("XX", [new GameWorld("Nowhere", "Unknown", "XX")])));
    }

    [Fact]
    public void AnAdThatListsNothingIsListedOnceSeenAgain()
    {
        var ad = cache.SeenAd(ListingSource.InGamePartyFinder, "old", TavernAd, "Siren", Now.AddDays(-1));
        var list = Refreshed(List());
        Assert.Equal(0, list.ListingCount);

        cache.SeenAd(ListingSource.InGamePartyFinder, "old", TavernAd, "Siren", Now.AddMinutes(-1));
        list.Refresh(Now);

        Assert.True(list.Lists((ad.Source, ad.Id)));
    }

    [Fact]
    public void AnAdThatListedNothingIsWorkedOutAgainForALongerCooldown()
    {
        configuration.RefreshCooldownMinutes = 10;
        cache.SeenAd(ListingSource.Xivpf, "1", TavernAd, "Siren", Now - Schedules.AdLifetime - TimeSpan.FromMinutes(30));
        var list = Refreshed(List());
        Assert.Equal(0, list.ListingCount);

        configuration.RefreshCooldownMinutes = 60;
        list.Refresh(Now);

        Assert.Equal(1, list.ListingCount);
    }

    [Fact]
    public void AnAdTheGameAlsoSentShowsOnceAsTheInGameCopy()
    {
        cache.SeenAd(ListingSource.Xivpf, "1", TavernAd, "Siren", Now.AddMinutes(-6));
        cache.SeenAd(ListingSource.InGamePartyFinder, "1", TavernAd, "Siren", Now.AddMinutes(-5));

        var row = Assert.Single(Rows(Refreshed(List())));

        Assert.Equal(ListingSource.InGamePartyFinder, Assert.Single(row.Members).Listing.Source);
    }

    [Fact]
    public void AnAdNamingAnotherWorldShowsThatWorld()
    {
        Ad("a", "Tavern night Gilgamesh Empyreum W16 P20 come by");
        Ad("b", "Tavern night Empyreum W17 P2 come by");

        var rows = Rows(Refreshed(List())).OrderBy(r => r.Listing.Id, StringComparer.Ordinal).ToList();

        Assert.Equal(["Gilgamesh", "Siren"], rows.Select(r => r.World));
        Assert.Equal(WorldSource.Listing, rows[1].Details.Addresses[0].WorldFrom);
    }

    [Fact]
    public void ParsesAnAdAgainWhenItsTextOrWorldChanges()
    {
        var ad = Ad("a", TavernAd);
        var list = Refreshed(List());

        Ad("a", "Tavern night Empyreum W16 P21 come by");
        list.Refresh(Now);
        Assert.Equal((21, "Siren"), (Rows(list)[0].Details.Addresses[0].Plot, Rows(list)[0].World));

        ad.ListedOn = "Gilgamesh";
        list.Invalidate();
        list.Refresh(Now);
        Assert.Equal("Gilgamesh", Rows(list)[0].World);
    }

    [Fact]
    public void ReadsAnAdsTimesAgainWhenSeenOnAnotherDay()
    {
        // The day seen picks the year of a date
        const string Dated = "Tavern night Siren Empyreum W16 P20 on 11/20 9pm ST";
        cache.SeenAd(ListingSource.InGamePartyFinder, "a", Dated, "Siren", Now.AddYears(-1));
        var list = Refreshed(List());
        Assert.Equal(0, list.ListingCount);

        cache.SeenAd(ListingSource.InGamePartyFinder, "a", Dated, "Siren", Now.AddMinutes(-5));
        list.Refresh(Now);

        Assert.Equal(new DateTimeOffset(2026, 11, 20, 21, 0, 0, TimeSpan.Zero), Assert.Single(Rows(list)).Listed[0].Start);
    }

    [Fact]
    public void ReadsAnAdsTimesAgainWhenItsTextChanges()
    {
        var list = Refreshed(List());
        Ad("a", "Tavern night Siren Empyreum W16 P20 6pm-7pm ST");
        list.Refresh(Now);
        Assert.Equal(0, list.ListingCount);

        Ad("a", "Tavern night Siren Empyreum W16 P20 till 11pm ST");
        list.Refresh(Now);

        Assert.Equal(1, list.ListingCount);
    }

    // An ad dated beyond the days listed is passed over until the date comes within them, on Nov 20 at 21:00
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void AnAdPassedOverIsListedOnceItsDateComesWithinRange(int minutesLate)
    {
        var comes = new DateTimeOffset(2026, 11, 20, 21, 0, 0, TimeSpan.Zero);
        cache.SeenAd(ListingSource.InGamePartyFinder, "a", "Tavern night Siren Empyreum W16 P20 Dec 1 9pm ST", "Siren", Now.AddDays(-1));
        var list = Refreshed(List());
        Assert.Equal(0, list.ListingCount);

        list.Refresh(comes.AddMinutes(minutesLate));

        Assert.Equal(1, list.ListingCount);
    }

    [Fact]
    public void AnAdPassedOverIsWorkedOutAgainOnceSeenAgain()
    {
        var ad = cache.SeenAd(ListingSource.InGamePartyFinder, "a", "Tavern night Siren Empyreum W16 P20 Dec 1 9pm ST", "Siren", Now.AddDays(-1));
        var list = Refreshed(List());

        // Seen again without a new first sighting: still listing nothing, but now till it stops counting as listed
        ad.LastSeen = Now.AddMinutes(-5);
        list.Invalidate();
        list.Refresh(Now);

        Assert.True(list.Stale(Schedules.ListedUntil(ad.Source, ad.LastSeen, configuration.RefreshCooldownMinutes)));
    }

    [Fact]
    public void AnAdPassedOverIsWorkedOutAgainOnceFirstSeenEarlier()
    {
        // A closing time on its own counts from the first sighting
        var ad = Ad("a", "Tavern night Siren Empyreum W16 P20 till 9pm ST");
        ad.FirstSeen = Now.AddDays(-1);
        var list = Refreshed(List());
        Assert.Equal(0, list.ListingCount);

        ad.FirstSeen = Now.AddHours(-2);
        list.Invalidate();
        list.Refresh(Now);

        Assert.Equal(1, list.ListingCount);
    }

    [Fact]
    public void AdsWithTheSameTextAndNoDistrictShowAsOneEntry()
    {
        Ad("a", "Tavern night Siren W16 P20 come by");
        Ad("b", "Tavern night Siren W16 P20 come by", source: ListingSource.Shout);

        Assert.Equal(2, Assert.Single(Rows(Refreshed(List()))).Members.Count);
    }

    [Fact]
    public void AnAdNamingTwoPlotsIsMarkedByTheFirst()
    {
        Ad("a", "Tavern night Siren Empyreum W16 P20, then Siren Empyreum W17 P2");

        var row = Assert.Single(Rows(Refreshed(List())));

        Assert.Equal(2, row.Details.Addresses.Count);
        Assert.Equal(20, Assert.Single(row.Marks.Places).Plot);
    }

    [Fact]
    public void AMergedEntryPassesOverAnEmptyDescription()
    {
        Venue("v", "The Tavern").About = new ListingAbout("Standing text", false, []);
        Event(ListingSource.Partake, "p", "Picnic", "Siren Empyreum W16 P20").About = new ListingAbout("", true, []);

        Assert.Equal("Standing text", Assert.Single(Rows(Refreshed(List()))).About);
    }

    [Fact]
    public void AnEntryWithoutADescriptionIsNotCut()
    {
        Venue("v", "The Tavern");
        Event(ListingSource.Partake, "p", "Picnic", "the meadow");
        Event(ListingSource.RpEventCalendar, "e", "Gala", "Siren Empyreum W17 P2");
        Venue("w", "Next Door", plot: 3);
        Event(ListingSource.RpEventCalendar, "f", "Ball", "Siren Empyreum W16 P3");

        var rows = Rows(Refreshed(List()));

        Assert.Equal(4, rows.Count);
        Assert.All(rows, r => Assert.False(r.AboutCut));
    }

    [Fact]
    public void AVenueShowsItsNewNameAndAddressOnceFetchedAgain()
    {
        var venue = Venue("v", "The Tavern");
        var list = Refreshed(List());

        venue.Title = "The Inn";
        list.Invalidate();
        list.Refresh(Now);
        Assert.Equal("The Inn", Assert.Single(Rows(list)).Title);

        venue.Venue = VenueFields(21, Now.AddHours(-1));
        list.Invalidate();
        list.Refresh(Now);
        Assert.Equal(21, Assert.Single(Rows(list)).Details.Addresses[0].Plot);
    }

    [Fact]
    public void RetagsAListingWhenTheFieldsTagsComeFromChange()
    {
        var venue = Venue("v", "Gala", tags: ["Bar"]);
        var list = Refreshed(List());
        Assert.Equal(Interests.Bars, Assert.Single(Rows(list)).Tagging.Interests);

        venue.Venue = VenueFields(20, Now.AddHours(-1), ["Cafe"]);
        list.Invalidate();
        list.Refresh(Now);
        Assert.Equal(Interests.Cafes, Assert.Single(Rows(list)).Tagging.Interests);

        venue.Title = "Gala bar";
        list.Invalidate();
        list.Refresh(Now);
        Assert.Equal(Interests.Cafes | Interests.Bars, Assert.Single(Rows(list)).Tagging.Interests);
    }

    [Fact]
    public void RetagsACalendarEventWhenItsDescriptionChanges()
    {
        var calendar = Event(ListingSource.RpEventCalendar, "e", "Gala", "Siren Empyreum W16 P20");
        var list = Refreshed(List());
        Assert.Equal(Interests.Roleplay, Assert.Single(Rows(list)).Tagging.Interests);

        calendar.About = new ListingAbout("Live bard music", false, []);
        list.Invalidate();
        list.Refresh(Now);
        Assert.Equal(Interests.Roleplay | Interests.LiveShows, Assert.Single(Rows(list)).Tagging.Interests);
    }

    [Fact]
    public void SearchFindsAnEntryByItsTagsLabel()
    {
        Venue("v", "Gala", tags: ["Bar"]);
        configuration.Filters.Search = "bars";

        Assert.Single(Rows(Refreshed(List())));
    }

    [Fact]
    public void AnUntitledEntryIsSearchedAndMarkedAsUntitled()
    {
        Venue("v", "");
        var row = Assert.Single(Rows(Refreshed(List())));

        Assert.Contains("(untitled)", row.SearchFields);
        Assert.Equal("(untitled)", row.Marks.Title);
    }

    [Fact]
    public void EntriesAreKeyedBySourceAndId()
    {
        Venue("v", "The Tavern");

        var entries = Refreshed(List()).Groups.SelectMany(g => g.Entries);

        Assert.All(entries, e => Assert.Equal($"{(int)ListingSource.FfxivVenues}:v", e.Key));
    }

    [Fact]
    public void AVenueWithNothingListedIsLeftOut()
    {
        var venue = Venue("v", "The Tavern");
        venue.Venue = venue.Venue! with { Schedule = [] };

        Assert.Equal(0, Refreshed(List()).UnfilteredCount);
    }

    [Fact]
    public void VenuesWithTheSameTextStayApart()
    {
        Venue("v", "The Tavern").Description = "Same words";
        Venue("w", "Next Door", plot: 21).Description = "Same words";

        Assert.Equal(2, Refreshed(List()).UnfilteredCount);
    }

    [Fact]
    public void SavesTheCacheOnlyWhenMatchingMovedAMark()
    {
        Venue("v", "The Tavern");
        Refreshed(List());
        Assert.Equal(0, cacheSaves);

        cache.Find(ListingSource.FfxivVenues, "v")!.Favourite = true;
        Refreshed(List());
        Assert.Equal(1, cacheSaves);
    }

    [Fact]
    public void AnEntryCarriesTheMarksOfItsPlace()
    {
        Venue("v", "The Tavern");
        Ad("a", TavernAd);
        var key = new AddressKey("SIREN", District.Empyreum, 16, 20, null, false);
        cache.Place(key).Visited = true;

        var row = Assert.Single(Rows(Refreshed(List())));

        Assert.Equal([key], row.Marks.Places);
        Assert.Equal("Siren, Empyreum, W16, P20", row.Marks.ShownAddress);
        Assert.True(EntryMarks.Has(row.Marks, row.Place, EntryMark.Visited));
    }

    [Fact]
    public void AnEventInTheOpenWorldListsWithItsLocation()
    {
        Event(ListingSource.RpEventCalendar, "open", "Hunt", "Central Shroud near Bentbranch");
        Event(ListingSource.RpEventCalendar, "nowhere", "Hunt", null);
        Event(ListingSource.Partake, "p", "Picnic", "the meadow");

        var rows = Rows(Refreshed(List())).OrderBy(r => r.Listing.Id, StringComparer.Ordinal).ToList();

        Assert.Equal(["open", "p"], rows.Select(r => r.Listing.Id));
        Assert.Equal(("Siren", ""), (rows[0].World, rows[0].Marks.ShownAddress));
        Assert.Empty(rows[1].Details.Addresses);
    }

    [Fact]
    public void AnEventAtAnAddressShowsItsAddressWorld()
    {
        Event(ListingSource.RpEventCalendar, "e", "Gala", "Gilgamesh Empyreum W16 P20");
        Event(ListingSource.Partake, "p", "Picnic", "Empyreum W17 P2");

        var rows = Rows(Refreshed(List())).OrderBy(r => r.Listing.Id, StringComparer.Ordinal).ToList();

        Assert.Equal("Gilgamesh", rows[0].World);
        Assert.Equal(WorldSource.Text, rows[1].Details.Addresses[0].WorldFrom);
    }

    [Fact]
    public void AnEventShowsItsNewLocationOnceFetchedAgain()
    {
        var calendar = Event(ListingSource.RpEventCalendar, "e", "Gala", "Siren Empyreum W16 P20");
        var list = Refreshed(List());

        calendar.Location = "Siren Empyreum W16 P21";
        list.Invalidate();
        list.Refresh(Now);

        Assert.Equal(21, Assert.Single(Rows(list)).Details.Addresses[0].Plot);
    }

    [Fact]
    public void ADescriptionCutShortSaysSo()
    {
        Venue("v", "The Tavern").About = new ListingAbout("Long", true, []);
        Event(ListingSource.Partake, "p", "Picnic", "the meadow").About = new ListingAbout("Long", true, []);
        Event(ListingSource.RpEventCalendar, "e", "Gala", "Siren Empyreum W17 P2").About = new ListingAbout("Long", true, []);

        Assert.All(Rows(Refreshed(List())), r => Assert.True(r.AboutCut));
    }

    [Fact]
    public void AMergedEntryTakesTheEventAndItsDescriptionCut()
    {
        Venue("v", "The Tavern").About = new ListingAbout("Standing text", false, []);
        Event(ListingSource.Partake, "p", "Picnic", "Siren Empyreum W16 P20").About = new ListingAbout("Tonight's text", true, []);
        Event(ListingSource.RpEventCalendar, "e", "Gala", "Siren Empyreum W16 P20");

        var row = Assert.Single(Rows(Refreshed(List())));

        Assert.Equal(3, row.Members.Count);
        Assert.Equal(("The Tavern", "Tonight's text", true), (row.Title, row.About, row.AboutCut));
        Assert.NotNull(row.Event);
        Assert.NotNull(row.CalendarEvent);
    }

    [Fact]
    public void AMergedEntryShowsTheAboutOfTheAdListedLongest()
    {
        cache.SeenAd(ListingSource.InGamePartyFinder, "a", "Tavern night Siren Empyreum W16 P20 first", "Siren", Now.AddMinutes(-5));
        cache.SeenAd(ListingSource.InGamePartyFinder, "b", "Tavern night Siren Empyreum W16 P20 second", "Siren", Now.AddMinutes(-30));

        var row = Assert.Single(Rows(Refreshed(List())));

        Assert.Equal(2, row.Members.Count);
        Assert.EndsWith("second", row.About, StringComparison.Ordinal);
    }

    [Fact]
    public void AMergedEntryShowsTheAddressOfAMemberNamingAPlot()
    {
        Venue("v", "The Tavern");
        Ad("a", "Tavern night Siren Empyreum W16 come by, plot 20");

        var row = Assert.Single(Rows(Refreshed(List())));

        Assert.Equal(20, row.Details.Addresses[0].Plot);
    }

    [Fact]
    public void ASingleEventKeepsItsForwarderLink()
    {
        var calendar = Event(ListingSource.RpEventCalendar, "e", "Gala", "Siren Empyreum W16 P20");
        calendar.LinkTexts = ["https://xiv.fyi/gala", "https://gala.example.com"];

        var row = Assert.Single(Rows(Refreshed(List())));

        Assert.Equal(2, row.Details.Links.Count);
    }

    [Fact]
    public void AnAdOpenNowMergesWithOneThatOpenedEarlierWithNoClosingTime()
    {
        // 404 Bar on xivpf, 29 Nov 2026 03:02 UTC: 9pm ET was an hour ago, and neither ad gives a closing time
        const string Bar = "[RP] \ue093\ue08f\ue093 Bar | {0} | \u2605Underground Bar \u2605Bard Band \u2605Pool & Slots\u2605Vibing | 404bar.carrd.co | \ue048Crystal Gob Mist w28p1";
        var now = new DateTimeOffset(2026, 11, 29, 3, 2, 49, TimeSpan.Zero);
        region = TestGazetteer.Instance.TravelRegion("Goblin");
        cache.SeenAd(ListingSource.Xivpf, "210154", string.Format(CultureInfo.InvariantCulture, Bar, "Today @ 9pm ET"), "Goblin", new(2026, 11, 29, 2, 53, 36, TimeSpan.Zero));
        cache.SeenAd(ListingSource.Xivpf, "213533", string.Format(CultureInfo.InvariantCulture, Bar, "OPEN NOW"), "Goblin", new(2026, 11, 29, 2, 53, 46, TimeSpan.Zero));

        var list = List();
        list.Refresh(now);

        // One entry under "Open now", not the row listed twice for its two openings
        var group = Assert.Single(list.Groups);
        Assert.Equal(DayGroupKind.OpenNow, group.Kind);
        var row = Assert.Single(group.Entries).Item;
        Assert.Equal(["210154", "213533"], row.Members.Select(m => m.Listing.Id).Order(StringComparer.Ordinal));
    }
}
