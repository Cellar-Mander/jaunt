using Jaunt.Core.Listings;
using Jaunt.Core.Text;

namespace Jaunt.Core.Tests;

/// <summary>Ads titled by the cached FFXIV Venues venue at their address, through the cache as the browser reads them.</summary>
public class VenueNamesTests
{
    private const string EventAd = "Love Bites! Vampires & Trivia @ THE VALE | Siren Empyreum W16 P20";
    private const string EventTitle = "Love Bites";

    private static readonly DateTimeOffset Now = new(2026, 12, 15, 20, 0, 0, TimeSpan.Zero);

    private int read;
    private readonly ListingCache cache;

    public VenueNamesTests() => cache = new ListingCache
    {
        Parser = TestGazetteer.Parser,
        TitleAd = (text, parser, listedOn, seen) =>
        {
            read++;
            return ListingDetails.Title(text, parser, listedOn, seen);
        },
    };

    private static FfxivVenues.Venue Venue(string name, int plot = 20, string id = "v", int apartment = 0, bool subdivision = false, string world = "Siren") =>
        new(id, name, new(new(world, "Empyreum", 16, plot, apartment, 0, subdivision), null, null, []));

    private void Record(params FfxivVenues.Venue[] venues) => FfxivVenues.Record(cache, venues, Now);

    private CachedListing Ad(string text, ListingSource source = ListingSource.InGamePartyFinder) => cache.SeenAd(source, "ad", text, "Siren", Now);

    /// <summary>The title an ad has when no known name fits it.</summary>
    private static string Own(string text) =>
        ListingDetails.Title(PartyFinderText.Normalise(text), TestGazetteer.Parser, "Siren", DateOnly.FromDateTime(Now.UtcDateTime));

    [Theory]
    [InlineData(ListingSource.InGamePartyFinder)]
    [InlineData(ListingSource.Xivpf)]
    [InlineData(ListingSource.Shout)]
    public void AnAdNamingTheVenueAtItsAddressIsTitledByItWithoutReadingAName(ListingSource source)
    {
        Record(Venue(" The Vale \nOpen late"));
        var ad = Ad(EventAd, source);

        Assert.Equal("The Vale", ad.Title);
        Assert.Equal(EventAd, ad.TitleLine);
        Assert.Equal(0, read);
    }

    [Theory]
    [InlineData("Love Bites! Vampires & Trivia | Siren Empyreum W16 P20")]
    [InlineData("Love Bites! at THE VALE | Siren Empyreum W16 P21")]
    [InlineData("Love Bites! at THE VALE | Siren Empyreum W17 P20")]
    [InlineData("Love Bites! at THE VALE | Siren Mist W16 P20")]
    [InlineData("Love Bites! at THE VALE | Faerie Empyreum W16 P20")]
    [InlineData("Love Bites! at THE VALE | Siren Empyreum W16")]
    [InlineData("Love Bites! at THE VALE")]
    public void AnAdWithoutTheNameOrElsewhereKeepsItsOwnTitle(string text)
    {
        // revert-check: not revert-sensitive (these titles stay as they were; it guards against naming an ad by too little)
        Record(Venue("The Vale"));

        Assert.Equal(Own(text), Ad(text).Title);
    }

    // Both were titled by the start of their sentence in game ("Looking for a cozy place to"), as "afk" was read as a tag
    [Theory]
    [InlineData(
        "Looking for a cozy place to afk or a good group spot to hang out? Tays Cafe is open! Crystal | Diabolos | LB | W9 | P31 | ENJOY!",
        "Looking for a cozy place to afk or a good group spot to han…")]
    [InlineData(
        "Want a quiet place to afk or hang with friends? Tay's Cafe is open! Enjoy the calm atmosphere! Crystal Diabolos LB W9 P31",
        "Want a quiet place to afk or hang with friends? Tay's Cafe…")]
    public void AnAdAtNoKnownAddressIsTitledByItsLineNotPartOfASentence(string text, string title)
    {
        Record(Venue("The Vale"), new("d", "Tay's Cafe", new(new("Diabolos", "Lavender Beds", 9, 30, 0, 0, false), null, null, [])));
        Partake.Record(cache, [new("e", "Tays Cafe", Now, Now.AddHours(3), "Diabolos", "Crystal", "Lavender Beds W8 P31", [])], Now);

        var ad = cache.SeenAd(ListingSource.Xivpf, "tay", text, "Diabolos", Now);

        Assert.Equal(title, ad.Title);
        Assert.Equal(text, ad.TitleLine);
    }

    // A venue that gives only its ward isn't at every address in it, nor at an ad's ward alone
    [Fact]
    public void AVenueWithOnlyAWardNamesNoAd()
    {
        // revert-check: not revert-sensitive (these titles stay as they were; it guards against naming an ad by too little)
        Record(Venue("The Vale", plot: 0));

        Assert.Equal(Own("Love Bites! at THE VALE | Siren Empyreum W16"), Ad("Love Bites! at THE VALE | Siren Empyreum W16").Title);
    }

