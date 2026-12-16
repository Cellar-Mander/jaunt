using Jaunt.Core.Browser;
using Jaunt.Core.Listings;

namespace Jaunt.Core.Tests;

public class PartyFinderAdsTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 14, 20, 0, 0, TimeSpan.Zero);
    private const int Cooldown = 30;

    private static CachedListing Ad(ListingSource source, string id, double minutesAgo, string? world = "Cerberus") =>
        new() { Source = source, Id = id, LastSeen = Now.AddMinutes(-minutesAgo), ListedOn = world };

    private static ulong? Openable(string? currentWorld, params CachedListing[] listings) =>
        PartyFinderAds.Openable(listings, Now, Cooldown, TestGazetteer.Instance, TestGazetteer.Instance.TravelRegion(currentWorld));

    [Fact]
    public void AnInGameAdSeenRecentlyOpensByItsId() =>
        Assert.Equal(12345UL, Openable("Moogle", Ad(ListingSource.InGamePartyFinder, "12345", 10)));

    [Fact]
    public void AnXivpfAdTheGameNeverSentOpensByTheSameId() =>
        Assert.Equal(987654321UL, Openable("Moogle", Ad(ListingSource.Xivpf, "987654321", 80)));

    [Fact]
    public void AnAdNotSeenForAnHourIsNoLongerListed()
    {
        Assert.Equal(1UL, Openable("Moogle", Ad(ListingSource.InGamePartyFinder, "1", 59)));
        Assert.Null(Openable("Moogle", Ad(ListingSource.InGamePartyFinder, "1", 60)));
    }

    [Fact]
    public void AnXivpfAdStaysListedForTheCooldownLonger()
    {
        Assert.Equal(1UL, Openable("Moogle", Ad(ListingSource.Xivpf, "1", 89)));
        Assert.Null(Openable("Moogle", Ad(ListingSource.Xivpf, "1", 90)));
    }

    [Theory]
    [InlineData("Cerberus", 1UL)]
    [InlineData("Lich", 1UL)] // another data centre in the region
    [InlineData("Siren", null)]
    [InlineData("Bismarck", null)] // travelled to Oceania
    [InlineData(null, 1UL)] // unknown, so any
    public void AnAdOpensFromAnyDataCentreInItsRegion(string? current, ulong? opened) =>
        Assert.Equal(opened, Openable(current, Ad(ListingSource.InGamePartyFinder, "1", 10)));

    [Theory]
    [InlineData(null)]
    [InlineData("Nowhere")]
    public void AnAdOnAnUnknownWorldCountsAsInAnyRegion(string? world) =>
        Assert.Equal(1UL, Openable("Siren", Ad(ListingSource.InGamePartyFinder, "1", 10, world)));

    [Fact]
    public void AnAdCachedWithItsRegionOpensByItsListingId() =>
        Assert.Equal(40604UL, Openable("Moogle", Ad(ListingSource.Xivpf, PartyFinderAds.KeyOf("40604", TestGazetteer.Instance.TravelRegion("Moogle")!), 10)));

    [Fact]
    public void ASpacedWorldStillCountsForItsRegion() =>
        Assert.Null(Openable("Siren", Ad(ListingSource.InGamePartyFinder, "1", 10, " Cerberus ")));

    [Fact]
    public void TheAdListedLongestIsOpened()
    {
        // The xivpf copy, seen 40 minutes ago, is listed until 50 minutes from now; the in-game one, seen 20 minutes ago, until 40
        var id = Openable("Moogle", Ad(ListingSource.InGamePartyFinder, "1", 20), Ad(ListingSource.Xivpf, "2", 40), Ad(ListingSource.InGamePartyFinder, "3", 30));
        Assert.Equal(2UL, id);
    }

    [Fact]
    public void TheAdListedLongestDecidesEvenWhenItIsElsewhere() =>
        Assert.Null(Openable("Moogle", Ad(ListingSource.InGamePartyFinder, "1", 20), Ad(ListingSource.Xivpf, "2", 10, "Siren")));

    [Fact]
    public void OnATieTheFirstIsOpened() =>
        Assert.Equal(1UL, Openable("Moogle", Ad(ListingSource.InGamePartyFinder, "1", 20), Ad(ListingSource.InGamePartyFinder, "2", 20)));

    [Fact]
    public void OtherSourcesAndIdsThatArentNumbersHaveNoAd()
    {
        Assert.Null(Openable("Moogle"));
        Assert.Null(Openable("Moogle", Ad(ListingSource.Shout, "1", 1), Ad(ListingSource.Partake, "2", 1)));
        Assert.Null(Openable("Moogle", Ad(ListingSource.Xivpf, "-1", 1), Ad(ListingSource.Xivpf, "1 ", 1), Ad(ListingSource.Xivpf, "", 1)));
    }

    [Fact]
    public void AnAdWithABadIdIsSkippedForOneWithAGoodOne() =>
        Assert.Equal(7UL, Openable("Moogle", Ad(ListingSource.Xivpf, "x", 1), Ad(ListingSource.InGamePartyFinder, "7", 50)));

    private static CachedListing Posted(ListingSource source, string id, double firstSeenMinutesAgo, string? poster = "P", double lastSeenMinutesAgo = 0) =>
        new() { Source = source, Id = id, LastSeen = Now.AddMinutes(-lastSeenMinutesAgo), FirstSeen = Now.AddMinutes(-firstSeenMinutesAgo), Poster = poster };

    [Fact]
    public void APostersNewerAdReplacesTheirOlderOnes()
    {
        var older = Posted(ListingSource.Xivpf, "1", 90);
        var old = Posted(ListingSource.InGamePartyFinder, "2", 60);
        var newer = Posted(ListingSource.Xivpf, "3", 20);

        Assert.Equal([older, old], PartyFinderAds.Replaced([older, newer, old], Cooldown).OrderBy(l => l.Id));
    }

    [Fact]
    public void TheGameAndXivpfCopiesOfOneAdDontReplaceEachOther()
    {
        var xivpf = Posted(ListingSource.Xivpf, "3", 20);
        var inGame = Posted(ListingSource.InGamePartyFinder, "3", 10);
        var old = Posted(ListingSource.Xivpf, "1", 90);

        Assert.Equal([old], PartyFinderAds.Replaced([xivpf, inGame, old], Cooldown));
    }

    [Fact]
    public void AdsReplaceOnlyTheirOwnPostersAds()
    {
        var mine = Posted(ListingSource.Xivpf, "1", 90, "P");
        var theirs = Posted(ListingSource.Xivpf, "2", 20, "Q");
        var unknown = Posted(ListingSource.Xivpf, "3", 10, null);

        Assert.Empty(PartyFinderAds.Replaced([mine, theirs, unknown], Cooldown));
    }

    [Fact]
    public void AnAdWithoutAFirstSightingIsLeftAlone()
    {
        var old = Posted(ListingSource.Xivpf, "1", 90);
        old.FirstSeen = null;
        var newer = Posted(ListingSource.Xivpf, "2", 20);

        Assert.Empty(PartyFinderAds.Replaced([old, newer], Cooldown));
    }

    [Fact]
    public void AdsFirstSeenAtOnceReplaceNeither() =>
        Assert.Empty(PartyFinderAds.Replaced([Posted(ListingSource.Xivpf, "1", 20), Posted(ListingSource.Xivpf, "2", 20)], Cooldown));

    [Theory]
    [InlineData(ListingSource.Shout)]
    [InlineData(ListingSource.FfxivVenues)]
    public void OnlyPartyFinderAdsReplaceOrAreReplaced(ListingSource other)
    {
        var ad = Posted(ListingSource.Xivpf, "1", 60);
        var newer = Posted(other, "2", 10);
        var older = Posted(other, "3", 90);

        Assert.Empty(PartyFinderAds.Replaced([ad, newer, older], Cooldown));
    }

    [Theory]
    // An in-game ad counts as listed for an hour after it was last seen, an xivpf ad for the cooldown longer
    [InlineData(ListingSource.InGamePartyFinder, 59, true)]
    [InlineData(ListingSource.InGamePartyFinder, 60, false)]
    [InlineData(ListingSource.Xivpf, 89, true)]
    [InlineData(ListingSource.Xivpf, 90, false)]
    public void OnlyAnAdStillListedWhenTheNextOneCameIsReplaced(ListingSource source, double minutesBeforeNext, bool replaced)
    {
        // The older ad was last seen minutesBeforeNext before the next ad was first seen, 10 minutes ago
        var old = Posted(source, "1", 300, lastSeenMinutesAgo: 10 + minutesBeforeNext);
        var next = Posted(ListingSource.Xivpf, "2", 10);

        Assert.Equal(replaced, PartyFinderAds.Replaced([old, next], Cooldown).Contains(old));
    }

    [Fact]
    public void AnAdThatLapsedBeforeItsPostersNextKeepsItsOpeningsEvenAfterLaterReposts()
    {
        // An ad for an event days ahead, then the poster's ads for other nights: first a re-post, then a later one
        var announced = Posted(ListingSource.Xivpf, "1", 3000, lastSeenMinutesAgo: 2900);
        var reposted = Posted(ListingSource.Xivpf, "2", 200, lastSeenMinutesAgo: 150);
        var latest = Posted(ListingSource.Xivpf, "3", 160);

        Assert.Equal([reposted], PartyFinderAds.Replaced([latest, announced, reposted], Cooldown));
    }
}
