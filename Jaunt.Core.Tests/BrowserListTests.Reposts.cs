using Jaunt.Core.Browser;
using Jaunt.Core.Listings;

namespace Jaunt.Core.Tests;

// A venue re-posting its Party Finder ad under a new listing ID, as seen on xivpf (task 9e4ce81e)
public partial class BrowserListTests
{
    // Shaped on an xivpf ad re-posted 40 minutes before the old one lapsed, closing an hour sooner; text paraphrased
    private const string LateLounge = "Jazz lounge, live music & relaxation 11p-3a EST Cactuar Emp W6 P60";
    private const string EarlyLounge = "Jazz lounge, live music & relaxation 10p-2a EST Cact Emp W6 P60";

    private CachedListing Reposted(ListingSource source, string id, string text, double firstSeenMinutesAgo, double lastSeenMinutesAgo, string poster = "Some Player")
    {
        var key = Blacklist.KeyOf(poster, "Cactuar");
        cache.SeenAd(source, id, text, "Cactuar", Now.AddMinutes(-firstSeenMinutesAgo), poster: key);
        return cache.SeenAd(source, id, text, "Cactuar", Now.AddMinutes(-lastSeenMinutesAgo), poster: key);
    }

    [Theory]
    [InlineData(ListingSource.Xivpf)]
    [InlineData(ListingSource.InGamePartyFinder)]
    public void ARepostedAdShowsOnlyItsNewTimesAndText(ListingSource source)
    {
        // The old ad still counts as listed, and both are at one address at overlapping times
        Reposted(source, "210154", LateLounge, 90, 30);
        Reposted(source, "213533", EarlyLounge, 20, 5);

        var list = Refreshed(List());

        var row = Assert.Single(Rows(list));
        Assert.Equal([(source, "213533")], row.Members.Select(m => m.Key));
        // 10p-2a EST, not until 3a as the old ad said
        var opening = Assert.Single(row.Listed);
        Assert.Equal((new DateTimeOffset(2026, 11, 15, 3, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 11, 15, 7, 0, 0, TimeSpan.Zero)), (opening.Start, opening.End));
        Assert.Contains("10p-2a", row.About, StringComparison.Ordinal);
        Assert.False(list.Lists((source, "210154")));
    }

    [Fact]
    public void AnAdRepostedAtAnotherAddressNoLongerShowsAtTheOldOne()
    {
        Reposted(ListingSource.Xivpf, "1", LateLounge, 90, 30);
        Reposted(ListingSource.Xivpf, "2", "Jazz lounge 10p-2a EST Cactuar Mist W3 P12", 20, 5);

        var row = Assert.Single(Rows(Refreshed(List())));

        Assert.Equal("2", row.Listing.Id);
    }

    [Fact]
    public void TheGamesCopyOfTheNewAdShowsAndTheOldAdDoesNot()
    {
        Reposted(ListingSource.Xivpf, "1", LateLounge, 90, 30);
        Reposted(ListingSource.Xivpf, "2", EarlyLounge, 20, 5);
        Reposted(ListingSource.InGamePartyFinder, "2", EarlyLounge, 10, 1);

        var row = Assert.Single(Rows(Refreshed(List())));

        Assert.Equal([(ListingSource.InGamePartyFinder, "2")], row.Members.Select(m => m.Key));
    }

    [Fact]
    public void AdsFromDifferentPostersAtOneAddressStillMerge()
    {
        // revert-check: not revert-sensitive (guards against replacing too much, which the old code never did)
        Reposted(ListingSource.Xivpf, "1", LateLounge, 90, 30);
        Reposted(ListingSource.Xivpf, "2", EarlyLounge, 20, 5, poster: "Other Player");

        var row = Assert.Single(Rows(Refreshed(List())));

        Assert.Equal(["1", "2"], row.Members.Select(m => m.Listing.Id).Order());
    }
}
