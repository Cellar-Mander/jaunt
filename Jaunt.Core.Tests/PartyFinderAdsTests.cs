using Jaunt.Core.Browser;
using Jaunt.Core.Listings;

namespace Jaunt.Core.Tests;

public class PartyFinderAdsTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 14, 20, 0, 0, TimeSpan.Zero);
    private const int Cooldown = 30;

    private static CachedListing Ad(ListingSource source, string id, double minutesAgo, string? world = "Cerberus") =>
        new() { Source = source, Id = id, LastSeen = Now.AddMinutes(-minutesAgo), ListedOn = world };

    private static ulong? Openable(string? currentDataCentre, params CachedListing[] listings) =>
        PartyFinderAds.Openable(listings, Now, Cooldown, TestGazetteer.Instance, currentDataCentre);

    [Fact]
    public void AnInGameAdSeenRecentlyOpensByItsId() =>
        Assert.Equal(12345UL, Openable("Chaos", Ad(ListingSource.InGamePartyFinder, "12345", 10)));

    [Fact]
    public void AnXivpfAdTheGameNeverSentOpensByTheSameId() =>
        Assert.Equal(987654321UL, Openable("Chaos", Ad(ListingSource.Xivpf, "987654321", 80)));

    [Fact]
    public void AnAdNotSeenForAnHourIsNoLongerListed()
    {
        Assert.Equal(1UL, Openable("Chaos", Ad(ListingSource.InGamePartyFinder, "1", 59)));
        Assert.Null(Openable("Chaos", Ad(ListingSource.InGamePartyFinder, "1", 60)));
    }

    [Fact]
    public void AnXivpfAdStaysListedForTheCooldownLonger()
    {
        Assert.Equal(1UL, Openable("Chaos", Ad(ListingSource.Xivpf, "1", 89)));
        Assert.Null(Openable("Chaos", Ad(ListingSource.Xivpf, "1", 90)));
    }

    [Fact]
    public void AnAdOnAnotherDataCentreCantBeOpened() =>
        Assert.Null(Openable("Light", Ad(ListingSource.InGamePartyFinder, "1", 10)));

    [Theory]
    [InlineData("chaos ")]
    [InlineData(null)]
    public void TheDataCentreMatchesIgnoringCaseAndCountsAsAnyWhenUnknown(string? current) =>
        Assert.Equal(1UL, Openable(current, Ad(ListingSource.InGamePartyFinder, "1", 10)));

    [Theory]
    [InlineData(null)]
    [InlineData("Nowhere")]
    public void AnAdOnAnUnknownWorldCountsAsOnAnyDataCentre(string? world) =>
        Assert.Equal(1UL, Openable("Light", Ad(ListingSource.InGamePartyFinder, "1", 10, world)));

    [Fact]
    public void AnAdCachedWithItsRegionOpensByItsListingId() =>
        Assert.Equal(40604UL, Openable("Chaos", Ad(ListingSource.Xivpf, PartyFinderAds.KeyOf("40604", TestGazetteer.Instance.TravelRegion("Moogle")!), 10)));

    [Fact]
    public void ASpacedWorldStillCountsForItsDataCentre() =>
        Assert.Null(Openable("Light", Ad(ListingSource.InGamePartyFinder, "1", 10, " Cerberus ")));

    [Fact]
    public void TheAdListedLongestIsOpened()
    {
        // The xivpf copy, seen 40 minutes ago, is listed until 50 minutes from now; the in-game one, seen 20 minutes ago, until 40
        var id = Openable("Chaos", Ad(ListingSource.InGamePartyFinder, "1", 20), Ad(ListingSource.Xivpf, "2", 40), Ad(ListingSource.InGamePartyFinder, "3", 30));
        Assert.Equal(2UL, id);
    }

    [Fact]
    public void TheAdListedLongestDecidesEvenWhenItIsElsewhere() =>
        Assert.Null(Openable("Chaos", Ad(ListingSource.InGamePartyFinder, "1", 20), Ad(ListingSource.Xivpf, "2", 10, "Odin")));

    [Fact]
    public void OnATieTheFirstIsOpened() =>
        Assert.Equal(1UL, Openable("Chaos", Ad(ListingSource.InGamePartyFinder, "1", 20), Ad(ListingSource.InGamePartyFinder, "2", 20)));

    [Fact]
    public void OtherSourcesAndIdsThatArentNumbersHaveNoAd()
    {
        Assert.Null(Openable("Chaos"));
        Assert.Null(Openable("Chaos", Ad(ListingSource.Shout, "1", 1), Ad(ListingSource.Partake, "2", 1)));
        Assert.Null(Openable("Chaos", Ad(ListingSource.Xivpf, "-1", 1), Ad(ListingSource.Xivpf, "1 ", 1), Ad(ListingSource.Xivpf, "", 1)));
    }

    [Fact]
    public void AnAdWithABadIdIsSkippedForOneWithAGoodOne() =>
        Assert.Equal(7UL, Openable("Chaos", Ad(ListingSource.Xivpf, "x", 1), Ad(ListingSource.InGamePartyFinder, "7", 50)));

    private static CachedListing Posted(ListingSource source, string id, double firstSeenMinutesAgo, string? poster = "P") =>
        new() { Source = source, Id = id, LastSeen = Now, FirstSeen = Now.AddMinutes(-firstSeenMinutesAgo), Poster = poster };

    [Fact]
    public void APostersNewerAdReplacesTheirOlderOnes()
    {
        var older = Posted(ListingSource.Xivpf, "1", 90);
        var old = Posted(ListingSource.InGamePartyFinder, "2", 60);
        var newer = Posted(ListingSource.Xivpf, "3", 20);

        Assert.Equal([older, old], PartyFinderAds.Replaced([older, newer, old]).OrderBy(l => l.Id));
    }

    [Fact]
    public void TheGameAndXivpfCopiesOfOneAdDontReplaceEachOther()
    {
        var xivpf = Posted(ListingSource.Xivpf, "3", 20);
        var inGame = Posted(ListingSource.InGamePartyFinder, "3", 10);
        var old = Posted(ListingSource.Xivpf, "1", 90);

        Assert.Equal([old], PartyFinderAds.Replaced([xivpf, inGame, old]));
    }

    [Fact]
    public void AdsReplaceOnlyTheirOwnPostersAds()
    {
        var mine = Posted(ListingSource.Xivpf, "1", 90, "P");
        var theirs = Posted(ListingSource.Xivpf, "2", 20, "Q");
        var unknown = Posted(ListingSource.Xivpf, "3", 10, null);

        Assert.Empty(PartyFinderAds.Replaced([mine, theirs, unknown]));
    }

    [Fact]
    public void AnAdWithoutAFirstSightingIsLeftAlone()
    {
        var old = Posted(ListingSource.Xivpf, "1", 90);
        old.FirstSeen = null;
        var newer = Posted(ListingSource.Xivpf, "2", 20);

        Assert.Empty(PartyFinderAds.Replaced([old, newer]));
    }

    [Fact]
    public void AdsFirstSeenAtOnceReplaceNeither() =>
        Assert.Empty(PartyFinderAds.Replaced([Posted(ListingSource.Xivpf, "1", 20), Posted(ListingSource.Xivpf, "2", 20)]));

    [Theory]
    [InlineData(ListingSource.Shout)]
    [InlineData(ListingSource.FfxivVenues)]
    public void OnlyPartyFinderAdsReplaceOrAreReplaced(ListingSource other)
    {
        var ad = Posted(ListingSource.Xivpf, "1", 60);
        var newer = Posted(other, "2", 10);
        var older = Posted(other, "3", 90);

        Assert.Empty(PartyFinderAds.Replaced([ad, newer, older]));
    }
}
