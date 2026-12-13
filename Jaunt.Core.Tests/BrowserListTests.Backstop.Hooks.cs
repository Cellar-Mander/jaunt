using Jaunt.Core.Browser;
using Jaunt.Core.Listings;

namespace Jaunt.Core.Tests;

/// <summary>An ad whose address zone or places throw, through the hooks for them: left out of the list, or named with no places.</summary>
public partial class BrowserListTests
{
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
