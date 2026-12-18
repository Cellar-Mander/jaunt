using Jaunt.Core.Browser;
using Jaunt.Core.Listings;
using Jaunt.Core.Text;

namespace Jaunt.Core.Tests;

/// <summary>Listing another region than the character's own (<see cref="RegionFilter"/>); the fixture's character is on Siren.</summary>
public partial class BrowserListTests
{
    private const string LoungeAd = "Lounge night Moogle Empyreum W16 P20 come by";

    private static TravelRegion Of(string world) => TestGazetteer.Instance.TravelRegion(world)!;

    private static string[] Ids(BrowserList list) => [.. Rows(list).Select(r => r.Listing.Id).Order(StringComparer.Ordinal)];

    private static void WarmUp(BrowserList list) =>
        Assert.True(SpinWait.SpinUntil(() => list.WarmStep(Now, 60_000), TimeSpan.FromMinutes(1)));

    [Fact]
    public void ListsOnlyTheRegionPickedThenTheCharactersOwnAgain()
    {
        Ad("siren", TavernAd);
        Ad("moogle", LoungeAd, world: "Moogle");
        Venue("v", "The Tavern", plot: 21);
        var list = Refreshed(List());
        Assert.Equal(["siren", "v"], Ids(list));

        regions.Pick(Of("Moogle"));
        Assert.True(list.Refresh(Now));
        Assert.Equal(["moogle"], Ids(list));
        Assert.False(list.Refresh(Now));

        regions.Reset();
        Assert.True(list.Refresh(Now));
        Assert.Equal(["siren", "v"], Ids(list));
        Assert.Equal(0, configurationSaves);
    }

    [Theory]
    [InlineData(ListingSource.InGamePartyFinder)]
    [InlineData(ListingSource.Xivpf)]
    [InlineData(ListingSource.Shout)]
    public void ListsAnAdInTheRegionOfItsAddressNotTheWorldItIsListedOn(ListingSource source)
    {
        Ad("on-moogle", TavernAd, world: "Moogle", source: source);
        Ad("on-siren", LoungeAd, source: source);
        var list = Refreshed(List());
        Assert.Equal(["on-moogle"], Ids(list));
        Assert.Equal("Siren", Assert.Single(Rows(list)).World);

        regions.Pick(Of("Moogle"));
        list.Refresh(Now);
        Assert.Equal(["on-siren"], Ids(list));
    }

    [Theory]
    [InlineData("Siren", true)]
    [InlineData("Moogle", false)]
    public void OnlyAdsWithAnAddressInTheRegionChangeItsListWhenNoLongerListed(string world, bool changes)
    {
        Ad("a", $"Tavern night {world} Empyreum W16 P20 come by");
        var list = Refreshed(List());
        var unlisted = Schedules.ListedUntil(ListingSource.InGamePartyFinder, Now.AddMinutes(-5), configuration.RefreshCooldownMinutes);
        Assert.Equal(changes, list.Stale(unlisted));

        // Worked out again, from the address parsed before
        list.Invalidate();
        list.Refresh(Now);
        Assert.Equal(changes, list.Stale(unlisted));
    }

    [Fact]
    public void ListsAnAdPutUpAgainWithAnAddressInAnotherRegionThere()
    {
        Ad("a", LoungeAd);
        var list = Refreshed(List());
        Assert.Empty(Ids(list));

        Ad("a", TavernAd);
        list.Refresh(Now);
        Assert.Equal(["a"], Ids(list));
    }