    [Theory]
    [InlineData("Edge", "Party Edgewater", false)]
    [InlineData("Edge", "Party Knowledge", false)]
    [InlineData("Edge", "Party Edge2", false)]
    [InlineData("Edge", "Party Edgewater, EDGE!", true)]
    [InlineData("The Edge", "Party on the edge", true)]
    [InlineData("The Edge", "Party EDGE", true)]
    [InlineData("The", "Party at The", true)]
    [InlineData("Ｖｅｌｖｅｔ Room", "Party VELVET ROOM", true)]
    [InlineData("Siren's Cove", "Party SIRENS COVE", true)]
    [InlineData("Sirens Cove", "Party Siren’s Cove", true)]
    [InlineData("Flourish & Fable", "Party ≪Flourish&Fable≫", true)]
    [InlineData("Flourish and Fable", "Party Flourish & Fable", true)]
    [InlineData("Placeholder Resort", "Party Placeholder - Resort", true)]
    [InlineData("Sunbloom Café", "Party SUNBLOOM CAFE", true)]
    [InlineData("CafeOffStream", "Party CafeOffStream内併設", true)]
    [InlineData("水族館", "Party レポリット水族館、", true)]
    [InlineData("Velvet Room", "Party\nin the Velvet Room", true)]
    [InlineData("★", "Party ★ now", false)]
    public void TheNameIsMatchedAsWholeWords(string venue, string text, bool named)
    {
        Record(Venue(venue));
        var ad = Ad(text + " | Siren Empyreum W16 P20");

        if (named)
            Assert.Equal(venue, ad.Title);
        else
            Assert.NotEqual(venue, ad.Title);
        Assert.Equal(named ? 0 : 1, read);
    }

    [Fact]
    public void OfVenuesSharingAnAddressTheOneNamedTitlesTheAd()
    {
        Record(Venue("Florette Solarium", id: "a"), Venue("Florette Athenaeum", id: "b"));

        Assert.Equal("Florette Athenaeum", Ad("FLORETTE ATHENAEUM | Siren Empyreum W16 P20").Title);
        Assert.Equal("Florette Solarium", Ad("FLORETTE SOLARIUM | Siren Empyreum W16 P20").Title);
        Assert.Equal("Gala! Florette Solarium and Florette Athenaeum", Ad("Gala! Florette Solarium and Florette Athenaeum | Siren Empyreum W16 P20").Title);
    }

    [Fact]
    public void AVenueListedTwiceUnderOneNameTitlesTheAd()
    {
        Record(Venue("The Vale", id: "a"), Venue("The Vale", id: "b"));

        Assert.Equal("The Vale", Ad(EventAd).Title);
    }

    // The browser lists it at the first, where another venue's name would be wrong
    [Fact]
    public void OnlyTheAdsFirstAddressCounts()
    {
        Record(Venue("The Vale"));

        Assert.Equal("The Vale", Ad("Love Bites! THE VALE | Siren Empyreum W16 P20 / Siren Mist W3 P4").Title);
        Assert.Equal(Own("Love Bites! THE VALE | Siren Mist W3 P4 / Siren Empyreum W16 P20"), Ad("Love Bites! THE VALE | Siren Mist W3 P4 / Siren Empyreum W16 P20").Title);
    }

    [Fact]
    public void AnApartmentIsToldFromTheOneInTheSubdivision()
    {
        Record(Venue("The Vale", plot: 0, apartment: 12, subdivision: true));

        Assert.Equal("The Vale", Ad("Love Bites! THE VALE | Siren Empyreum W16 Subdivision Apartment 12").Title);
        Assert.Equal(Own("Love Bites! THE VALE | Siren Empyreum W16 Apartment 12"), Ad("Love Bites! THE VALE | Siren Empyreum W16 Apartment 12").Title);
    }

    // Each change to the venues after the ad was titled; what was read from the ad's text is kept through them
    [Fact]
    public void AnAdAlreadyTitledFollowsTheVenues()
    {
        var ad = Ad(EventAd);
        Assert.Equal(Own(EventAd), ad.Title);

        Record(Venue("The Vale"));
        Assert.Equal("The Vale", ad.Title);

        Record(Venue("Vampires & Trivia"));
        Assert.Equal("Vampires & Trivia", ad.Title);

        Record(Venue("Another Name"));
        Assert.Equal(Own(EventAd), ad.Title);

        Record(Venue("The Vale", plot: 21));
        Assert.Equal(Own(EventAd), ad.Title);

        Record(Venue("The Vale"));
        Assert.Equal("The Vale", ad.Title);

        ad.Favourite = true;
        cache.ClearUnmarked();
        Assert.Equal(Own(EventAd), ad.Title);
        Assert.Equal(1, read);
    }

