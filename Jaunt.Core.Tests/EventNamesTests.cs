using Jaunt.Core.Listings;
using Jaunt.Core.Text;

namespace Jaunt.Core.Tests;

/// <summary>Ads titled by the cached Partake or RP calendar event at their address, ahead of the venue there (<see cref="VenueNamesTests"/>).</summary>
public class EventNamesTests
{
    private const string Text = "INFERNO open NOW! Rocky Horror, DJs | Siren Empyreum W16 P20";

    private static readonly DateTimeOffset Now = new(2026, 12, 15, 20, 0, 0, TimeSpan.Zero);

    private int read;
    private readonly ListingCache cache;

    public EventNamesTests()
    {
        cache = new ListingCache
        {
            Parser = TestGazetteer.Parser,
            TitleAd = (text, parser, listedOn, seen) =>
            {
                read++;
                return ListingDetails.Title(text, parser, listedOn, seen);
            },
        };
        Venue("The Inferno");
    }

    private void Venue(string name) =>
        FfxivVenues.Record(cache, [new("v", name, new(new("Siren", "Empyreum", 16, 20, 0, 0, false), null, null, []))], Now);

    private void Event(string title, double from = -1, double to = 2, string id = "e", string location = "Empyreum W16 P20", string world = "Siren") =>
        Partake.Record(cache, [new(id, title, Now.AddHours(from), Now.AddHours(to), world, "Aether", location, [])], Now.AddDays(-30));

    private void CalendarEvent(string title, string id = "c", params (double From, double To)[] openings) =>
        RpEventCalendar.Record(
            cache, [new(id, title, "Siren", "Empyreum W16 P20", null, [], [.. openings.Select(o => new ListingOpening(Now.AddHours(o.From), Now.AddHours(o.To)))], false, null)], Now);

    private CachedListing Ad(string text = Text) => cache.SeenAd(ListingSource.InGamePartyFinder, "ad", text, "Siren", Now);

    [Fact]
    public void AnAdNamingTheEventAtItsAddressIsTitledByItAheadOfTheVenue()
    {
        Event(" Rocky horror! ");

        Assert.Equal("Rocky horror!", Ad().Title);
        Assert.Equal(0, read);
    }

    [Fact]
    public void ACalendarEventTitlesWithoutItsRatingTag()
    {
        CalendarEvent("[M] Rocky Horror", openings: (-1, 2));

        Assert.Equal("Rocky Horror", Ad().Title);
    }

    [Fact]
    public void AnEventElsewhereOrNotNamedLeavesTheVenue()
    {
        // revert-check: not revert-sensitive (the title stays as it was; it guards against taking an event on too little)
        Event("Rocky Horror", id: "a", location: "Empyreum W16 P21");
        Event("Rocky Horror", id: "b", location: "Empyreum W16");
        Event("Harvest Ball", id: "c");

        Assert.Equal("The Inferno", Ad().Title);
    }

    // Hours from when the ad was put up
    [Theory]
    [InlineData(-5, -1, false)]
    [InlineData(-5, 0, false)]
    [InlineData(-5, 1, true)]
    [InlineData(1, 5, true)]
    [InlineData(7 * 24, 7 * 24 + 3, true)]
    [InlineData(7 * 24 + 1, 7 * 24 + 3, false)]
    public void AnEventTitlesAdsPutUpBeforeItEndsAndWithinAWeekOfItsStart(double from, double to, bool titles)
    {
        Event("Rocky Horror", from, to);

        Assert.Equal(titles ? "Rocky Horror" : "The Inferno", Ad().Title);
    }

    [Fact]
    public void AnyOpeningOfACalendarEventCounts()
    {
        CalendarEvent("Rocky Horror", openings: [(-200, -198), (40, 42), (400, 402)]);
        Assert.Equal("Rocky Horror", Ad().Title);

        CalendarEvent("Rocky Horror", openings: [(-200, -198), (400, 402)]);
        Assert.Equal("The Inferno", Ad().Title);
    }