    [Fact]
    public void ParsesAdsPutUpInAnotherRegionApartOnceTheRegionIsWarm()
    {
        var thread = Environment.CurrentManagedThreadId;
        var parsedHere = 0;
        void Count()
        {
            if (Environment.CurrentManagedThreadId == thread)
                parsedHere++;
        }

        var list = new BrowserList(
            cache, TestGazetteer.Instance, TestGamePlaces.Create(), configuration, regions,
            () => blacklist.Players, () => cacheSaves++, () => configurationSaves++, text => text, _ => parseFailures++, TimeZoneInfo.Utc)
        {
            ParseTimes = (text, seen) =>
            {
                Count();
                return Schedules.ParseAd(text, seen);
            },
            ParseDetails = (parser, text, listedOn) =>
            {
                Count();
                return ListingDetails.Parse(parser, text, listedOn);
            },
        };

        // One there as the region was warmed lists straight away
        Ad("warm", TavernAd, world: "Moogle");
        WarmUp(list);
        list.Refresh(Now);
        Assert.Equal(["warm"], Ids(list));

        // A new one lists a rebuild later, parsed apart
        Ad("new", "Lounge night Siren Empyreum W16 P22 come by", world: "Moogle");
        Assert.True(list.Refresh(Now));
        Assert.Equal(["warm"], Ids(list));
        Assert.True(SpinWait.SpinUntil(() => list.Refresh(Now), TimeSpan.FromMinutes(1)));
        Assert.Equal(["new", "warm"], Ids(list));
        Assert.False(list.Refresh(Now));

        // As does one put up again with other text, or seen again on another day
        Ad("new", "Tavern night Siren Empyreum W16 P21 come by", world: "Moogle");
        list.Refresh(Now);
        Assert.True(SpinWait.SpinUntil(() => list.Refresh(Now), TimeSpan.FromMinutes(1)));
        var tomorrow = Now.AddDays(1);
        cache.SeenAd(ListingSource.InGamePartyFinder, "warm", TavernAd, "Moogle", tomorrow.AddMinutes(-5));
        list.Refresh(tomorrow);
        Assert.True(SpinWait.SpinUntil(() => list.Refresh(tomorrow), TimeSpan.FromMinutes(1)));

        Assert.Equal(0, parsedHere);
    }

