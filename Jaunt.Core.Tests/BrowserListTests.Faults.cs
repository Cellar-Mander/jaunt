using System.Collections.Concurrent;
using Jaunt.Core.Browser;
using Jaunt.Core.Listings;
using Jaunt.Core.Text;

namespace Jaunt.Core.Tests;

/// <summary>An ad a parser throws on, which is listed without what failed while every other ad still fills the list.</summary>
public partial class BrowserListTests
{
    private const string BrokenAd = "Broken night Siren Empyreum W16 P21 come by";

    // Times and details each parsed per ad id, by the warm-up's parse and by the list
    private readonly ConcurrentDictionary<string, int> timesParsed = new(StringComparer.Ordinal);

    private void AdsAroundABrokenOne()
    {
        Ad("before", TavernAd);
        Ad("broken", BrokenAd);
        Ad("after", "Lounge night Siren Empyreum W16 P22 come by");
    }

    private IReadOnlyList<OpeningTime> TimesFailingOnBroken(NormalisedText text, DateTimeOffset seen)
    {
        timesParsed.AddOrUpdate(text.Text.Split(' ')[0], 1, (_, n) => n + 1);
        return text.Text.StartsWith("Broken", StringComparison.Ordinal)
            ? throw new InvalidOperationException("planted")
            : Schedules.ParseAd(text, seen);
    }

    private static ListingDetails DetailsFailingOnBroken(AddressParser parser, NormalisedText text, string? listedOn) =>
        text.Text.StartsWith("Broken", StringComparison.Ordinal)
            ? throw new InvalidOperationException("planted")
            : ListingDetails.Parse(parser, text, listedOn);

    [Fact]
    public void ListsAnAdWhoseTimesFailWithNoTimesAndTheOthersAsUsual()
    {
        AdsAroundABrokenOne();
        var list = Refreshed(new BrowserList(
            cache, TestGazetteer.Instance, TestGamePlaces.Create(), configuration, regions,
            () => blacklist.Players, () => cacheSaves++, () => configurationSaves++, text => text, _ => parseFailures++, TimeZoneInfo.Utc)
        { ParseTimes = TimesFailingOnBroken });

        Assert.Equal(["after", "before", "broken"], Ids(list));
        // No times: open while it is listed, as an ad that states none
        var broken = Rows(list).Single(r => r.Listing.Id == "broken");
        Assert.Equal([new Occurrence(null, null)], broken.Schedule.Occurrences);
        Assert.Equal(21, broken.Details.Addresses[0].Plot);
        Assert.Equal(1, parseFailures);

        // Told once per text, not on every rebuild
        list.Invalidate();
        Assert.True(list.Refresh(Now));
        Assert.Equal(3, Ids(list).Length);
        Assert.Equal(1, parseFailures);
    }

    [Fact]
    public void LeavesOutAnAdWhoseAddressesFailAndListsTheOthers()
    {
        AdsAroundABrokenOne();
        var list = Refreshed(new BrowserList(
            cache, TestGazetteer.Instance, TestGamePlaces.Create(), configuration, regions,
            () => blacklist.Players, () => cacheSaves++, () => configurationSaves++, text => text, _ => parseFailures++, TimeZoneInfo.Utc)
        { ParseDetails = DetailsFailingOnBroken });

        // With no address it has nowhere to be listed
        Assert.Equal(["after", "before"], Ids(list));
        Assert.Equal(1, parseFailures);

        list.Invalidate();
        Assert.True(list.Refresh(Now));
        Assert.Equal(1, parseFailures);
    }

    [Fact]
    public void WarmsTheOtherAdsWhenOneFailsInTheParseAhead()
    {
        AdsAroundABrokenOne();
        var list = new BrowserList(
            cache, TestGazetteer.Instance, TestGamePlaces.Create(), configuration, regions,
            () => blacklist.Players, () => cacheSaves++, () => configurationSaves++, text => text, _ => parseFailures++, TimeZoneInfo.Utc)
        { ParseTimes = TimesFailingOnBroken };

        WarmUp(list);
        Assert.True(list.Refresh(Now));

        Assert.Equal(["after", "before", "broken"], Ids(list));
        // The others' times parsed ahead are used, and only the broken ad is parsed again, and told of once
        Assert.Equal(1, timesParsed["Tavern"]);
        Assert.Equal(1, timesParsed["Lounge"]);
        Assert.Equal(2, timesParsed["Broken"]);
        Assert.Equal(1, parseFailures);
    }
}