    [Fact]
    public void AnAdStillUpAfterTheEventKeepsItsNameAndOnePutUpAgainDoesNot()
    {
        Event("Rocky Horror", to: 0.25);
        var ad = Ad();
        Assert.Equal("Rocky Horror", ad.Title);

        // As another string, as the game sends it, so the title is looked for again
        cache.SeenAd(ListingSource.InGamePartyFinder, "ad", new string(Text.AsSpan()), "Siren", Now.AddMinutes(30));
        Assert.Equal(Now, ad.FirstSeen);
        Assert.Equal("Rocky Horror", ad.Title);

        // The very same text, so only when it was put up tells it apart
        cache.SeenAd(ListingSource.InGamePartyFinder, "ad", ad.Description, "Siren", Now.AddDays(2));
        Assert.Equal(Now.AddDays(2), ad.FirstSeen);
        Assert.Equal("The Inferno", ad.Title);
    }

    // At a long cooldown a nightly xivpf ad counts as up since its first night
    [Theory]
    [InlineData(2.5, "Rocky Horror")]
    [InlineData(3, "The Inferno")]
    [InlineData(24, "The Inferno")]
    public void AnEndedEventStopsTitlingAnAdSeenAnHourLater(double hours, string title)
    {
        Event("Rocky Horror", to: 2);

        var ad = Reposted(hours);

        Assert.Equal(Now, ad.FirstSeen);
        Assert.Equal(title, ad.Title);
    }

    [Fact]
    public void AnEventAWeekAfterTheAdWasLastSeenTitlesIt()
    {
        Event("Rocky Horror", 8 * 24, 8 * 24 + 3);

        Assert.Equal("Rocky Horror", Reposted(24).Title);
    }

    // Seen again with the very same text, which the title was already worked out from
    private CachedListing Reposted(double hours)
    {
        _ = cache.SeenAd(ListingSource.Xivpf, "ad", Text, "Siren", Now, cooldownMinutes: 1440).Title;
        return cache.SeenAd(ListingSource.Xivpf, "ad", Text, "Siren", Now.AddHours(hours), cooldownMinutes: 1440);
    }

    [Fact]
    public void OfDifferentEventsNamedNoneIsTaken()
    {
        Event("Rocky Horror", id: "a");
        Event("Open Bingo", id: "b");

        Assert.Equal("The Inferno", Ad("INFERNO! Rocky Horror, open bingo | Siren Empyreum W16 P20").Title);
        Assert.Equal("Rocky Horror", Ad().Title);

        Event("Harvest Ball", id: "c");
        Assert.Equal("The Inferno", Ad("INFERNO! Rocky Horror, open bingo, Harvest Ball | Siren Empyreum W16 P20").Title);
    }

    [Fact]
    public void OneEventOnBothSitesIsTitledAsOnPartake()
    {
        CalendarEvent("ROCKY HORROR", openings: (-1, 2));
        Event("Rocky Horror!");

        Assert.Equal("Rocky Horror!", Ad().Title);
    }

    [Theory]
    [InlineData("INFERNO")]
    [InlineData("Inferno Nightclub")]
    [InlineData("Grand Opening at the Inferno")]
    [InlineData("Grand Opening")]
    [InlineData("DJ Night")]
    [InlineData("18+ RP")]
    [InlineData("Friday Party")]
    [InlineData("???")]
    public void AnEventSayingNoMoreThanTheVenueLeavesTheVenuesName(string title)
    {
        // revert-check: not revert-sensitive (the title stays as it was; it guards against taking an event on too little)
        Event(title);

        Assert.Equal("The Inferno", Ad($"Tonight: {title}! INFERNO | Siren Empyreum W16 P20").Title);
    }

