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
    private static RpEventCalendar.Shown EventFailingOnBroken(CachedListing listing, AddressParser parser, Forwarders? forwards) =>
        listing.Id == "broken" ? throw new InvalidOperationException("planted") : RpEventCalendar.Show(listing, parser, forwards);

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
            TextFailed = _ => titleFailures++,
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
    public void ListsAnEventWhoseShowFailsAsSentAndTheOthersAsUsual()
    {
        Event(ListingSource.RpEventCalendar, "before", "Gala", "Empyreum W16 P20");
        var broken = Event(ListingSource.RpEventCalendar, "broken", "[M] Ball", " Empyreum W16 P21 ");
        broken.Rating = " Teen ";
        broken.LinkTexts = ["https://example.com/ball"];
        Event(ListingSource.RpEventCalendar, "after", "Fete", "Empyreum W16 P22");
        var list = Refreshed(new BrowserList(
            cache, TestGazetteer.Instance, TestGamePlaces.Create(), configuration, regions,
            () => blacklist.Players, () => cacheSaves++, () => configurationSaves++, text => text, _ => parseFailures++, TimeZoneInfo.Utc)
        { ShowEvent = EventFailingOnBroken });

        Assert.Equal(["after", "before", "broken"], Ids(list));
        var rows = Rows(list).ToDictionary(r => r.Listing.Id);
        Assert.Equal(22, rows["after"].Details.Addresses[0].Plot);
        // As an event in the open world, read by no parser: no address, its location shown as text, its title
        // and rating as sent and no links, so a rating tag or link that fails can't fail again
        Assert.Empty(rows["broken"].Details.Addresses);
        Assert.Equal("Empyreum W16 P21", rows["broken"].CalendarEvent!.Location);
        Assert.Equal("[M] Ball", rows["broken"].Title);
        Assert.Equal("Teen", rows["broken"].CalendarEvent!.Rating);
        Assert.Empty(rows["broken"].CalendarEvent!.Links);
        Assert.Empty(rows["broken"].Details.Links);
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

    [Fact]
    public void ReadsAnAdWhoseTextFailsToNormaliseAsSentAndListsTheOthers()
    {
        var textFailures = 0;
        var failing = new ListingCache
        {
            Parser = TestGazetteer.Parser,
            NormaliseAd = text => text.StartsWith("Broken", StringComparison.Ordinal)
                ? throw new InvalidOperationException("planted")
                : PartyFinderText.Normalise(text),
            TextFailed = _ => textFailures++,
        };
        // The glyph normalising would decode, which the text as sent keeps
        const string broken = "Broken night Siren Empyreum W16 P21 \uE040 come by";
        failing.SeenAd(ListingSource.InGamePartyFinder, "before", TavernAd, "Siren", Now.AddMinutes(-5));
        failing.SeenAd(ListingSource.InGamePartyFinder, "broken", broken, "Siren", Now.AddMinutes(-5));
        failing.SeenAd(ListingSource.InGamePartyFinder, "after", "Lounge night Siren Empyreum W16 P22 come by", "Siren", Now.AddMinutes(-5));
        var list = Refreshed(new BrowserList(
            failing, TestGazetteer.Instance, TestGamePlaces.Create(), configuration, regions,
            () => blacklist.Players, () => cacheSaves++, () => configurationSaves++, text => text, _ => parseFailures++, TimeZoneInfo.Utc));

        Assert.Equal(["after", "before", "broken"], Ids(list));
        var rows = Rows(list).ToDictionary(r => r.Listing.Id);
        Assert.Equal(PartyFinderText.Normalise(TavernAd).Text, rows["before"].About);
        Assert.Equal(broken, rows["broken"].About);
        Assert.Equal(21, rows["broken"].Details.Addresses[0].Plot);
        Assert.Equal(1, textFailures);
        Assert.Equal(0, parseFailures);

        // Told once per text, not on every read or rebuild
        list.Invalidate();
        Assert.True(list.Refresh(Now));
        Assert.Equal(3, Ids(list).Length);
        Assert.Equal(1, textFailures);
    }

    // Fails on any ad stating a time, or on any given a zone for times stating none
    private static ListingSchedule ScheduleFailing(
        IReadOnlyList<OpeningTime> times, DateTimeOffset seen, PartyFinderRegion region, bool listed, DateTimeOffset now, TimeZoneInfo? unstated, DateTimeOffset? firstSeen,
        bool onUnstated) =>
        (onUnstated ? unstated is not null : times.Count > 0)
            ? throw new InvalidOperationException("planted")
            : Schedules.ForAd(times, seen, region, listed, now, unstated, firstSeen);

    [Fact]
    public void ListsAnAdWhoseTimesFailToPlaceAsOneStatingNoneAndTheOthersAsUsual()
    {
        Ad("before", TavernAd);
        Ad("broken", "Broken night from 9pm Siren Empyreum W16 P21 come by");
        Ad("after", "Lounge night Siren Empyreum W16 P22 come by");
        var list = Refreshed(new BrowserList(
            cache, TestGazetteer.Instance, TestGamePlaces.Create(), configuration, regions,
            () => blacklist.Players, () => cacheSaves++, () => configurationSaves++, text => text, _ => parseFailures++, TimeZoneInfo.Utc)
        { ScheduleAd = (t, s, r, l, n, u, f) => ScheduleFailing(t, s, r, l, n, u, f, onUnstated: false) });

        Assert.Equal(["after", "before", "broken"], Ids(list));
        // Open while it is listed, as an ad that states no time
        Assert.Equal([new Occurrence(null, null)], Rows(list).Single(r => r.Listing.Id == "broken").Schedule.Occurrences);
        Assert.Equal(1, parseFailures);

        // Told once per text, not on every rebuild
        list.Invalidate();
        Assert.True(list.Refresh(Now));
        Assert.Equal(3, Ids(list).Length);
        Assert.Equal(1, parseFailures);
    }

    [Fact]
    public void ListsAnAdWhoseTimesFailToPlaceInAnEventsZoneAsOneStatingNone()
    {
        // The event starts at 7pm UTC, the time the ad states with no zone, which puts the ad in the event's zone
        Event(ListingSource.Partake, "gala", "Gala", "Siren Empyreum W16 P21");
        Ad("broken", "Broken night 7pm Siren Empyreum W16 P21 come by");
        Ad("after", "Lounge night Siren Empyreum W16 P22 come by");
        var list = Refreshed(new BrowserList(
            cache, TestGazetteer.Instance, TestGamePlaces.Create(), configuration, regions,
            () => blacklist.Players, () => cacheSaves++, () => configurationSaves++, text => text, _ => parseFailures++, TimeZoneInfo.Utc)
        { ScheduleAd = (t, s, r, l, n, u, f) => ScheduleFailing(t, s, r, l, n, u, f, onUnstated: true) });

        var rows = Rows(list);
        Assert.Contains(rows, r => r.Listing.Id == "after");
        var broken = rows.SelectMany(r => r.Members).Single(m => m.Listing.Id == "broken");
        Assert.Equal([new Occurrence(null, null)], broken.Schedule.Occurrences);
        Assert.Equal(1, parseFailures);

        list.Invalidate();
        Assert.True(list.Refresh(Now));
        Assert.Contains(Rows(list).SelectMany(r => r.Members), m => m.Listing.Id == "broken");
        Assert.Equal(1, parseFailures);
    }

    [Fact]
    public void TagsAListingWhoseTagsFailByItsSourcesRatingAndListsTheOthers()
    {
        // An ad NSFW by its text, which the SFW-only filter would leave out
        Ad("broken", "Broken night NSFW 18+ Siren Empyreum W16 P21 come by");
        Ad("after", "Lounge night Siren Empyreum W16 P22 come by");
        Event(ListingSource.RpEventCalendar, "broken-event", "Gala", "Empyreum W16 P23").Rating = "Adults Only";
        configuration.Filters.SfwOnly = false;
        var list = Refreshed(new BrowserList(
            cache, TestGazetteer.Instance, TestGamePlaces.Create(), configuration, regions,
            () => blacklist.Players, () => cacheSaves++, () => configurationSaves++, text => text, _ => parseFailures++, TimeZoneInfo.Utc)
        { TagListing = listing => listing.Id.StartsWith("broken", StringComparison.Ordinal) ? throw new InvalidOperationException("planted") : ListingTags.Of(listing) });

        var rows = Rows(list).ToDictionary(r => r.Listing.Id);
        Assert.Equal(["after", "broken", "broken-event"], rows.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(ListingTags.Of(rows["after"].Listing), rows["after"].Tagging);
        Assert.NotEqual(Interests.None, rows["after"].Tagging.Interests);
        // No interests read, and NSFW only as its source rates it: an ad as SFW, the event as rated
        Assert.Equal(new Tagging(Interests.None, false), rows["broken"].Tagging);
        Assert.Equal(new Tagging(Interests.Roleplay, true), rows["broken-event"].Tagging);
        Assert.Equal(2, parseFailures);

        list.Invalidate();
        Assert.True(list.Refresh(Now));
        Assert.Equal(3, Ids(list).Length);
        Assert.Equal(2, parseFailures);
    }
}
