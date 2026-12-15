using Jaunt.Core.Listings;
using Jaunt.Core.Text;

namespace Jaunt.Core.Tests;

/// <summary>
/// Ads outside the corpus, most of them real, that rules now gone once named: the ones no corpus ad
/// needs, and reading past a first segment of only tags. These pin the titles the ads get without them, right or wrong, and a change to one shows here.
/// </summary>
public class AdNamesRealAdsTests
{
    private static string Title(string ad, string listedOn) =>
        ListingDetails.Title(PartyFinderText.Normalise(ad), TestGazetteer.Parser, listedOn, new DateOnly(2026, 12, 13));

    [Theory]
    [InlineData("18+ BAR A DEMON'S DEN | 6PM 9PM EST | Halicarnassus Mist W 21 P 1 | 3 Floors themed Bars - LGBTQ+ Friendly", "Halicarnassus")]
    [InlineData("[RP] 404 Bar | 9pm ET TONIGHT | Underground Bar Bard Band", "Ultros")]
    [InlineData("226 CLUB 11-2AM est GAMES, MUSIC & MORE!", "Siren")]
    [InlineData("Lucid Dream's sushi and bathhouse your favorite venue is now open. Come see us @ primal famfrit Shirogane W13P48 until 00h", "Famfrit")]
    [InlineData("It's our last night of the Weekend of Gift Giving over at Crystal > Mateus > Emp > W9 > P42! Info: starlight-initiative.carrd.co", "Mateus")]
    [InlineData("[NSFW RP] The Maid's Basin has been reborn. It's gone spicy again... Mat Goblet W13 P13", "Mateus")]
    [InlineData("[Library RP] The Ethereal Athenaeum opened. it's doors are open once more! Mat | LB | W1 | P58", "Mateus")]
    [InlineData("Goblin stray looking to make pals. Let's yap and drink by the fire", "Mateus")]
    [InlineData("[Balmung] <BLACK IVY> lounge and host club Forbidden Forest!Join us tonight from 6-9 pm EDT at Shiro W21P13!", "Balmung")]
    [InlineData("[fc] Bookwyrm Treasure Trove is recruiting treasure hunters", "Siren")]
    [InlineData("[Art Commissions Open!] https://vgen.co/itjustani", "Siren")]
    [InlineData("Serenity 2 year Anniversary and Christmas party. Prize giveaways!", "Siren")]
    [InlineData("[RP-18+] {Midnight Echoes - Open Tonight} 8pm-12am [EST] Lav Beds W4 P6 Mateus | Live Music", "Mateus")]
    [InlineData("<Ahoy!> is recruiting! Looking for a social, active, casual FC", "Siren")]
    [InlineData("Come check out my apt | Drinks | Gamba", "Siren")]
    [InlineData("[RP][COEURL] | KYOUKAI BATHHOUSE! Mortals & Otherworldly Welcome| OPEN NOW! | Mists W9 P59", "Coeurl")]
    public void TitledByItsLine(string ad, string listedOn) =>
        Assert.Equal(ListingDetails.Shorten(ListingDetails.FirstLine(PartyFinderText.Normalise(ad))), Title(ad, listedOn));

    [Theory]
    // Known wrong: a label, the words after the name or an extra number is read as the name
    [InlineData("[ART] The Prancing Moogle's weekly Art Party returns? Let us cheer on your comission work! Brynhildr Goblet W8P6 5PM PST", "Brynhildr", "ART")]
    [InlineData("[FC] Starlit Cactuars recruiting | Mount farms | Discord events | Playful members", "Siren", "FC")]
    [InlineData("[CWLS] :- Azem_Legacy -: Dungeons Daily Roulettes Treasure maps, light RP", "Siren", "CWLS")]
    [InlineData("[Ultros][FC] Odds & Ends <Misc.> is a Social-PvE group looking for friends to join us!", "Ultros", "FC")]
    [InlineData("[Cuchulainn] <BLACK IVY>Lounge and Host Club | Bath House | Join us tonight 6:30-9:30 pm EST | LB W13 P27!", "Cuchulainn", "Lounge and")]
    [InlineData("CELESTIAL 3 Year Anniversary IS OPEN | 7 Venues", "Siren", "CELESTIAL 3")]
    [InlineData("RAVISH 3 Hours of TECHNO & Tentacles from 9pm EDT", "Siren", "RAVISH 3")]
    [InlineData("YEAR END BEACH PARTY 16 Venues are in!", "Siren", "YEAR END BEACH PARTY 16")]
    public void TitledWrongly(string ad, string listedOn, string title) => Assert.Equal(title, Title(ad, listedOn));
}
