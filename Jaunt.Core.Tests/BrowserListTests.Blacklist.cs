using Jaunt.Core.Browser;
using Jaunt.Core.Listings;

namespace Jaunt.Core.Tests;

// Leaving out ads and shouts from players on the in-game blacklist
public partial class BrowserListTests
{
    private CachedListing Posted(ListingSource source, string id, string name, string world, string text = TavernAd) =>
        cache.SeenAd(source, id, text, "Siren", Now.AddMinutes(-5), poster: Blacklist.KeyOf(name, world));

    [Theory]
    [InlineData(ListingSource.InGamePartyFinder)]
    [InlineData(ListingSource.Xivpf)]
    [InlineData(ListingSource.Shout)]
    public void LeavesOutABlacklistedPlayersAdUntilTheyAreTakenOff(ListingSource source)
    {
        Posted(source, "blocked", "Some Player", "Odin");
        Posted(source, "namesake", "Some Player", "Siren", "Other night Siren Empyreum W16 P21 come by");
        Ad("unknown", "Third night Siren Empyreum W16 P22 come by", source: source);
        var list = Refreshed(List());
        Assert.Equal(3, list.ListingCount);

        blacklist.Set([("Some Player", "Odin")]);
        Assert.True(list.Refresh(Now));

        Assert.Equal((2, 2), (list.ListingCount, list.UnfilteredCount));
        Assert.False(list.Lists((source, "blocked")));
        Assert.True(list.Lists((source, "namesake")));
        Assert.True(list.Lists((source, "unknown")));
        Assert.False(list.Refresh(Now));

        blacklist.Set([]);
        Assert.True(list.Refresh(Now));

        Assert.True(list.Lists((source, "blocked")));
    }

    [Fact]
    public void ABlacklistedPlayersAdIsNotMergedIntoTheVenueAtItsAddress()
    {
        Venue("v", "The Tavern");
        Posted(ListingSource.InGamePartyFinder, "blocked", "Some Player", "Odin", TavernAd + " 18+ twitch.tv/someone");
        blacklist.Set([("Some Player", "Odin")]);

        var row = Assert.Single(Rows(Refreshed(List())));

        Assert.Equal([(ListingSource.FfxivVenues, "v")], row.Members.Select(m => m.Key));
        Assert.Null(row.About);
    }

    [Fact]
    public void NeitherCopyOfABlacklistedPlayersAdShows()
    {
        Posted(ListingSource.InGamePartyFinder, "1", "Some Player", "Odin");
        Posted(ListingSource.Xivpf, "1", "Some Player", "Odin");
        blacklist.Set([("Some Player", "Odin")]);

        Assert.Equal(0, Refreshed(List()).UnfilteredCount);
    }

    [Fact]
    public void TheBlacklistChangingWhileLoggedOutDoesNotKeepTheListStale()
    {
        region = null;
        var list = Refreshed(List());

        blacklist.Set([("Some Player", "Odin")]);

        Assert.True(list.Refresh(Now));
        Assert.False(list.Stale(Now));
    }
}
