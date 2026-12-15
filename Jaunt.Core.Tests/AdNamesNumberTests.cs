using Jaunt.Core.Listings;
using Jaunt.Core.Text;

namespace Jaunt.Core.Tests;

/// <summary>
/// A bare number after a name's first word goes on in the name, as "Night 2" or "FACTORY 54"; an age,
/// as "18+", or a count of what follows, as "3 Year Anniversary", ends it.
/// </summary>
public class AdNamesNumberTests
{
    [Fact]
    public void AnEventNightNumberStaysInItsTitle()
    {
        const string ad = "Night 2 of our Weekend of Gift Giving on Crystal > Mateus > Emp > W9 > P42! Let us grant your wishes! starlight-initiative.carrd.co";
        var title = ListingDetails.Title(PartyFinderText.Normalise(ad), TestGazetteer.Parser, "Mateus", new DateOnly(2026, 12, 13));
        Assert.Equal("Night 2 of our Weekend of Gift Giving", title);
    }

    [Theory]
    [InlineData("FACTORY 54 | Metal Venue Open TONIGHT 10p-1a ET | Full Bar", "FACTORY 54")]
    [InlineData("VOIDWAVE 82 || OPEN NOW ELECTRO SWING NIGHT || Light Odin Mist W7 P42", "VOIDWAVE 82")]
    [InlineData("Cache 4 Hashe Cafe - Friendsgiving 3-5pm EST!", "Cache 4 Hashe Cafe")]
    [InlineData("[18+, LGBTQ+] ARCANE 9 Post-Thanksgiving Pajama Party! Open now!", "ARCANE 9")]
    [InlineData("CLUB 13 - Goth/Industrial/Aggro - Live DJs", "CLUB 13")]
    public void ANumberInANameStaysInIt(string line, string expected) =>
        Assert.Equal(expected, AdNames.Find(line));

    [Theory]
    [InlineData("Simple Pleasures 18 Bath Lounge - Music, chat", "Simple Pleasures")]
    [InlineData("Lazy Lantern 21 RP lounge", "Lazy Lantern")]
    [InlineData("CELESTIAL 3 Year Anniversary IS OPEN | 7 Venues", "CELESTIAL")]
    [InlineData("Serenity 2 year Anniversary and Christmas party. Prize giveaways!", "Serenity")]
    [InlineData("RAVISH 3 Hours of TECHNO & Tentacles from 9pm EDT", "RAVISH")]
    [InlineData("YEAR END BEACH PARTY 16 Venues are in!", "YEAR END BEACH PARTY")]
    [InlineData("Starlit Hall 12 - 2 Golem LB P3 W3", "Starlit Hall")]
    public void AnAgeOrACountEndsTheName(string line, string expected)
    {
        // revert-check: not revert-sensitive ('the old rule ended a name at every bare number; this guards the ages and counts the new one keeps')
        Assert.Equal(expected, AdNames.Find(line));
    }

    [Theory]
    [InlineData("Athena's Bathhouse 18+ Krak Lav W21 P3| Sit for a bit", "Athena's Bathhouse")]
    [InlineData("Casual 21+ LGBTQ+ FC seeking members!", "Casual")]
    [InlineData("VixXxeN OPEN 18+ NSFW Dynamis - Kraken Empyreum W12 P2", "VixXxeN")]
    [InlineData("[RP] 404 Bar | 9pm ET TONIGHT | Underground Bar Bard Band", "404 Bar")]
    [InlineData("[Club 1999] Live DJs tonight", "Club 1999")]
    public void AgesAndNamesWithNumbersReadAsBefore(string line, string expected)
    {
        // revert-check: not revert-sensitive ('guards the ages and numbered names the bare-number rule must leave alone')
        Assert.Equal(expected, AdNames.Find(line));
    }

    [Theory]
    [InlineData("9-LIVES on Exo-Gob-W1-P60 OPEN NOW!", "Mateus", "9-LIVES")]
    [InlineData("Truth or Dare at Mateus, Mist, Ward 7, Plot 4", "Mateus", "Truth or Dare")]
    [InlineData("at | The Velvet Room | Mateus, Mist, Ward 7, Plot 4", "Mateus", "The Velvet Room")]
    public void OnOrAtBeforeACutAwayPlaceIsNoPartOfTheName(string ad, string listedOn, string expected) =>
        Assert.Equal(expected, ListingDetails.Title(PartyFinderText.Normalise(ad), TestGazetteer.Parser, listedOn, new DateOnly(2026, 12, 13)));
}
