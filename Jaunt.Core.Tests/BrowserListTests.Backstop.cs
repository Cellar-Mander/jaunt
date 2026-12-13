using Jaunt.Core.Browser;
using Jaunt.Core.Listings;
using Jaunt.Core.Text;

namespace Jaunt.Core.Tests;

/// <summary>A listing whose row, address zone or entry throws past the finer guards, which is left out, told of once, while every other listing still fills the list.</summary>
public partial class BrowserListTests
{
    private BrowserList ListFolding(Func<string, string> fold) => new(
        cache, TestGazetteer.Instance, TestGamePlaces.Create(), configuration, regions,
        () => blacklist.Players, () => cacheSaves++, () => configurationSaves++, fold, _ => parseFailures++, TimeZoneInfo.Utc);

    // Fold reads an ad's text for About while its row is worked out
    private static string FoldFailingOnBrokenAd(string text) =>
        string.Equals(text, BrokenAd, StringComparison.Ordinal) ? throw new InvalidOperationException("planted") : text;

    [Fact]
    public void LeavesOutAnAdWhoseRowThrowsAndListsTheOthers()
    {
        AdsAroundABrokenOne();
        var list = ListFolding(FoldFailingOnBrokenAd);

        // Warming works the row out too, and leaves telling of it to the list
        Assert.True(SpinWait.SpinUntil(() => list.WarmStep(Now, 60_000), TimeSpan.FromMinutes(1)));
        Assert.Equal(0, parseFailures);
        list.Refresh(Now);

        Assert.Equal(["after", "before"], Ids(list));
        Assert.Equal(1, parseFailures);

        // Told once while it goes on failing, not on every rebuild
        list.Invalidate();
        Assert.True(list.Refresh(Now));
        Assert.Equal(["after", "before"], Ids(list));
        Assert.Equal(1, parseFailures);
    }

    [Fact]
    public void TellsOfAnAdWhoseRowThrowsAgainAfterItWasListed()
    {
        AdsAroundABrokenOne();
        var list = Refreshed(ListFolding(FoldFailingOnBrokenAd));
        Assert.Equal(1, parseFailures);

        Ad("broken", "Mended night Siren Empyreum W16 P21 come by");
        Assert.True(list.Refresh(Now));
        Assert.Equal(["after", "before", "broken"], Ids(list));

        Ad("broken", BrokenAd);
        Assert.True(list.Refresh(Now));
        Assert.Equal(["after", "before"], Ids(list));
        Assert.Equal(2, parseFailures);
    }

    [Fact]
    public void LeavesOutAnAdWhoseAddressZoneThrowsAndListsTheOthers()
    {
        // The event starts at 7pm UTC, the time the ad states with no zone, so the ad's zone is read from it
        Event(ListingSource.Partake, "gala", "Gala", "Siren Empyreum W16 P21");
        Ad("broken", "Broken night 7pm Siren Empyreum W16 P21 come by");
        Ad("after", "Lounge night Siren Empyreum W16 P22 come by");
        var list = Refreshed(new BrowserList(
            cache, TestGazetteer.Instance, TestGamePlaces.Create(), configuration, regions,
            () => blacklist.Players, () => cacheSaves++, () => configurationSaves++, text => text, _ => parseFailures++, TimeZoneInfo.Utc)
        { UnstatedZone = (_, _, _, _) => throw new InvalidOperationException("planted") });

        Assert.Equal(["after", "gala"], Rows(list).SelectMany(r => r.Members).Select(m => m.Listing.Id).Order(StringComparer.Ordinal));
        Assert.Equal(1, parseFailures);

        list.Invalidate();
        Assert.True(list.Refresh(Now));
        Assert.Equal(2, Rows(list).Count);
        Assert.Equal(1, parseFailures);
    }

    [Fact]
    public void LeavesOutAnEntryWhoseSearchFieldsThrowAndListsTheOthers()
    {
        // Fold reads a title only once the listings are merged, for search
        Venue("before", "Tavern", plot: 20);
        Venue("broken", "Broken lounge", plot: 21);
        Venue("after", "Club", plot: 22);
        var list = Refreshed(ListFolding(text =>
            string.Equals(text, "Broken lounge", StringComparison.Ordinal) ? throw new InvalidOperationException("planted") : text));

        Assert.Equal(["after", "before"], Ids(list));
        Assert.Equal(1, parseFailures);

        list.Invalidate();
        Assert.True(list.Refresh(Now));
        Assert.Equal(["after", "before"], Ids(list));
        Assert.Equal(1, parseFailures);
    }

    [Fact]
    public void DetailsAnAdWhosePlacesThrowWithItsAddressesAlone()
    {
        Ad("a", "Tavern night Empyreum W16 P20 then on to Limsa X 9.2 Y 10.8");
        var list = Refreshed(new BrowserList(
            cache, TestGazetteer.Instance, TestGamePlaces.Create(), configuration, regions,
            () => blacklist.Players, () => cacheSaves++, () => configurationSaves++, text => text, _ => parseFailures++, TimeZoneInfo.Utc)
        { PlacesInAd = (_, _, _) => throw new InvalidOperationException("planted") });

        var view = list.DetailOf(Assert.Single(Rows(list)), Now, Locale, "Aether");

        var line = Assert.Single(view.Addresses);
        Assert.NotNull(line.Address);
        Assert.False(view.LocationPlaced);
        Assert.Equal(1, parseFailures);
    }
}
