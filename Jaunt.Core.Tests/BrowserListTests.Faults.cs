using System.Collections.Concurrent;
using Jaunt.Core.Browser;
using Jaunt.Core.Listings;
using Jaunt.Core.Text;

namespace Jaunt.Core.Tests;

/// <summary>An ad, event or venue a parser throws on, which is listed without what failed, or left out, while every other listing still fills the list.</summary>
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
    private static RpEventCalendar.Shown EventFailingOnBroken(CachedListing listing, AddressParser parser) =>
        listing.Id == "broken" ? throw new InvalidOperationException("planted") : RpEventCalendar.Show(listing, parser);

    private static FfxivVenues.Shown VenueFailingOnBroken(CachedListing listing, Gazetteer gazetteer) =>
        listing.Id == "broken" ? throw new InvalidOperationException("planted") : FfxivVenues.Show(listing, gazetteer);

    [Fact]
    public void TitlesAnAdWhoseTitleFailsByItsFirstLineAndListsTheOthers()
    {
        var titleFailures = 0;
        var titled = new ListingCache
        {
            Parser = TestGazetteer.Parser,
            TitleAd = (text, parser, listedOn, seen) => text.Text.StartsWith("Broken", StringComparison.Ordinal)
                ? throw new InvalidOperationException("planted")
                : ListingDetails.Title(text, parser, listedOn, seen),
            TitleFailed = _ => titleFailures++,
        };
        titled.SeenAd(ListingSource.InGamePartyFinder, "before", TavernAd, "Siren", Now.AddMinutes(-5));
        titled.SeenAd(ListingSource.InGamePartyFinder, "broken", BrokenAd + "\nAll welcome", "Siren", Now.AddMinutes(-5));
        titled.SeenAd(ListingSource.InGamePartyFinder, "after", "Lounge night Siren Empyreum W16 P22 come by", "Siren", Now.AddMinutes(-5));
        var list = Refreshed(new BrowserList(
            titled, TestGazetteer.Instance, TestGamePlaces.Create(), configuration, regions,
            () => blacklist.Players, () => cacheSaves++, () => configurationSaves++, text => text, _ => parseFailures++, TimeZoneInfo.Utc));

        var titles = Rows(list).ToDictionary(r => r.Listing.Id, r => r.Title);
        Assert.Equal(ListingDetails.Title(PartyFinderText.Normalise(TavernAd), TestGazetteer.Parser, "Siren", DateOnly.FromDateTime(Now.UtcDateTime)), titles["before"]);
        Assert.NotEqual(TavernAd, titles["before"]);
        // Its first line whole, as an ad with no name found in it
        Assert.Equal(BrokenAd, titles["broken"]);
        Assert.Equal(3, titles.Count);
        Assert.Equal(1, titleFailures);

        // Told once per text, not on every rebuild
        list.Invalidate();
        Assert.True(list.Refresh(Now));
        Assert.Equal(BrokenAd, titled.Find(ListingSource.InGamePartyFinder, "broken")!.Title);
        Assert.Equal(1, titleFailures);
    }

    [Fact]
    public void ListsAnEventWhoseLocationFailsWithItAsTextAndTheOthersAsUsual()
    {
        Event(ListingSource.RpEventCalendar, "before", "Gala", "Empyreum W16 P20");
        Event(ListingSource.RpEventCalendar, "broken", "Ball", "Empyreum W16 P21");
        Event(ListingSource.RpEventCalendar, "after", "Fete", "Empyreum W16 P22");
        var list = Refreshed(new BrowserList(
            cache, TestGazetteer.Instance, TestGamePlaces.Create(), configuration, regions,
            () => blacklist.Players, () => cacheSaves++, () => configurationSaves++, text => text, _ => parseFailures++, TimeZoneInfo.Utc)
        { ShowEvent = EventFailingOnBroken });

        Assert.Equal(["after", "before", "broken"], Ids(list));
        var rows = Rows(list).ToDictionary(r => r.Listing.Id);
        Assert.Equal(22, rows["after"].Details.Addresses[0].Plot);
        // As an event in the open world: no address, its location shown as text
        Assert.Empty(rows["broken"].Details.Addresses);
        Assert.Equal("Empyreum W16 P21", rows["broken"].CalendarEvent!.Location);
        Assert.Equal("Ball", rows["broken"].Title);
        Assert.Equal(1, parseFailures);

        list.Invalidate();
        Assert.True(list.Refresh(Now));
        Assert.Equal(3, Ids(list).Length);
        Assert.Equal(1, parseFailures);
    }

    [Fact]
    public void LeavesOutAVenueWhoseAddressFailsAndListsTheOthers()
    {
        Venue("before", "Tavern", plot: 20);
        Venue("broken", "Lounge", plot: 21);
        Venue("after", "Club", plot: 22);
        var list = Refreshed(new BrowserList(
            cache, TestGazetteer.Instance, TestGamePlaces.Create(), configuration, regions,
            () => blacklist.Players, () => cacheSaves++, () => configurationSaves++, text => text, _ => parseFailures++, TimeZoneInfo.Utc)
        { ShowVenue = VenueFailingOnBroken });

        // With no address it has nowhere to be listed
        Assert.Equal(["after", "before"], Ids(list));
        Assert.Equal(1, parseFailures);

        list.Invalidate();
        Assert.True(list.Refresh(Now));
        Assert.Equal(1, parseFailures);
    }
}