    [Theory]
    [InlineData("event")]
    [InlineData("events")]
    [InlineData("party")]
    [InlineData("night")]
    [InlineData("nights")]
    [InlineData("day")]
    [InlineData("evening")]
    [InlineData("weekly")]
    [InlineData("monthly")]
    [InlineData("live")]
    [InlineData("music")]
    [InlineData("dj")]
    [InlineData("djs")]
    [InlineData("stage")]
    [InlineData("test")]
    [InlineData("testing")]
    [InlineData("open")]
    [InlineData("opening")]
    [InlineData("reopening")]
    [InlineData("grand")]
    [InlineData("soft")]
    [InlineData("now")]
    [InlineData("tonight")]
    [InlineData("today")]
    [InlineData("presents")]
    [InlineData("monday")]
    [InlineData("tuesday")]
    [InlineData("wednesday")]
    [InlineData("thursday")]
    [InlineData("friday")]
    [InlineData("saturday")]
    [InlineData("sunday")]
    [InlineData("rp")]
    [InlineData("sfw")]
    [InlineData("nsfw")]
    [InlineData("lgbt")]
    [InlineData("lgbtq")]
    [InlineData("lgbtqia")]
    [InlineData("mature")]
    [InlineData("immersive")]
    [InlineData("bar")]
    [InlineData("club")]
    [InlineData("nightclub")]
    [InlineData("cafe")]
    [InlineData("tavern")]
    [InlineData("pub")]
    [InlineData("inn")]
    [InlineData("lounge")]
    [InlineData("bathhouse")]
    [InlineData("spa")]
    [InlineData("teahouse")]
    [InlineData("restaurant")]
    [InlineData("casino")]
    [InlineData("venue")]
    [InlineData("the")]
    [InlineData("a")]
    [InlineData("an")]
    [InlineData("and")]
    [InlineData("at")]
    [InlineData("of")]
    [InlineData("with")]
    [InlineData("to")]
    [InlineData("by")]
    [InlineData("in")]
    [InlineData("on")]
    [InlineData("for")]
    [InlineData("our")]
    [InlineData("9")]
    [InlineData("24")]
    public void EachGenericWordSaysNothingOfTheEvent(string word)
    {
        // revert-check: not revert-sensitive (the title stays as it was; it guards against taking an event on too little)
        Event($"{word} 24");

        Assert.Equal("The Inferno", Ad($"INFERNO! {word} 24 | Siren Empyreum W16 P20").Title);
    }

    [Theory]
    [InlineData("Party 1999")]
    [InlineData("XO Party")]
    [InlineData("K9 Party")]
    public void ALongerNumberOrAShortWordNamesAnEvent(string title)
    {
        Event(title);

        Assert.Equal(title, Ad($"INFERNO! {title} | Siren Empyreum W16 P20").Title);
    }

    [Fact]
    public void AnEventNamedAsTheVenueIsNoSecondEvent()
    {
        Event("Inferno Nightclub", id: "a");
        Event("Rocky Horror", id: "b");

        Assert.Equal("Rocky Horror", Ad("INFERNO NIGHTCLUB Rocky Horror | Siren Empyreum W16 P20").Title);
    }

    // Still entered by an organiser, so surer than what is read from the ad
    [Fact]
    public void AnEventNamedAsAVenueTheAdDoesNotNameWholeTitlesIt()
    {
        Venue("Inferno Dance Hall");
        Event("Inferno Nightclub");

        Assert.Equal("Inferno Nightclub", Ad("Tonight: INFERNO NIGHTCLUB | Siren Empyreum W16 P20").Title);
    }

    [Fact]
    public void AGenericEventNameIsNotTakenWithNoVenueEither()
    {
        // revert-check: not revert-sensitive (the title stays as it was; it guards against taking an event on too little)
        Venue("Elsewhere");
        Event("Grand Opening");

        Assert.Equal("Velvet Room | Grand Opening", Ad("Velvet Room | Grand Opening | Siren Empyreum W16 P20").Title);
    }

    // Shown cut to 60 characters, but looked for whole
    [Fact]
    public void ALongEventNameIsShownCutAndMatchedWhole()
    {
        var title = "Rocky Horror and the Incredibly Long Winter Masquerade of the Seven Houses";
        Event(title);

        Assert.Equal(title[..59].TrimEnd() + "…", Ad($"INFERNO {title} | Siren Empyreum W16 P20").Title);
        Assert.Equal("The Inferno", Ad($"INFERNO {title[..59]} | Siren Empyreum W16 P20").Title);
    }

