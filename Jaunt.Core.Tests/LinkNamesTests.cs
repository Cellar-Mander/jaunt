using Jaunt.Core.Listings;
using Jaunt.Core.Text;

namespace Jaunt.Core.Tests;

public class LinkNamesTests
{
    private static string? Find(string ad)
    {
        var normalised = PartyFinderText.Normalise(ad);
        return LinkNames.Find(normalised.Text, WebLinks.Find(normalised));
    }

    [Fact]
    public void ANameTooLongIsCutToTheWordsTheLinkSpells() =>
        Assert.Equal("The Warden's Grace", ListingDetails.Title("The Warden's Grace Goldsmithing & Jewelry Shop is Open! 7-9 PM EST. Dia, Mist, Ward 26, Plot 53. thewardensgrace.carrd.co"));

    [Theory]
    [InlineData("CARNIVORA: Venomous Femme Fatale @ THE VALE | 7-10p EST | thevale.carrd.co", "THE VALE")]
    [InlineData("Elegant Courts | Live Music | Bar | THE EMPRESS | MONDAYS | 18+ RP | the-empress.crd.co", "THE EMPRESS")]
    [InlineData("Ultros | 404 Bar opens at 9pm EST | Mist W5 P12 | 404bar.carrd.co", "404 Bar")]
    public void TheVenueTheLinkSpellsTitlesTheAd(string ad, string name) =>
        Assert.Equal(name, ListingDetails.Title(ad));

    [Fact]
    public void AWorldTheLinkSpellsIsNoVenue()
    {
        // The link's "garuda" is the world, so the title is the line
        var normalised = PartyFinderText.Normalise("[KFC] Open now!!! Garuda, Mist Ward 27 Plot 44 garudakfc.carrd.co");
        Assert.Equal("Garuda", LinkNames.Find(normalised.Text, WebLinks.Find(normalised)));
        Assert.Equal(ListingDetails.Shorten(normalised.Text), ListingDetails.Title(normalised, TestGazetteer.Parser, "Garuda", new DateOnly(2026, 11, 6)));
    }

    [Fact]
    public void AnOwnDomainCounts() =>
        Assert.Equal("FLORETTE SOLARIUM", Find("FLORETTE SOLARIUM Immersive RP Lounge 11/05 ・ 4-8 PM EST florettesolarium.com"));

    [Fact]
    public void ASlugNoWordsSpellLeavesTheTitleAsItWas()
    {
        const string ad = "Moonlit Garden | open 9pm EST | Mist W5 P12 | Goblet";
        Assert.Equal(ad, ListingDetails.Title(ad + "\rmlgdn.carrd.co"));
        Assert.Null(Find("Open 9pm EST | Mist W5 P12 | mlgdn.carrd.co"));
    }

    [Fact]
    public void WordsSpellingTheStartOfTheSlugNameTheAd() =>
        Assert.Equal("BLUSH", Find("<BLUSH> is an 18+ Heavy-RP lounge. Open tonight! blushvenue.carrd.co"));

    [Fact]
    public void WordsSpellingTheStartOfTheSlugThatGoOnUnspelledAreNoName()
    {
        // revert-check: not revert-sensitive (the run "Apollo Night Club" goes on past what the slug spells, so the title is the line as before)
        Assert.Equal("Apollo Night Club and Casino", ListingDetails.Title("Apollo Night Club and Casino\rOpen 9pm EST apolloncc.org"));
        Assert.Null(Find("Hearth & Honey bakery opens tonight! hearthnhoney.carrd.co"));
    }

    [Fact]
    public void TheLongestStartSpelledWins() =>
        Assert.Equal("Moonlit Trading", Find("Moonlit | the Moonlit Trading | hunters for hire moonlittradingco.carrd.co"));

    [Fact]
    public void AnApostropheSAfterTheSlugIsTheSentences() =>
        Assert.Equal("Starlight Initiative", Find("Join us for the Starlight Initiative's Weekend of Gift Giving! starlight-initiative.carrd.co"));

    [Fact]
    public void AnApostropheTheSlugSpellsAroundIsKept()
    {
        Assert.Equal("Widow's", Find("Come by Widow's tonight! widows.carrd.co"));
        Assert.Equal("Tigress' Den", Find("18+ RP | Tigress' Den is open | tigressden.carrd.co"));
    }

    [Theory]
    [InlineData("In-game events and meetups happening in a server near you! ffxivevents.com")]
    [InlineData("The Vermillion Star Society, an Ishgardian dragon cult vermillion.carrd.co")]
    [InlineData("NOW OPEN [P hox ie' s] Single Mingle Night phoxie.carrd.co")]
    [InlineData("Night 1 of Gift Giving | Toast.carrd.co")]
    [InlineData("Toast.carrd.co | Night 1 of Gift Giving")]
    public void OneWordInASentenceSplitLettersOrTheLinkItselfNameNothing(string ad) =>
        Assert.Null(Find(ad));

