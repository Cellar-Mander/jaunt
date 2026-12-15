using Jaunt.Core.Listings;
using Jaunt.Core.Text;

namespace Jaunt.Core.Tests;

public class ListingDetailsTests
{
    [Theory]
    [InlineData("", "")]
    [InlineData("The Velvet Room", "The Velvet Room")]
    [InlineData("  The Velvet Room  \rSiren Mist W5 P12", "The Velvet Room")]
    [InlineData(" Bar\rOpen now", "ABC Bar")] // boxed letters decoded
    [InlineData("★★★\rThe Velvet Room", "The Velvet Room")] // a line of decoration only is dropped
    public void TitleIsTheFirstLine(string ad, string expected) =>
        Assert.Equal(expected, ListingDetails.Title(ad));

    [Fact]
    public void ATitleOfExactlyTheLimitIsKept()
    {
        var line = new string('a', ListingDetails.MaxTitleLength);
        Assert.Equal(line, ListingDetails.Title(line));
    }

    // Half an emoji is no valid text: normalising it, as search does, throws, and the entry was left out of the list
    [Theory]
    [InlineData(57, "🎄…")]
    [InlineData(58, "…")]
    public void ATitleIsNeverCutInsideAnEmoji(int before, string end)
    {
        var letters = new string('a', before);

        Assert.Equal(letters + end, ListingDetails.Shorten(letters + "🎄 Yule Ball"));
    }

    [Fact]
    public void ALongerTitleIsCutWithAnEllipsis()
    {
        var title = ListingDetails.Title(new string('a', ListingDetails.MaxTitleLength - 2) + " bcd");
        Assert.Equal(new string('a', ListingDetails.MaxTitleLength - 2) + "…", title);
        Assert.Equal(ListingDetails.MaxTitleLength - 1, title.Length);
    }

    [Fact]
    public void AnAdIsTitledByTheNameItLeadsWith()
    {
        Assert.Equal("Tipsy Whispers", ListingDetails.Title("[SFW RP] Tipsy Whispers | 8pm-12am EST | Hali LB W21 P11\rSecond line"));
        Assert.Equal("[SFW RP] Tipsy Whispers | 8pm-12am EST | Hali LB W21 P11", ListingDetails.FirstLine(PartyFinderText.Normalise("[SFW RP] Tipsy Whispers | 8pm-12am EST | Hali LB W21 P11\rSecond line")));
    }

    [Fact]
    public void AnAdWithNoNameIsTitledByItsFirstLineCut()
    {
        const string line = "Please come and visit our little tavern by the sea and stay a while, Siren Empyreum W16 P20";
        Assert.Equal(ListingDetails.Shorten(line), ListingDetails.Title(PartyFinderText.Normalise(line), TestGazetteer.Parser, "Siren", new DateOnly(2026, 11, 20)));
    }

    [Fact]
    public void ACachedAdKeepsItsWholeLineBesideItsTitle()
    {
        var ad = new CachedListing { Source = ListingSource.Xivpf, Id = "1", Description = "[SFW RP] Tipsy Whispers | Hali LB W21 P11\rMore" };

        Assert.Equal("Tipsy Whispers", ad.Title);
        Assert.Equal("[SFW RP] Tipsy Whispers | Hali LB W21 P11", ad.TitleLine);

        ad.Description = "Ruby Hearts | Hali LB W21 P11";
        Assert.Equal("Ruby Hearts", ad.Title);
        Assert.Equal("Ruby Hearts | Hali LB W21 P11", ad.TitleLine);
    }

    [Fact]
    public void ACachedAdIsTitledAgainOnceItsCacheHasAParser()
    {
        var cache = new ListingCache();
        var ad = cache.SeenAd(ListingSource.Xivpf, "1", "Come see us @ primal famfrit Shirogane W13P48 until 00h", "Famfrit", DateTimeOffset.UnixEpoch);
        Assert.Equal("Shirogane W13P48", ad.Title);

        cache.Parser = TestGazetteer.Parser;

        Assert.Equal("Come see us @ primal famfrit Shirogane W13P48 until 00h", ad.Title);
    }