    // Each change to the events after the ad was titled; the ad is read only once no name is known
    [Fact]
    public void AnAdAlreadyTitledFollowsTheEvents()
    {
        var ad = Ad();
        Assert.Equal("The Inferno", ad.Title);

        Event("Rocky Horror");
        Assert.Equal("Rocky Horror", ad.Title);
        Event("Harvest Ball");
        Assert.Equal("The Inferno", ad.Title);
        Event("DJs");
        Assert.Equal("The Inferno", ad.Title);
        Event("Rocky Horror", 300, 302);
        Assert.Equal("The Inferno", ad.Title);
        Event("Rocky Horror", location: "Empyreum W16 P21");
        Assert.Equal("The Inferno", ad.Title);
        Event("Rocky Horror");
        Event("Rocky Horror", world: "Faerie");
        Assert.Equal("The Inferno", ad.Title);
        Event("Rocky Horror");
        Assert.Equal("Rocky Horror", ad.Title);
        Venue("Elsewhere");
        Assert.Equal("Rocky Horror", ad.Title);

        ad.Favourite = true;
        cache.ClearUnmarked();
        Assert.Equal("INFERNO open NOW! Rocky Horror, DJs", ad.Title);
        Event("Rocky Horror");
        cache.Find(ListingSource.Partake, "e")!.Favourite = true;
        Assert.Equal("Rocky Horror", ad.Title);
        Assert.Equal(1, read);
    }

    [Fact]
    public void ARemovedCalendarEventNoLongerTitles()
    {
        CalendarEvent("Rocky Horror", openings: (-1, 2));
        var ad = Ad();
        ad.Favourite = true;
        Assert.Equal("Rocky Horror", ad.Title);

        cache.ClearUnmarked();

        Assert.Equal("INFERNO open NOW! Rocky Horror, DJs", ad.Title);
    }

    [Fact]
    public void AnEventsMisspeltWorldIsCorrected()
    {
        Event("Rocky Horror", world: "Halicarnasus");

        Assert.Equal("Rocky Horror", Ad("Rocky Horror | Halicarnassus Empyreum W16 P20").Title);
        Assert.Equal(0, read);
    }

    // A fetch sends every event again, on the game thread, and few have changed
    [Fact]
    public void EventsThatDidNotChangeAreNotReadAgain()
    {
        Partake.Event[] Events(string name) =>
            [.. Enumerable.Range(0, 200).Select(i => new Partake.Event($"{i}", $"{name} {i}", Now, Now.AddHours(3), "Siren", "Aether", "Empyreum W16 P20", []))];
        long Recording(string name)
        {
            var events = Events(name);
            var before = GC.GetAllocatedBytesForCurrentThread();
            Partake.Record(cache, events, Now);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }

        Recording("Gala"); // first-call setup out of the way
        var changed = Recording("Soiree");
        var same = Recording("Soiree");

        Assert.True(same * 3 < changed, $"{changed} bytes for changed events, {same} for the same again");
    }

    [Fact]
    public void AnotherParserReadsTheEventsAgain()
    {
        cache.Parser = new AddressParser(new Gazetteer([], []));
        Event("Rocky Horror");
        var ad = Ad();
        Assert.NotEqual("Rocky Horror", ad.Title);

        cache.Parser = TestGazetteer.Parser;

        Assert.Equal("Rocky Horror", ad.Title);
    }

    [Fact]
    public void EventsLoadedBeforeTheParserTitleAds()
    {
        Event("Rocky Horror");
        Ad();
        var loaded = SavedFiles.Load(SavedFiles.All(cache));
        loaded.Parser = TestGazetteer.Parser;

        Assert.Equal("Rocky Horror", loaded.Find(ListingSource.InGamePartyFinder, "ad")!.Title);
    }

    [Fact]
    public void AnEventWhoseNameCannotBeReadIsToldOfAndTheOthersStillTitle()
    {
        var failures = 0;
        cache.TextFailed = _ => failures++;
        Event("Broken \ud83d", id: "a");
        Event("Rocky Horror", id: "b");

        Assert.Equal("Rocky Horror", Ad().Title);
        Assert.True(failures > 0);
    }
}