    [Fact]
    public void AWordAloneEndingTheRunNamesTheAd() =>
        Assert.Equal("Toast", Find("SEDIRA & THE GROWLERS are ON STAGE! /Toast is open! Goblin > LB > W14P8 toastffxiv.carrd.co"));

    [Fact]
    public void ARunNeverCrossesASeparator() =>
        Assert.Equal("Ivywild Ale", Find("Ivywild Ale | house open now ivywildalehouse.carrd.co"));

    [Fact]
    public void ANameTooLongForATitleIsNone() =>
        Assert.Null(Find("Averyveryverylongvenuenamethatgoesonandon Lounge averyveryverylongvenuenamethatgoesonandonlounge.com"));

    [Fact]
    public void ARunTooLongForATitleLeavesTheSearchGoingOn() =>
        Assert.Equal("Thelongestvenuenameeverwrittendownhere", Find("Thelongestvenuenameeverwrittendownhere Lounge | open | Thelongestvenuenameeverwrittendownhere | thelongestvenuenameeverwrittendownherelounge.com"));

    [Fact]
    public void ANameOfExactlyTheLimitIsKept()
    {
        // revert-check: not revert-sensitive (kills a surviving mutant: pins the 40-character limit)
        Assert.Equal("Abcdefghijabcdefghijabcdefghijabcdefghij", Find("Abcdefghijabcdefghijabcdefghijabcdefghij | abcdefghijabcdefghijabcdefghijabcdefghij.carrd.co"));
        Assert.Null(Find("Abcdefghijabcdefghijabcdefghijabcdefghijk | abcdefghijabcdefghijabcdefghijabcdefghijk.carrd.co"));
    }

    [Fact]
    public void ANameEndingTheAdIsRead()
    {
        Assert.Equal("The Warden's Grace", Find("thewardensgrace.carrd.co | The Warden's Grace"));
        Assert.Equal("The Warden's Grace", Find("thewardensgrace.carrd.co | The Warden's Grace."));
    }

    [Fact]
    public void ALoneDigitMaySpellTheSlug() =>
        Assert.Equal("Club 9", Find("Club 9 | open now | club9.carrd.co"));

    [Theory]
    [InlineData("Watch on Twitch tonight! twitch.tv/twitch")]
    [InlineData("Watch on Twitch tonight! www.twitch.tv/twitch")]
    [InlineData("Join our Discord! discord.gg/discord")]
    [InlineData("Book on PRTK prtk.gg/abc")]
    [InlineData("Menu at Bitly bit.ly/menu")]
    public void SharedSitesNeverNameTheAd(string tail)
    {
        // revert-check: not revert-sensitive ('shared sites name nothing, as before; only how it is asserted changed')
        Assert.Null(Find($"Bar Night | 9pm EST | {tail}"));
    }

    public static TheoryData<string> Shared() => [.. LinkNames.SharedHosts];

    [Theory]
    [MemberData(nameof(Shared))]
    public void EverySharedHostHasNoSlug(string host)
    {
        Assert.Null(LinkNames.Slug(new Uri($"https://{host}/venue")));
        Assert.Null(LinkNames.Slug(new Uri($"https://www.{host}/venue")));
    }

    [Theory]
    [InlineData("https://thewardensgrace.carrd.co", "thewardensgrace")]
    [InlineData("https://the-empress.crd.co/", "theempress")]
    [InlineData("https://www.florettesolarium.com", "florettesolarium")]
    [InlineData("https://virtue-xiv.club", "virtue")]
    [InlineData("https://toastffxiv.carrd.co", "toast")]
    [InlineData("https://xivtoast.carrd.co", "toast")]
    [InlineData("https://hearthstone-ffxiv.carrd.co", "hearthstone")]
    [InlineData("https://404bar.carrd.co", "404bar")]
    [InlineData("https://ABCD.CARRD.CO", "abcd")]
    public void TheSlugIsTheSitesOwnNameWithoutTheGame(string link, string slug) =>
        Assert.Equal(slug, LinkNames.Slug(new Uri(link)));

    [Theory]
    [InlineData("https://wahtaburger.my.canva.site")]
    [InlineData("https://venue.my.carrd.co")]
    [InlineData("https://m.twitch.tv/venue")]
    [InlineData("https://www.venue.carrd.com")]
    [InlineData("https://abc.carrd.co")]
    [InlineData("https://xiv.carrd.co")]
    [InlineData("https://localhost")]
    [InlineData("ftp://venue.com")]
    public void OtherHostsAndShortSlugsHaveNone(string link) =>
        Assert.Null(LinkNames.Slug(new Uri(link)));
}
