using System.Text.Json;
using Jaunt.Core.Browser;
using Jaunt.Core.Listings;
using Jaunt.Core.Text;

namespace Jaunt.Core.Tests;

public class FfxivVenuesTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 14, 20, 0, 0, TimeSpan.Zero);

    private const string Location = """
        {"dataCenter":"Dynamis","world":"Cuchulainn","district":"Mist","ward":14,"plot":33,"apartment":0,"room":0,"subdivision":true,"shard":null,"override":null}
        """;

    /// <summary>One venue in the API's shape, trimmed to the fields Jaunt reads plus a few it ignores.</summary>
    private static string VenueJson(
        string id = "abc123",
        string name = "The Test Lounge",
        string location = Location,
        string website = "\"https://lounge.carrd.co/\"",
        string discord = "\"https://discord.gg/lounge\"",
        string schedule = "[]",
        string approved = "true",
        string sfw = "true",
        string tags = """["Bar"]""",
        string description = "[]",
        string bannerUri = "\"https://images.ffxivvenues.com/abc123/KqB9\"") => $$"""
        {"id":"{{id}}","name":{{JsonSerializer.Serialize(name)}},"bannerUri":{{bannerUri}},"description":{{description}},"location":{{location}},"website":{{website}},"discord":{{discord}},
         "hiring":false,"sfw":{{sfw}},"schedule":{{schedule}},"scheduleOverrides":[],"managers":["1"],"tags":{{tags}},"approved":{{approved}}}
        """;

    /// <summary>Reads one venue, records it in a new cache and derives what the list shows for it.</summary>
    private static FfxivVenues.Shown Single(string venueJson) => Show(Cached(venueJson));

    private static CachedListing Cached(string venueJson)
    {
        var cache = new ListingCache();
        FfxivVenues.Record(cache, FfxivVenues.Parse($"[{venueJson}]"), Now);
        return Assert.Single(cache.Listings);
    }

    private static FfxivVenues.Shown Show(CachedListing listing) => FfxivVenues.Show(listing, TestGazetteer.Instance);

    /// <summary>Whether the list shows the cached venue as open around the clock.</summary>
    private static bool AlwaysOpen(CachedListing listing) => Schedules.ForVenue(listing.Venue, Now).AlwaysOpen;

    private static string Opening(int day, string start, string end, int type = 0, int argument = 1, bool nextDay = false) =>
        $$"""
        {"day":{{day}},"start":{"hour":{{int.Parse(start[..2])}},"minute":{{int.Parse(start[3..])}},"timeZone":"UTC","nextDay":false},
         "end":{"hour":{{int.Parse(end[..2])}},"minute":{{int.Parse(end[3..])}},"timeZone":"UTC","nextDay":{{(nextDay ? "true" : "false")}} },
         "interval":{"intervalType":{{type}},"intervalArgument":{{argument}} } }
        """;

    private static string Week(Func<int, string> opening) => "[" + string.Join(",", Enumerable.Range(0, 7).Select(opening)) + "]";

    [Fact]
    public void ReadsAVenuesNameAddressAndLinks()
    {
        // revert-check: not revert-sensitive (reads around-the-clock from Schedules.ForVenue, as the list does, not from the dropped Shown.AlwaysOpen, which held the same value)
        var listing = Cached(VenueJson());
        var venue = Show(listing);

        Assert.Equal("The Test Lounge", venue.Title);
        Assert.Equal(new HousingAddress("Cuchulainn", WorldSource.Text, District.Mist, 14, 33, Subdivision: true), venue.Address);
        Assert.Equal([new Uri("https://lounge.carrd.co/"), new Uri("https://discord.gg/lounge")], venue.Links);
        Assert.False(AlwaysOpen(listing));
    }

    [Fact]
    public void KeepsTheBannerSfwTagsAndEachScheduleEntrysResolutionAsSentThroughTheCache()
    {
        var schedule = """
            [{"day":5,"start":{"hour":19,"minute":0,"timeZone":"UTC","nextDay":false},"end":{"hour":2,"minute":0,"timeZone":"UTC","nextDay":true},
              "interval":{"intervalType":0,"intervalArgument":1},
              "resolution":{"start":"2026-11-14T19:00:00+00:00","end":"2026-11-15T02:00:00+00:00","isNow":true,"isWithinWeek":true}}]
            """;
        var cache = new ListingCache();
        FfxivVenues.Record(cache, FfxivVenues.Parse($"[{VenueJson(sfw: "false", tags: """["Bath house", null, "Tarot"]""", schedule: schedule)}]"), Now);

        var fields = SavedFiles.RoundTrip(cache).Find(ListingSource.FfxivVenues, "abc123")!.Venue!;

        Assert.Equal("https://images.ffxivvenues.com/abc123/KqB9", fields.BannerUri);
        Assert.False(fields.Sfw);
        Assert.Equal(["Bath house", null, "Tarot"], fields.Tags!);
        var expected = new FfxivVenues.Resolution(new DateTimeOffset(2026, 11, 14, 19, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 11, 15, 2, 0, 0, TimeSpan.Zero));
        Assert.Equal(expected, Assert.Single(fields.Schedule!)!.Resolution);
    }

    [Fact]
    public void AVenueWithoutABannerSfwTagsOrResolutionHasNone()
    {
        var fields = Cached(VenueJson(bannerUri: "null", sfw: "null", tags: "null", schedule: $"[{Opening(1, "20:00", "23:00")}]")).Venue!;

        Assert.Null(fields.BannerUri);
        Assert.Null(fields.Sfw);
        Assert.Null(fields.Tags);
        Assert.Null(Assert.Single(fields.Schedule!)!.Resolution);
    }

    [Fact]
    public void KeepsTheScheduleZoneThroughTheCache()
    {
        var cache = new ListingCache();
        var schedule = $"[{Opening(1, "20:00", "23:00").Replace("\"UTC\"", "\"America/New_York\"", StringComparison.Ordinal)}]";
        FfxivVenues.Record(cache, FfxivVenues.Parse($"[{VenueJson(schedule: schedule)}]"), Now);

        var loaded = SavedFiles.RoundTrip(cache).Find(ListingSource.FfxivVenues, "abc123")!;

        Assert.Equal(OpeningTimeResolver.FindZone("America/New_York"), FfxivVenues.Zone(loaded.Venue));
    }

    [Fact]
    public void TheZoneIsTheFirstEntryWithOneTheRuntimeKnows()
    {
        var unknown = Opening(1, "20:00", "23:00").Replace("\"UTC\"", "\"Mars/Olympus\"", StringComparison.Ordinal);
        var missing = Opening(2, "20:00", "23:00").Replace("\"timeZone\":\"UTC\",", "", StringComparison.Ordinal);
        var sydney = Opening(3, "20:00", "23:00").Replace("\"UTC\"", "\"Australia/Sydney\"", StringComparison.Ordinal);
        var venue = Cached(VenueJson(schedule: $"[{unknown},{missing},{sydney}]"));

        Assert.Equal(OpeningTimeResolver.FindZone("Australia/Sydney"), FfxivVenues.Zone(venue.Venue));
    }

    [Fact]
    public void AVenueWithNoScheduleZoneHasNone()
    {
        var missing = Opening(2, "20:00", "23:00").Replace("\"timeZone\":\"UTC\",", "", StringComparison.Ordinal);
        Assert.Null(FfxivVenues.Zone(Cached(VenueJson(schedule: $"[{missing}]")).Venue));
        Assert.Null(FfxivVenues.Zone(null));
    }

    [Fact]
    public void ReadsAnApartmentWithItsSubdivisionAndRoom()
    {
        var venue = Single(VenueJson(location: """
            {"world":"Goblin","district":"Lavender Beds","ward":5,"plot":0,"apartment":12,"room":3,"subdivision":true}
            """));

        Assert.Equal(new HousingAddress("Goblin", WorldSource.Text, District.LavenderBeds, 5, null, true, 12, "3"), venue.Address);
    }

    [Theory]
    [InlineData("Mist", District.Mist)]
    [InlineData("Lavender Beds", District.LavenderBeds)]
    [InlineData("The Lavender Beds", District.LavenderBeds)]
    [InlineData("Goblet", District.Goblet)]
    [InlineData("The Goblet", District.Goblet)]
    [InlineData("shirogane", District.Shirogane)]
    [InlineData(" Empyreum ", District.Empyreum)]
    public void ReadsEachDistrict(string written, District district)
    {
        var venue = Single(VenueJson(location: $$"""{"world":"Goblin","district":"{{written}}","ward":1,"plot":1}"""));

        Assert.Equal(district, venue.Address!.District);
    }

    [Theory]
    [InlineData("Cuchulainn", "Cuchulainn")]
    [InlineData("cuchulainn", "Cuchulainn")]
    [InlineData("Bismark", "Bismarck")] // a misspelling the site has
    [InlineData("Sagittarus", "Sagittarius")]
    [InlineData("Bisma", "Bisma")] // a prefix only: nothing left to correct
    [InlineData("Phoenx", "Phoenix")] // five letters in common
    [InlineData("Phoxnix", "Phoxnix")] // only three letters in common with Phoenix
    [InlineData("Novaworld", "Novaworld")] // a world the game data doesn't have yet
    public void UsesTheGamesSpellingOfTheWorld(string written, string world)
    {
        var venue = Single(VenueJson(location: $$"""{"world":"{{written}}","district":"Mist","ward":1,"plot":1}"""));

        Assert.Equal(world, venue.Address!.World);
    }

    [Theory]
    [InlineData("""{"world":null,"district":null,"ward":0,"plot":0,"override":"Gridania Plaza"}""")]
    [InlineData("""{"world":"","district":"Mist","ward":1,"plot":1}""")]
    [InlineData("""{"world":"Goblin","district":"Ul'dah","ward":1,"plot":1}""")]
    [InlineData("""{"world":"Goblin","district":null,"ward":1,"plot":1}""")]
    [InlineData("""{"world":"Goblin","district":"Mist","ward":0,"plot":1}""")]
    [InlineData("""{"world":"Goblin","district":"Mist","ward":31,"plot":1}""")]
    [InlineData("null")]
    public void AVenueWithoutAHousingAddressHasNone(string location)
    {
        var venue = Single(VenueJson(location: location));

        Assert.Null(venue.Address);
        Assert.Equal("The Test Lounge", venue.Title);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(30, 60)]
    public void WardsAndPlotsAtTheirLimitsAreRead(int ward, int plot)
    {
        var venue = Single(VenueJson(location: $$"""{"world":"Goblin","district":"Mist","ward":{{ward}},"plot":{{plot}}}"""));

        Assert.Equal((ward, plot), (venue.Address!.Ward, venue.Address.Plot));
    }

    [Theory]
    [InlineData(0, 0, null, null)]
    [InlineData(61, 0, null, null)]
    [InlineData(61, 7, null, 7)]
    [InlineData(-1, -1, null, null)]
    [InlineData(20, 7, 20, null)] // a plot wins over an apartment
    public void APlotOutOfRangeIsLeftOut(int plot, int apartment, int? expectedPlot, int? expectedApartment)
    {
        var venue = Single(VenueJson(location: $$"""{"world":"Goblin","district":"Mist","ward":3,"plot":{{plot}},"apartment":{{apartment}}}"""));

        Assert.Equal((expectedPlot, expectedApartment), (venue.Address!.Plot, venue.Address.Apartment));
    }

    [Theory]
    [InlineData("null", "null")]
    [InlineData("\"\"", "\"  \"")]
    [InlineData("\"javascript:alert(1)\"", "\"ftp://files.example.com\"")]
    [InlineData("\"file:///C:/Windows\"", "\"not a link\"")]
    public void KeepsOnlyWebsiteLinks(string website, string discord)
    {
        var venue = Single(VenueJson(website: website, discord: discord));

        Assert.Empty(venue.Links);
    }

    [Fact]
    public void ALinkWithoutASchemeOpensAsHttps()
    {
        var venue = Single(VenueJson(website: "\"lounge.carrd.co\"", discord: "\"discord.gg/abc\""));

        Assert.Equal([new Uri("https://lounge.carrd.co"), new Uri("https://discord.gg/abc")], venue.Links);
    }

    [Fact]
    public void AnHttpLinkStaysHttp()
    {
        var venue = Single(VenueJson(website: "\"http://lounge.example.com/\"", discord: "null"));

        Assert.Equal([new Uri("http://lounge.example.com/")], venue.Links);
    }

    [Fact]
    public void TheSameLinkTwiceIsKeptOnce()
    {
        var venue = Single(VenueJson(website: "\"https://discord.gg/abc\"", discord: "\"https://discord.gg/abc\""));

        Assert.Equal([new Uri("https://discord.gg/abc")], venue.Links);
    }

    [Theory]
    [InlineData("00:00", "23:59", false)]
    [InlineData("00:00", "00:00", true)]
    [InlineData("12:00", "12:00", true)]
    [InlineData("12:00", "11:59", true)]
    [InlineData("20:00", "19:59", true)]
    public void AVenueOpenAWholeDayEveryDayIsAlwaysOpen(string start, string end, bool nextDay)
    {
        // revert-check: not revert-sensitive (reads around-the-clock from Schedules.ForVenue, as the list does, not from the dropped Shown.AlwaysOpen, which held the same value)
        var listing = Cached(VenueJson(schedule: Week(day => Opening(day, start, end, nextDay: nextDay))));

        Assert.True(AlwaysOpen(listing));
    }

    [Theory]
    [InlineData("00:00", "23:58", false)] // a minute short
    [InlineData("00:01", "23:59", false)]
    [InlineData("20:00", "02:00", true)]
    [InlineData("12:00", "11:58", true)]
    public void AShorterOpeningIsNotAlwaysOpen(string start, string end, bool nextDay)
    {
        // revert-check: not revert-sensitive (reads around-the-clock from Schedules.ForVenue, as the list does, not from the dropped Shown.AlwaysOpen, which held the same value)
        var listing = Cached(VenueJson(schedule: Week(day => Opening(day, start, end, nextDay: nextDay))));

        Assert.False(AlwaysOpen(listing));
    }

    [Fact]
    public void OneShortDayMeansNotAlwaysOpen()
    {
        // revert-check: not revert-sensitive (reads around-the-clock from Schedules.ForVenue, as the list does, not from the dropped Shown.AlwaysOpen, which held the same value)
        var listing = Cached(VenueJson(schedule: Week(day => Opening(day, "00:00", day == 3 ? "22:00" : "23:59"))));

        Assert.False(AlwaysOpen(listing));
    }

    [Fact]
    public void SixWholeDaysAreNotAlwaysOpenEvenIfOneIsListedTwice()
    {
        // revert-check: not revert-sensitive (reads around-the-clock from Schedules.ForVenue, as the list does, not from the dropped Shown.AlwaysOpen, which held the same value)
        var days = Enumerable.Range(0, 6).Select(day => Opening(day, "00:00", "23:59")).Append(Opening(5, "00:00", "23:59"));

        var listing = Cached(VenueJson(schedule: "[" + string.Join(",", days) + "]"));

        Assert.False(AlwaysOpen(listing));
    }

    [Theory]
    [InlineData(0, 2)] // every other week
    [InlineData(1, 1)] // the first week of each month
    [InlineData(1, -1)] // the last week of each month
    public void WholeDaysThatDontRepeatEveryWeekAreNotAlwaysOpen(int type, int argument)
    {
        // revert-check: not revert-sensitive (reads around-the-clock from Schedules.ForVenue, as the list does, not from the dropped Shown.AlwaysOpen, which held the same value)
        var listing = Cached(VenueJson(schedule: Week(day => Opening(day, "00:00", "23:59", type, argument))));

        Assert.False(AlwaysOpen(listing));
    }

    [Fact]
    public void DaysOutsideTheWeekDontCount()
    {
        // revert-check: not revert-sensitive (reads around-the-clock from Schedules.ForVenue, as the list does, not from the dropped Shown.AlwaysOpen, which held the same value)
        var days = Enumerable.Range(1, 7).Select(day => Opening(day, "00:00", "23:59"));

        var listing = Cached(VenueJson(schedule: "[" + string.Join(",", days) + "]"));

        Assert.False(AlwaysOpen(listing));
    }

    [Fact]
    public void AnOpeningWithNoEndIsNotAWholeDay()
    {
        // revert-check: not revert-sensitive (reads around-the-clock from Schedules.ForVenue, as the list does, not from the dropped Shown.AlwaysOpen, which held the same value)
        var schedule = Week(day => $$"""
            {"day":{{day}},"start":{"hour":0,"minute":0,"nextDay":false},"end":null,"interval":{"intervalType":0,"intervalArgument":1} }
            """);

        var listing = Cached(VenueJson(schedule: schedule));

        Assert.False(AlwaysOpen(listing));
    }

    [Fact]
    public void AVenueWithNoScheduleIsReadAndNotAlwaysOpen()
    {
        // revert-check: not revert-sensitive (reads around-the-clock from Schedules.ForVenue, as the list does, not from the dropped Shown.AlwaysOpen, which held the same value)
        var listing = Cached(VenueJson(schedule: "null"));

        Assert.False(AlwaysOpen(listing));
        Assert.NotNull(Show(listing).Address);
    }

    [Fact]
    public void AMalformedVenueIsSkippedAndTheRestRead()
    {
        var venues = FfxivVenues.Parse(
            $"[{VenueJson(id: "a")}, {VenueJson(id: "b", location: """{"world":"Goblin","ward":"fourteen"}""")}, 42, null, {VenueJson(id: "c")}]");

        Assert.Equal(["a", "c"], venues.Select(v => v.Id));
    }

    [Theory]
    [InlineData("\"\"", "true")]
    [InlineData("\"  \"", "true")]
    [InlineData("null", "true")]
    [InlineData("\"x\"", "false")]
    public void AVenueWithoutAnIdOrNotApprovedIsSkipped(string id, string approved)
    {
        var json = VenueJson(approved: approved).Replace("\"id\":\"abc123\"", $"\"id\":{id}", StringComparison.Ordinal);

        Assert.Empty(FfxivVenues.Parse($"[{json}]"));
    }

    [Fact]
    public void AVenueThatDoesntSayWhetherItIsApprovedIsRead()
    {
        var json = VenueJson().Replace(",\"approved\":true", "", StringComparison.Ordinal);

        Assert.Single(FfxivVenues.Parse($"[{json}]"));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("\"venues\"")]
    [InlineData("<html>Too many requests</html>")]
    public void AResponseThatIsntAListOfVenuesIsAnError(string json) =>
        Assert.ThrowsAny<JsonException>(() => FfxivVenues.Parse(json));

    [Theory]
    [InlineData("  The Test Lounge  ", "The Test Lounge")]
    [InlineData("The Test Lounge\nBar & Grill", "The Test Lounge")]
    [InlineData("The Test Lounge \r\nBar", "The Test Lounge")]
    [InlineData("A very long venue name that goes on and on past sixty characters", "A very long venue name that goes on and on past sixty chara…")]
    public void TitlesAreTheNamesFirstLineCutToSixtyCharacters(string name, string title) =>
        Assert.Equal(title, Single(VenueJson(name: name)).Title);

    [Fact]
    public void AVenueWithNoNameHasAnEmptyTitle()
    {
        var json = VenueJson().Replace("\"name\":\"The Test Lounge\"", "\"name\":null", StringComparison.Ordinal);

        Assert.Equal("", Single(json).Title);
    }

    [Fact]
    public void ReadsTheIdAndKeepsTheFieldsAsSent()
    {
        var venue = Assert.Single(FfxivVenues.Parse($"[{VenueJson(name: " Lounge\nBar ", location: """
            {"world":"Bismark","district":"The Goblet","ward":31,"plot":61,"apartment":0,"room":0,"subdivision":false}
            """, website: "\"javascript:alert(1)\"")}]"));

        Assert.Equal("abc123", venue.Id);
        Assert.Equal(" Lounge\nBar ", venue.Name);
        Assert.Equal(new FfxivVenues.Location("Bismark", "The Goblet", 31, 61, 0, 0, false), venue.Fields.Location);
        Assert.Equal(("javascript:alert(1)", "https://discord.gg/lounge"), (venue.Fields.Website, venue.Fields.Discord));
        Assert.Empty(venue.Fields.Schedule!);
    }

    [Fact]
    public void RecordingUpdatesAVenueAlreadyCachedAndKeepsItsMarks()
    {
        var cache = new ListingCache();
        var fields = new FfxivVenues.Fields(new FfxivVenues.Location("Goblin", "Mist", 1, 2, 0, 0, false), "https://a.example.com", null, null);
        cache.Seen(ListingSource.FfxivVenues, "a", "Old name", Now.AddDays(-1)).Favourite = true;

        FfxivVenues.Record(cache, [new FfxivVenues.Venue("a", "New name\nsecond line", fields)], Now);

        var listing = Assert.Single(cache.Listings);
        Assert.Equal(
            (ListingSource.FfxivVenues, "New name\nsecond line", "New name", fields, Now, true, false),
            (listing.Source, listing.Title, listing.ShownTitle, listing.Venue, listing.LastSeen, listing.Favourite, listing.OneOff));
    }

    [Fact]
    public void AsksForOneDataCentreByAddingItToTheQuery()
    {
        var query = new Uri(FfxivVenues.UrlFor("Light & Shadow")).Query.TrimStart('?').Split('&');

        Assert.Equal(["approved=true", "dataCenter=Light%20%26%20Shadow", "withinWeek=true"], query.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void AMarkedVenueLeftOutOfAFetchKeepsItsFieldsAndMarks()
    {
        // revert-check: not revert-sensitive (pins existing cache behaviour the within-week fetch relies on)
        var cache = new ListingCache();
        var fields = new FfxivVenues.Fields(new FfxivVenues.Location("Goblin", "Mist", 1, 2, 0, 0, false), "https://a.example.com", null, null);
        FfxivVenues.Record(cache, [new FfxivVenues.Venue("a", "A", fields)], Now.AddDays(-7));
        cache.Find(ListingSource.FfxivVenues, "a")!.Favourite = true;

        // A week with no opening: the response leaves it out
        FfxivVenues.Record(cache, [new FfxivVenues.Venue("b", "B", fields)], Now);
        cache.RemoveExpired(Now.AddYears(1));

        var listing = Assert.Single(cache.Listings);
        Assert.Equal(("a", fields, Now.AddDays(-7), true), (listing.Id, listing.Venue, listing.LastSeen, listing.Favourite));
        Assert.NotNull(Show(listing).Address);
    }

    [Fact]
    public void AVenueThatLosesItsAddressAndLinksLosesThemInTheList()
    {
        // revert-check: not revert-sensitive (reads around-the-clock from Schedules.ForVenue, as the list does, not from the dropped Shown.AlwaysOpen, which held the same value)
        var cache = new ListingCache();
        var fields = new FfxivVenues.Fields(new FfxivVenues.Location("Goblin", "Mist", 1, 2, 0, 0, false), "https://a.example.com", null, null);
        FfxivVenues.Record(cache, [new FfxivVenues.Venue("a", "A", fields)], Now.AddDays(-1));

        FfxivVenues.Record(cache, [new FfxivVenues.Venue("a", null, new FfxivVenues.Fields(null, null, null, null))], Now);

        var listing = Assert.Single(cache.Listings);
        var shown = Show(listing);
        Assert.Equal(("", null, 0, false), (shown.Title, shown.Address, shown.Links.Count, AlwaysOpen(listing)));
    }

    [Fact]
    public void AVenueReloadedFromTheCacheShowsTheSame()
    {
        // revert-check: not revert-sensitive (reads around-the-clock from Schedules.ForVenue, as the list does, not from the dropped Shown.AlwaysOpen, which held the same value)
        var schedule = Week(day => Opening(day, "00:00", "23:59"));
        var cache = new ListingCache();
        FfxivVenues.Record(cache, FfxivVenues.Parse($"[{VenueJson(name: "Lounge\nBar", schedule: schedule)}]"), Now);

        var back = SavedFiles.RoundTrip(cache).Find(ListingSource.FfxivVenues, "abc123")!;

        var shown = Show(back);
        Assert.Equal("Lounge", shown.Title);
        Assert.Equal(new HousingAddress("Cuchulainn", WorldSource.Text, District.Mist, 14, 33, Subdivision: true), shown.Address);
        Assert.Equal([new Uri("https://lounge.carrd.co/"), new Uri("https://discord.gg/lounge")], shown.Links);
        Assert.True(AlwaysOpen(back));
    }

    [Fact]
    public void AVenueCachedWithAMisspeltWorldIsCorrectedWhenShown()
    {
        const string json = """
            {"listings": [{"lastSeen": "2026-11-14T20:00:00+00:00", "sent": {"id": "5", "name": "Bar", "fields": {"location": {"world": "Bismark", "district": "Mist", "ward": 3, "plot": 4}}}}]}
            """;

        var listing = FromVenuesFile(json);

        Assert.Equal("Bismarck", Show(listing).Address!.World);
    }

    [Fact]
    public void AHandEditedCacheCantMakeAVenueLinkAnythingButAWebsite()
    {
        const string json = """
            {"listings": [{"lastSeen": "2026-11-14T20:00:00+00:00", "sent": {"id": "5", "fields": {"website": "javascript:alert(1)", "discord": "file:///C:/x"}}}]}
            """;

        var listing = FromVenuesFile(json);

        Assert.Empty(Show(listing).Links);
    }

    [Theory]
    [InlineData("""{"id": "5", "name": "Bar"}""")]
    [InlineData("""{"id": "5", "name": "Bar", "fields": null}""")]
    [InlineData("""{"id": "5", "name": "Bar", "address": {"world": "Goblin"}, "links": ["https://a.example.com/"], "alwaysOpen": true}""")]
    public void AVenueCachedWithoutItsFieldsShowsNoAddressUntilFetchedAgain(string sent)
    {
        // revert-check: not revert-sensitive (reads around-the-clock from Schedules.ForVenue, as the list does, not from the dropped Shown.AlwaysOpen, which held the same value)
        var listing = FromVenuesFile($$"""{"listings": [{"lastSeen": "2026-11-14T20:00:00+00:00", "sent": {{sent}}}]}""");

        var shown = Show(listing);
        Assert.Equal(("Bar", null, 0, false), (shown.Title, shown.Address, shown.Links.Count, AlwaysOpen(listing)));
    }

    [Fact]
    public void JoinsTheDescriptionsParagraphsWithABlankLine()
    {
        var listing = Cached(VenueJson(description: """["**Welcome** to the lounge.", "  ", null, "Drinks and music."]"""));

        Assert.Equal("Welcome to the lounge.\n\nDrinks and music.", listing.About!.Text);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("""["", " "]""")]
    public void AVenueWithoutADescriptionHasNone(string description) =>
        Assert.Null(Cached(VenueJson(description: description)).About);

    [Fact]
    public void ADescriptionsInvitesFollowTheWebsiteAndDiscordOnce()
    {
        var listing = Cached(VenueJson(description: """["Join https://discord.gg/lounge or discord.gg/after"]"""));

        Assert.Equal(
            [new Uri("https://lounge.carrd.co/"), new Uri("https://discord.gg/lounge"), new Uri("https://discord.gg/after")],
            Show(listing).Links);
    }

    [Fact]
    public void KeepsTheDescriptionThroughTheCache()
    {
        var cache = new ListingCache();
        var words = string.Join(" ", Enumerable.Repeat("word", 400));
        FfxivVenues.Record(cache, FfxivVenues.Parse($"[{VenueJson(description: JsonSerializer.Serialize(new[] { words }))}]"), Now);

        var back = SavedFiles.RoundTrip(cache).Find(ListingSource.FfxivVenues, "abc123")!;

        Assert.Equal((Assert.Single(cache.Listings).About!.Text, true), (back.About!.Text, back.About.Cut));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("""{"text": null, "cut": false}""")]
    [InlineData("""{"text": "", "cut": false, "invites": []}""")]
    public void ADescriptionSavedWithNothingInItIsNone(string about)
    {
        var listing = FromVenuesFile($$"""{"listings": [{"lastSeen": "2026-11-14T20:00:00+00:00", "sent": {"id": "5", "name": "Bar", "about": {{about}} } }]}""");

        Assert.Null(listing.About);
    }

    [Fact]
    public void ADescriptionSavedWithoutInvitesHasNone()
    {
        var listing = FromVenuesFile("""{"listings": [{"lastSeen": "2026-11-14T20:00:00+00:00", "sent": {"id": "5", "name": "Bar", "about": {"text": "Hi", "invites": [null]} }}]}""");

        Assert.Equal(("Hi", false, 0), (listing.About!.Text, listing.About.Cut, listing.About.Invites.Count));
    }

    [Fact]
    public void AnInviteSavedWithoutTextIsKept()
    {
        var listing = FromVenuesFile("""{"listings": [{"lastSeen": "2026-11-14T20:00:00+00:00", "sent": {"id": "5", "name": "Bar", "about": {"invites": ["https://discord.gg/a"]} }}]}""");

        Assert.Equal(("", 1), (listing.About!.Text, listing.About.Invites.Count));
    }

    private static CachedListing FromVenuesFile(string venuesFile) =>
        SavedFiles.Load(new Dictionary<string, string> { [ListingCache.SourceFile(ListingSource.FfxivVenues)] = venuesFile })
            .Find(ListingSource.FfxivVenues, "5")!;
}