    [Fact]
    public void ACachedAdIsTitledAgainWhenItsWorldChanges()
    {
        var cache = new ListingCache { Parser = TestGazetteer.Parser };
        var ad = cache.SeenAd(ListingSource.Xivpf, "1", "Starlit Hall Mist W3 P12 | Siren", "Siren", DateTimeOffset.UnixEpoch);
        Assert.Equal("Starlit Hall", ad.Title);

        var first = ad.Title;
        Assert.Same(first, ad.Title);

        // On another world, "Siren" is read as the world written after the address, and stays out of the name either way
        ad.ListedOn = "Lich";

        Assert.Equal("Starlit Hall", ad.Title);
        Assert.NotSame(first, ad.Title);
    }

    [Fact]
    public void AnAdKnownOnlyFromItsMarkIsTitledFromTheSavedLine()
    {
        // As saved before ads were titled by their name, and as saved since: the whole first line
        var ad = new CachedListing { Source = ListingSource.Xivpf, Id = "1", Title = "[SFW RP] Tipsy Whispers | Hali LB W21 P11" };

        Assert.Equal("Tipsy Whispers", ad.Title);
        Assert.Equal("[SFW RP] Tipsy Whispers | Hali LB W21 P11", ad.TitleLine);

        ad.Title = "Ruby Hearts | Hali LB W21 P11";
        Assert.Equal("Ruby Hearts", ad.Title);
    }

    [Fact]
    public void AnAdKnownOnlyFromItsMarkPassesOverTheWorldItIsListedOn()
    {
        // revert-check: not revert-sensitive ('guards passing over the world in a marked ad, which stays; only its ad changed shape')
        var cache = new ListingCache { Parser = TestGazetteer.Parser };
        var ad = new CachedListing { Source = ListingSource.Xivpf, Id = "1", Title = "[Cuchulainn] BLACK IVY | Bath House", Owner = cache };

        Assert.Equal("BLACK IVY", ad.Title);
    }

    [Fact]
    public void AListingThatIsNotAnAdIsTitledAsSent()
    {
        var venue = new CachedListing { Source = ListingSource.FfxivVenues, Id = "1", Title = "[SFW RP] Tipsy Whispers | Hali", Description = "Ruby Hearts" };

        Assert.Equal("[SFW RP] Tipsy Whispers | Hali", venue.Title);
        Assert.Equal("[SFW RP] Tipsy Whispers | Hali", venue.TitleLine);
    }

    [Fact]
    public void ParsesAddressesAndLinks()
    {
        var details = ListingDetails.Parse(TestGazetteer.Parser, "Velvet Room Mist W5 P12 discord.gg/velvet", "Siren");

        var address = Assert.Single(details.Addresses);
        Assert.Equal(new HousingAddress("Siren", WorldSource.Listing, District.Mist, 5, 12), address);
        Assert.Equal(new Uri("https://discord.gg/velvet"), Assert.Single(details.Links).Uri);
    }

    [Fact]
    public void AnAdIsNormalisedOncePerText()
    {
        var ad = new CachedListing { Source = ListingSource.Xivpf, Id = "1", Description = "\uE071\uE072 Bar\rMist W5 P12" };

        var first = ad.Normalised;
        Assert.Equal("AB Bar\nMist W5 P12", first.Text);
        Assert.Same(first, ad.Normalised);
        Assert.Equal("AB Bar", ad.Title);
    }

    [Fact]
    public void AnAdIsNormalisedAgainWhenItsTextChanges()
    {
        var ad = new CachedListing { Source = ListingSource.Xivpf, Id = "1", Description = "Old Bar" };
        _ = ad.Normalised;

        ad.Description = "New \uE072ar";

        Assert.Equal("New Bar", ad.Normalised.Text);
        Assert.Equal("New Bar", ad.Title);
    }
}