    [Fact]
    public void AnAdFromAnotherRegionListingNothingIsNotParsedApart()
    {
        // revert-check: not revert-sensitive (kills a surviving mutant: before the change nothing was parsed apart at all)
        cache.SeenAd(ListingSource.InGamePartyFinder, "quiet", TavernAd, "Moogle", Now.AddDays(-2));
        var list = List();
        WarmUp(list);
        list.Refresh(Now);

        list.Invalidate();
        list.Refresh(Now);

        Assert.False(SpinWait.SpinUntil(() => list.Refresh(Now), TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void ParsesAnAdFromAnotherRegionThatFailedApartAsTheListIsWorkedOut()
    {
        var list = new BrowserList(
            cache, TestGazetteer.Instance, TestGamePlaces.Create(), configuration, regions,
            () => blacklist.Players, () => cacheSaves++, () => configurationSaves++, text => text, _ => parseFailures++, TimeZoneInfo.Utc)
        { ParseDetails = DetailsFailingOnBroken };
        WarmUp(list);
        list.Refresh(Now);

        Ad("broken", "Broken " + TavernAd, world: "Moogle");
        list.Refresh(Now);
        Assert.True(SpinWait.SpinUntil(() => list.Refresh(Now), TimeSpan.FromMinutes(1)));

        Assert.Equal(1, parseFailures);
        Assert.False(list.Refresh(Now));
    }

    [Fact]
    public void KeepsTheSelectionOfAnAdWhoseAddressIsInAnotherRegion()
    {
        Ad("on-siren", LoungeAd);
        (configuration.SelectedSource, configuration.SelectedId) = (ListingSource.InGamePartyFinder, "on-siren");
        var list = Refreshed(List());

        Assert.Equal((ListingSource.InGamePartyFinder, "on-siren"), list.SelectedKey);
        Assert.False(list.Lists((ListingSource.InGamePartyFinder, "on-siren")));
    }

    [Fact]
    public void SaysWhichRebuildsListAnotherRegion()
    {
        Ad("siren", TavernAd);
        var list = Refreshed(List());
        Ad("siren2", TavernAd + " again");
        Assert.True(list.Refresh(Now));
        Assert.False(list.ListedAnotherRegion);

        regions.Pick(Of("Moogle"));
        Assert.True(list.Refresh(Now));
        Assert.True(list.ListedAnotherRegion);

        Assert.True(list.Refresh(Now.AddDays(30)));
        Assert.False(list.ListedAnotherRegion);

        regions.Reset();
        Assert.True(list.Refresh(Now));
        Assert.True(list.ListedAnotherRegion);
    }

    [Fact]
    public void LoggingOutAndInListsAnotherRegion()
    {
        // revert-check: not revert-sensitive (kills a surviving mutant: pins existing behaviour)
        Ad("siren", TavernAd);
        (configuration.SelectedSource, configuration.SelectedId) = (ListingSource.InGamePartyFinder, "siren");
        var list = Refreshed(List());
        Assert.True(list.ListedAnotherRegion);

        region = null;
        Assert.True(list.Refresh(Now));
        Assert.True(list.ListedAnotherRegion);
        Assert.Equal((ListingSource.InGamePartyFinder, "siren"), list.SelectedKey);

        region = Of("Moogle");
        Assert.True(list.Refresh(Now));
        Assert.True(list.ListedAnotherRegion);
    }

    [Fact]
    public void ReadsTimesInThePickedRegionsZone()
    {
        // 23:00 with no zone: New York's is 04:00 UTC on the 15th, Tokyo's 14:00 UTC
        Ad("siren", "Tavern night Siren Empyreum W16 P20 opens 23:00");
        Ad("tonberry", "Tavern night Tonberry Empyreum W16 P20 opens 23:00", world: "Tonberry");
        var list = Refreshed(List());
        Assert.Equal(new DateTimeOffset(2026, 11, 15, 4, 0, 0, TimeSpan.Zero), Assert.Single(Rows(list)).Listed[0].Start);

        regions.Pick(Of("Tonberry"));
        list.Refresh(Now);

        Assert.Equal(14, Assert.Single(Rows(list)).Listed[0].Start!.Value.UtcDateTime.Hour);
    }

    [Theory]
    [InlineData(ListingSource.InGamePartyFinder, "siren")]
    [InlineData(ListingSource.FfxivVenues, "v")]
    [InlineData(ListingSource.RpEventCalendar, "e")]
    public void KeepsTheSelectionWhileAnotherRegionIsListed(ListingSource source, string id)
    {
        // revert-check: not revert-sensitive (kills a surviving mutant: pins existing behaviour)
        Ad("siren", TavernAd);
        Venue("v", "The Tavern", plot: 21);
        Event(ListingSource.RpEventCalendar, "e", "Gala", "Siren Empyreum W16 P30");
        (configuration.SelectedSource, configuration.SelectedId) = (source, id);
        var list = Refreshed(List());

        regions.Pick(Of("Moogle"));
        list.Refresh(Now);
        Assert.Equal((source, id), list.SelectedKey);
        Assert.False(list.Lists((source, id)));

        regions.Pick(Of("Siren"));
        list.Refresh(Now);
        Assert.True(list.Lists((source, id)));
    }

    [Fact]
    public void KeepsTheSelectionOfAListingMergedIntoAnEntry()
    {
        Ad("a", TavernAd);
        Ad("b", TavernAd, source: ListingSource.Shout);

        foreach (var key in new[] { (ListingSource.InGamePartyFinder, "a"), (ListingSource.Shout, "b") })
        {
            (configuration.SelectedSource, configuration.SelectedId) = key;
            Assert.Equal(key, Refreshed(List()).SelectedKey);
        }
    }

    [Fact]
    public void ForgetsASelectionInTheRegionThatNoLongerLists()
    {
        Ad("no-address", "Tavern night come by, all welcome");
        (configuration.SelectedSource, configuration.SelectedId) = (ListingSource.InGamePartyFinder, "no-address");

        Assert.Null(Refreshed(List()).SelectedKey);
    }

    [Fact]
    public void ForgetsASelectionOnAWorldInNoRegion()
    {
        // revert-check: not revert-sensitive (its ad names no world, so its address is in no region by either rule)
        Ad("nowhere", "Tavern night Empyreum W16 P20 come by", world: "Nowhere");
        (configuration.SelectedSource, configuration.SelectedId) = (ListingSource.InGamePartyFinder, "nowhere");

        Assert.Null(Refreshed(List()).SelectedKey);
    }

    [Fact]
    public void WarmsEachRegionPickedWhileTheLastListStays()
    {
        Ad("siren", TavernAd);
        Ad("moogle", LoungeAd, world: "Moogle");
        var list = List();
        Assert.False(list.Built);
        WarmUp(list);
        list.Refresh(Now);
        Assert.True(list.Warmed);

        regions.Pick(Of("Moogle"));
        Assert.False(list.Warmed);
        Assert.True(list.Built);
        WarmUp(list);
        Assert.True(list.Warmed);
        list.Refresh(Now);
        Assert.Equal(["moogle"], Ids(list));

        // Listings fetched meanwhile aren't parsed, so going back warms again
        regions.Reset();
        Assert.False(list.Warmed);
        Assert.Equal(0, parseFailures);
    }

    [Fact]
    public void ARegionPickedWhileAnotherWarmsIsWarmedInstead()
    {
        Ad("siren", TavernAd);
        Ad("moogle", LoungeAd, world: "Moogle");
        var list = List();
        Assert.False(list.WarmStep(Now, 60_000));

        regions.Pick(Of("Moogle"));
        WarmUp(list);

        Assert.True(list.Warmed);
        regions.Reset();
        Assert.False(list.Warmed);
    }

    [Fact]
    public void LoggedOutThereIsNothingToWarm()
    {
        region = null;
        var list = List();

        Assert.True(list.Warmed);
        Assert.True(list.WarmStep(Now, 60_000));
        Assert.False(Refreshed(list).Built);
    }

    [Fact]
    public void MarksAVenueVisitedWhileAnotherRegionIsListed()
    {
        Venue("v", "The Tavern");
        regions.Pick(Of("Moogle"));
        var list = List();
        WarmUp(list);
        list.Refresh(Now);
        var visits = new AutoVisits();
        visits.At(new AddressKey("SIREN", District.Empyreum, 16, 20, null, false));

        Assert.False(list.CheckVisits(visits, Now));
        Assert.False(list.Warmed);
        WarmUp(list);
        Assert.True(list.CheckVisits(visits, Now));

        Assert.Equal(1, cacheSaves);
        Assert.Empty(Rows(list));
        regions.Reset();
        list.Refresh(Now);
        var row = Assert.Single(Rows(list));
        Assert.True(EntryMarks.Has(row.Marks, row.Place, EntryMark.Visited));
    }

    [Fact]
    public void ChecksVisitsAgainstListingsSeenSinceInAnotherRegion()
    {
        regions.Pick(Of("Moogle"));
        var list = List();
        WarmUp(list);
        list.Refresh(Now);
        var visits = new AutoVisits();
        visits.At(new AddressKey("SIREN", District.Empyreum, 16, 20, null, false));
        list.CheckVisits(visits, Now);
        WarmUp(list);
        Assert.True(list.CheckVisits(visits, Now));
        Assert.Equal(0, cacheSaves);

        Venue("v", "The Tavern");
        Assert.True(list.CheckVisits(visits, Now));

        Assert.Equal(1, cacheSaves);
    }

    [Fact]
    public void PickingARegionLeavesMarksWithTheVenuesInTheOthers()
    {
        Ad("siren", TavernAd + " tavern.carrd.co");
        Ad("moogle", LoungeAd + " tavern.carrd.co", world: "Moogle");
        var list = Refreshed(List());
        var row = Assert.Single(Rows(list));
        var place = row.Place;
        EntryMarks.Toggle(cache, row.Marks, ref place, EntryMark.Favourite);

        regions.Pick(Of("Moogle"));
        list.Refresh(Now);
        Assert.Null(Assert.Single(Rows(list)).Place);

        regions.Reset();
        list.Refresh(Now);
        Assert.True(Assert.Single(Rows(list)).Place?.Favourite);
    }

    [Theory]
    [InlineData("Siren", false)]
    [InlineData("Moogle", false)]
    [InlineData("Bismarck", false)]
    [InlineData("Tonberry", true)]
    public void SaysWhichAddressesTheCharacterCannotTravelTo(string world, bool outOfReach)
    {
        Ad("a", $"Tavern night {world} Empyreum W16 P20 come by", world);
        regions.Pick(Of(world));

        Assert.Equal(outOfReach, Detail().OutOfReach);
    }
}
