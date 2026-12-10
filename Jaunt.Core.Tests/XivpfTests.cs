using System.Text.Json;
using Jaunt.Core.Browser;
using Jaunt.Core.Listings;

namespace Jaunt.Core.Tests;

public class XivpfTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 14, 20, 0, 0, TimeSpan.Zero);

    [Fact]
    public void SettingsLinksToTheSite()
    {
        // revert-check: not revert-sensitive (kills a surviving mutant: pins existing behaviour)
        Assert.Equal("https://xivpf.com/", Xivpf.SiteUrl.AbsoluteUri);
    }

    private const string Venue = "Moonlit Lounge  Mist W14 P33 — open now!\nmoonlit.carrd.co";

    /// <summary>One listing in the API's shape, trimmed to the fields Jaunt reads plus a few it ignores.</summary>
    private static string ItemJson(
        string id = "270149",
        string category = "\"None\"",
        string? description = null,
        string world = "{\"id\":96,\"name\":\"Cuchulainn\"}",
        string recruiter = "\"Some Player\"",
        string homeWorld = "{\"id\":1,\"name\":\"Elsewhere\"}") => $$"""
        {"created_at":"2026-11-14T19:44:13.692Z","time_left":40.05,
         "listing":{"id":{{id}},"recruiter":{{recruiter}},"description":{{description ?? Texts(Venue)}},
          "created_world":{{world}},"home_world":{{homeWorld}},"current_world":{"id":2,"name":"Anywhere"},
          "category":{{category}},"slots":[["SMN"]],"slots_filled":["SMN",null]} }
        """;

    private static string Texts(string en) =>
        JsonSerializer.Serialize(new Dictionary<string, string> { ["en"] = en, ["ja"] = en, ["de"] = en, ["fr"] = en });

    private static Xivpf.Ad Single(string itemJson) => Assert.Single(Xivpf.Parse($"[{itemJson}]"));

    [Fact]
    public void RecordingKeepsEveryRegionsAdsButNotOnUnknownWorldsOrNone()
    {
        var cache = new ListingCache();

        Xivpf.Record(cache, [new("1", Venue, "Cuchulainn"), new("2", Venue, "Moogle"), new("3", Venue, null), new("4", Venue, "Nowhere")], Now, TestGazetteer.Instance);

        Assert.Equal(["1@NA", "2@EU"], cache.Listings.Select(l => l.Id).Order());
    }

    [Fact]
    public void AdsWithOneIdInTwoRegionsAreTwoListings()
    {
        var cache = new ListingCache();
        var inGame = cache.SeenAd(ListingSource.InGamePartyFinder, PartyFinderAds.KeyOf("7", TestGazetteer.Instance.TravelRegion("Siren")!), Venue, "Siren", Now.AddMinutes(-5));

        Xivpf.Record(cache, [new("7", "Other", "Moogle"), new("7", Venue, "Siren")], Now, TestGazetteer.Instance);

        Assert.Equal("Other", cache.Find(ListingSource.Xivpf, "7@EU")?.Description);
        Assert.Equal(Venue, cache.Find(ListingSource.Xivpf, "7@NA")?.Description);
        Assert.Equal(Now, inGame.LastSeen);
    }

    [Fact]
    public void RecordingWithoutAGazetteerKeepsEveryAd()
    {
        var cache = new ListingCache();

        Xivpf.Record(cache, [new("1", Venue, "Cuchulainn"), new("2", Venue, "Moogle"), new("3", Venue, null)], Now);

        Assert.Equal(3, cache.Count);
    }

    [Fact]
    public void ReadsAnAdsIdTextAndWorld()
    {
        var ad = Single(ItemJson());

        Assert.Equal(new Xivpf.Ad("270149", Venue, "Cuchulainn", Blacklist.KeyOf("Some Player", "Elsewhere")), ad);
    }

    [Theory]
    [InlineData("null", "{\"name\":\"Elsewhere\"}")]
    [InlineData("\" \"", "{\"name\":\"Elsewhere\"}")]
    [InlineData("\"Some Player\"", "null")]
    [InlineData("\"Some Player\"", "{\"name\":null}")]
    public void KeepsAnAdWhoseRecruiterOrTheirHomeWorldIsMissing(string recruiter, string homeWorld) =>
        Assert.Null(Single(ItemJson(recruiter: recruiter, homeWorld: homeWorld)).Poster);

    [Theory]
    [InlineData("\"HighEndDuty\"")]
    [InlineData("\"none\"")]
    [InlineData("null")]
    public void KeepsOnlyTheNoneCategory(string category) =>
        Assert.Empty(Xivpf.Parse($"[{ItemJson(category: category)}]"));

    [Theory]
    [InlineData("""{"en":"English text","ja":"日本語のテキスト"}""")]
    [InlineData("""{"ja":"日本語のテキスト","de":"Deutscher Text","en":"English text"}""")]
    public void ReadsTheEnglishTextWhereverItIs(string texts) =>
        Assert.Equal("English text", Single(ItemJson(description: texts)).Description);

    [Theory]
    [InlineData("""{"ja":"日本語のテキスト"}""")]
    [InlineData("""{"en":"","ja":"日本語のテキスト"}""")]
    [InlineData("""{"en":"  ","ja":"日本語のテキスト"}""")]
    [InlineData("""{"en":null,"de":"","ja":"日本語のテキスト"}""")]
    public void FallsBackToAnotherLanguageWhenEnglishIsMissing(string texts) =>
        Assert.Equal("日本語のテキスト", Single(ItemJson(description: texts)).Description);

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"en":"","ja":" "}""")]
    public void SkipsAnAdWithNoText(string texts) =>
        Assert.Empty(Xivpf.Parse($"[{ItemJson(description: texts)}]"));

    [Theory]
    [InlineData("null")]
    [InlineData("{\"id\":96}")]
    [InlineData("{\"id\":96,\"name\":\" \"}")]
    public void AnAdWithNoWorldNameIsListedOnNoWorld(string world) =>
        Assert.Null(Single(ItemJson(world: world)).ListedOn);

    [Fact]
    public void TrimsTheWorldName() =>
        Assert.Equal("Cuchulainn", Single(ItemJson(world: "{\"name\":\" Cuchulainn \"}")).ListedOn);

    [Theory]
    [InlineData("null")]
    [InlineData("\"270149\"")]
    [InlineData("-1")]
    [InlineData("1.5")]
    public void SkipsAListingWithoutAWholeNumberIdWithoutFailingTheOthers(string id)
    {
        var ads = Xivpf.Parse($"[{ItemJson(id: id)},{ItemJson(id: "7")}]");

        Assert.Equal("7", Assert.Single(ads).Id);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"listing":null}""")]
    [InlineData("""{"listing":[]}""")]
    [InlineData("""{"listing":{"id":5,"category":"None","description":"text"}}""")]
    public void SkipsAnItemOfTheWrongShapeWithoutFailingTheOthers(string item)
    {
        var ads = Xivpf.Parse($"[{item},{ItemJson(id: "7")}]");

        Assert.Equal("7", Assert.Single(ads).Id);
    }

    [Fact]
    public void ReadsAListingIdBeyondTheIntRange() =>
        Assert.Equal("4294967295", Single(ItemJson(id: "4294967295")).Id);

    [Theory]
    [InlineData("{}")]
    [InlineData("\"listings\"")]
    public void ThrowsWhenTheResponseIsNotAList(string json) =>
        Assert.Throws<JsonException>(() => Xivpf.Parse(json));

    [Fact]
    public void ThrowsOnText() => Assert.ThrowsAny<JsonException>(() => Xivpf.Parse("<html>Bad gateway</html>"));

    [Fact]
    public void RecordsAdsWithTheirTextWorldAndTitle()
    {
        var cache = new ListingCache();

        Xivpf.Record(cache, [new Xivpf.Ad("12", Venue, "Cuchulainn")], Now);

        var listing = cache.Find(ListingSource.Xivpf, "12")!;
        Assert.Equal(ListingDetails.Title(Venue), listing.Title);
        Assert.Equal(Venue, listing.Description);
        Assert.Equal("Cuchulainn", listing.ListedOn);
        Assert.Equal(Now, listing.LastSeen);
        Assert.False(listing.OneOff);
    }

    [Fact]
    public void RecordingAgainUpdatesTheTextAndKeepsMarks()
    {
        var cache = new ListingCache();
        Xivpf.Record(cache, [new Xivpf.Ad("12", "Old text", "Cuchulainn")], Now.AddHours(-1));
        cache.Find(ListingSource.Xivpf, "12")!.Hidden = true;

        Xivpf.Record(cache, [new Xivpf.Ad("12", "New text", null)], Now);

        var listing = cache.Find(ListingSource.Xivpf, "12")!;
        Assert.Equal("New text", listing.Description);
        Assert.Equal("New text", listing.Title);
        Assert.Null(listing.ListedOn);
        Assert.Equal(Now, listing.LastSeen);
        Assert.True(listing.Hidden);
        Assert.Equal(1, cache.Count);
    }

    [Fact]
    public void AnAdTheGameAlsoSentCountsAsSeenNowInGame()
    {
        // revert-check: not revert-sensitive (pins that xivpf leaves the in-game copy's text, title and world alone, as before)
        var cache = new ListingCache();
        var inGame = cache.SeenAd(ListingSource.InGamePartyFinder, "12", "Ad text", "Siren", Now.AddDays(-2));

        Xivpf.Record(cache, [new Xivpf.Ad("12", "Ad text", "Cuchulainn")], Now);

        Assert.Equal(Now, inGame.LastSeen);
        Assert.Equal(("Ad text", "Ad text", "Siren"), (inGame.Description, inGame.Title, inGame.ListedOn));
        Assert.NotNull(cache.Find(ListingSource.Xivpf, "12"));
    }

    [Fact]
    public void RecordingNeverMovesTheInGameLastSeenBack()
    {
        var cache = new ListingCache();
        var inGame = cache.Seen(ListingSource.InGamePartyFinder, "12", "In-game", Now);

        Xivpf.Record(cache, [new Xivpf.Ad("12", "xivpf text", null)], Now.AddMinutes(-5));

        Assert.Equal(Now, inGame.LastSeen);
    }

    [Fact]
    public void RecordingLeavesOtherInGameListingsAlone()
    {
        var cache = new ListingCache();
        var other = cache.Seen(ListingSource.InGamePartyFinder, "13", "Other", Now.AddDays(-2));

        Xivpf.Record(cache, [new Xivpf.Ad("12", "xivpf text", null)], Now);

        Assert.Equal(Now.AddDays(-2), other.LastSeen);
        Assert.Null(cache.Find(ListingSource.InGamePartyFinder, "12"));
    }

    [Fact]
    public void AnXivpfListingTheGameAlsoSentIsShownInGame()
    {
        var cache = new ListingCache();
        var xivpf = cache.Seen(ListingSource.Xivpf, "12", "A", Now);
        var inGame = cache.Seen(ListingSource.InGamePartyFinder, "12", "A", Now);

        Assert.True(Xivpf.ShownInGame(cache, xivpf));
        Assert.False(Xivpf.ShownInGame(cache, inGame));
    }

    [Fact]
    public void AnAdXivpfSentWithOtherTextLeavesTheInGameCopysLastSeen()
    {
        // The game's copy wasn't listed with that text, so it isn't seen now
        var cache = new ListingCache();
        var inGame = cache.SeenAd(ListingSource.InGamePartyFinder, "12", "Open until 9PST", "Siren", Now.AddHours(-1));

        Xivpf.Record(cache, [new Xivpf.Ad("12", "Open FOREVER", "Siren")], Now);

        Assert.Equal((Now.AddHours(-1), "Open until 9PST"), (inGame.LastSeen, inGame.Description));
    }

    [Fact]
    public void NewerTextFromXivpfIsShownInsteadOfTheInGameCopy()
    {
        var cache = new ListingCache();
        var inGame = cache.SeenAd(ListingSource.InGamePartyFinder, "12", "Open until 9PST", "Siren", Now.AddHours(-1));
        Xivpf.Record(cache, [new Xivpf.Ad("12", "Open FOREVER", "Siren")], Now);
        var xivpf = cache.Find(ListingSource.Xivpf, "12")!;

        Assert.False(Xivpf.ShownInGame(cache, xivpf));
        Assert.True(Xivpf.ShownFromXivpf(cache, inGame));
    }

    [Fact]
    public void TheInGameCopyIsShownOnceTheGameSendsItAgain()
    {
        // revert-check: not revert-sensitive (the old code always showed the in-game copy; this pins it when the game saw it last)
        var cache = new ListingCache();
        Xivpf.Record(cache, [new Xivpf.Ad("12", "Elezen meet up", "Siren")], Now.AddMinutes(-5));
        var inGame = cache.SeenAd(ListingSource.InGamePartyFinder, "12", " Elezen  meet up", "Siren", Now);
        var xivpf = cache.Find(ListingSource.Xivpf, "12")!;

        Assert.True(Xivpf.ShownInGame(cache, xivpf));
        Assert.False(Xivpf.ShownFromXivpf(cache, inGame));
    }

    [Fact]
    public void TheInGameCopyIsShownWhenBothWereSeenTogether()
    {
        // revert-check: not revert-sensitive (the old code always showed the in-game copy; this pins the tie going to the game)
        var cache = new ListingCache();
        var inGame = cache.SeenAd(ListingSource.InGamePartyFinder, "12", "In-game text", "Siren", Now);
        var xivpf = cache.SeenAd(ListingSource.Xivpf, "12", "xivpf text", "Siren", Now);

        Assert.True(Xivpf.ShownInGame(cache, xivpf));
        Assert.False(Xivpf.ShownFromXivpf(cache, inGame));
    }

    [Fact]
    public void AnInGameListingXivpfNeverSentIsShownItself()
    {
        // revert-check: not revert-sensitive (the old code never hid an in-game listing; this pins that only an xivpf copy can)
        var cache = new ListingCache();
        var inGame = cache.SeenAd(ListingSource.InGamePartyFinder, "12", "A", null, Now.AddHours(-1));
        cache.SeenAd(ListingSource.Xivpf, "13", "B", null, Now);
        var venue = cache.Seen(ListingSource.FfxivVenues, "12", "C", Now);

        Assert.False(Xivpf.ShownFromXivpf(cache, inGame));
        Assert.False(Xivpf.ShownFromXivpf(cache, venue));
    }

    [Fact]
    public void AnXivpfListingOnlyXivpfSentIsShownItself()
    {
        var cache = new ListingCache();
        var xivpf = cache.Seen(ListingSource.Xivpf, "12", "A", Now);
        cache.Seen(ListingSource.InGamePartyFinder, "13", "B", Now);
        cache.Seen(ListingSource.FfxivVenues, "12", "C", Now);

        Assert.False(Xivpf.ShownInGame(cache, xivpf));
    }

    [Fact]
    public void ListingsFromOtherSourcesAreNeverShownInGame()
    {
        var cache = new ListingCache();
        var venue = cache.Seen(ListingSource.FfxivVenues, "12", "A", Now);
        cache.Seen(ListingSource.InGamePartyFinder, "12", "B", Now);

        Assert.False(Xivpf.ShownInGame(cache, venue));
    }

    [Theory]
    [InlineData("Ad text", null, "recruiter")]
    [InlineData("Ad text", "known", "known")]
    [InlineData("Other text", null, null)]
    public void FillsInTheInGameCopysMissingPosterWhenTheTextIsTheSame(string inGameText, string? known, string? expected)
    {
        var cache = new ListingCache();
        var inGame = cache.SeenAd(ListingSource.InGamePartyFinder, "12", inGameText, "Cuchulainn", Now.AddMinutes(-5), poster: known);

        Xivpf.Record(cache, [new Xivpf.Ad("12", "Ad text", "Cuchulainn", "recruiter")], Now);

        Assert.Equal(expected, inGame.Poster);
    }
}