    [Fact]
    public void AnAdWithNewTextOrWorldIsLookedUpAgain()
    {
        const string text = "Love Bites! VELVET ROOM | Empyreum W16 P20";
        Record(Venue("Velvet Room"));
        Assert.Equal("Velvet Room", Ad(text).Title);

        Assert.Equal(Own(text), cache.SeenAd(ListingSource.InGamePartyFinder, "ad", text, "Faerie", Now).Title);
        Assert.Equal("Velvet Room", Ad(text).Title);
        Assert.Equal(Own("Love Bites! VELVET ROOM | Empyreum W16 P21"), Ad("Love Bites! VELVET ROOM | Empyreum W16 P21").Title);
    }

    [Fact]
    public void AnAdWhoseTitleFailsIsToldOfOnceAsVenuesChange()
    {
        var failures = 0;
        var failing = new ListingCache { Parser = TestGazetteer.Parser, TitleAd = (_, _, _, _) => throw new InvalidOperationException("planted"), TextFailed = _ => failures++ };
        var ad = failing.SeenAd(ListingSource.InGamePartyFinder, "ad", EventAd, "Siren", Now);

        Assert.Equal(EventAd[..59] + "…", ad.Title);
        FfxivVenues.Record(failing, [Venue("Another Name")], Now);
        Assert.Equal(EventAd[..59] + "…", ad.Title);
        FfxivVenues.Record(failing, [Venue("The Vale")], Now);
        Assert.Equal("The Vale", ad.Title);
        Assert.Equal(1, failures);
    }

    // The ad's address is kept though reading its title failed
    [Fact]
    public void AnAdWhoseTitleFailsIsStillTitledByAVenueRenamedLater()
    {
        var failing = new ListingCache { Parser = TestGazetteer.Parser, TitleAd = (_, _, _, _) => throw new InvalidOperationException("planted") };
        FfxivVenues.Record(failing, [Venue("Another Name")], Now);
        var ad = failing.SeenAd(ListingSource.InGamePartyFinder, "ad", EventAd, "Siren", Now);
        Assert.Equal(ListingDetails.Shorten(EventAd), ad.Title);

        FfxivVenues.Record(failing, [Venue("The Vale")], Now);

        Assert.Equal("The Vale", ad.Title);
    }

    // Text the normaliser fails on is read as sent, and half an emoji in it can't be compared with a name
    [Fact]
    public void AnAdWhoseTextCannotBeComparedKeepsTheTitleReadBefore()
    {
        var failures = 0;
        var failing = new ListingCache
        {
            Parser = TestGazetteer.Parser,
            NormaliseAd = _ => throw new InvalidOperationException("planted"),
            TitleAd = (_, _, _, _) => EventTitle,
            TextFailed = _ => failures++,
        };
        var ad = failing.SeenAd(ListingSource.InGamePartyFinder, "ad", EventAd + " \ud83d", "Siren", Now);
        Assert.Equal(EventTitle, ad.Title);
        var before = failures;

        FfxivVenues.Record(failing, [Venue("The Vale")], Now);

        Assert.Equal(EventTitle, ad.Title);
        Assert.Equal(before + 1, failures);
    }

    // A fetch changes the venues for every cached ad at once
    [Fact]
    public void AnAdIsNotParsedAgainWhenVenuesChange()
    {
        // revert-check: not revert-sensitive (without venue names nothing is parsed for them; it guards against parsing every ad again at each fetch)
        Record(Venue("The Vale", plot: 1));
        var ad = Ad(EventAd);
        _ = ad.Title;
        Record(Venue("The Vale", plot: 2));
        _ = ad.Title; // first-call setup out of the way
        Record(Venue("The Vale", plot: 3));

        var before = GC.GetAllocatedBytesForCurrentThread();
        _ = ad.Title;
        var again = GC.GetAllocatedBytesForCurrentThread() - before;
        _ = TestGazetteer.Parser.Parse(ad.Normalised, "Siren");
        var parsing = GC.GetAllocatedBytesForCurrentThread() - before - again;

        Assert.True(again * 2 < parsing, $"{again} bytes to title the ad again, {parsing} to parse it");
    }

    [Fact]
    public void WithoutAParserVenuesAreLeftUnread()
    {
        // revert-check: not revert-sensitive (without venue names nothing is read; it guards against reading them too early)
        var failures = 0;
        var unparsed = new ListingCache { TextFailed = _ => failures++ };

        FfxivVenues.Record(unparsed, [Venue("The Vale")], Now);

        Assert.Equal(0, failures);
    }

    // The plugin loads the cache, then gives it the parser
    [Fact]
    public void VenuesLoadedBeforeTheParserTitleAds()
    {
        Record(Venue("The Vale"));
        Ad(EventAd);
        var loaded = SavedFiles.Load(SavedFiles.All(cache));
        var ad = loaded.Find(ListingSource.InGamePartyFinder, "ad")!;
        Assert.NotEqual("The Vale", ad.Title);

        loaded.Parser = TestGazetteer.Parser;

        Assert.Equal("The Vale", ad.Title);
    }

    [Fact]
    public void AVenueWithoutALocationIsPassedOver()
    {
        Record(new("a", "The Vale", new(null, null, null, [])), Venue("The Vale"));

        Assert.Equal("The Vale", Ad(EventAd).Title);
    }
}
