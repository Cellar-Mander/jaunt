using Jaunt.Core.Listings;
using Jaunt.Core.Text;

namespace Jaunt.Core.Tests;

/// <summary>An ad's line as its title: whole but for what is certainly no name at its ends, and never cut at a word.</summary>
public class AdLineTests
{
    private static readonly DateOnly Seen = new(2026, 12, 13);

    private static string Trimmed(string ad, string listedOn = "Siren")
    {
        var normalised = PartyFinderText.Normalise(ad);
        IReadOnlyList<Range> parsed = [.. OpeningTimes.Ranges(normalised.Text, Seen), .. TestGazetteer.Parser.Ranges(normalised, listedOn)];
        return AdLine.Trim(ListingDetails.FirstLine(normalised), parsed, TestGazetteer.Parser.NamesOnlyWorlds);
    }

    [Theory]
    // Once titled "Looking for a cozy place to" and "Want a quiet place to" in game: a tag word in a sentence cut it
    [InlineData("Looking for a cozy place to afk or a good group spot to hang out? Tays Cafe is open! Crystal | Diabolos | LB | W9 | P31 | ENJOY!", "Looking for a cozy place to afk or a good group spot to han…")]
    [InlineData("Want a quiet place to afk or hang with friends? Tay's Cafe is open! Enjoy the calm atmosphere! Crystal Diabolos LB W9 P31", "Want a quiet place to afk or hang with friends? Tay's Cafe…")]
    public void ASentenceIsNeverCutAtAWord(string ad, string expected) =>
        Assert.Equal(expected, ListingDetails.Title(PartyFinderText.Normalise(ad), TestGazetteer.Parser, "Diabolos", new DateOnly(2026, 12, 16)));

    [Theory]
    // Ads outside the corpus, most of them real, once titled by a part of their name or by other text
    [InlineData("18+ BAR A DEMON'S DEN | 6PM 9PM EST | Halicarnassus Mist W 21 P 1 | 3 Floors themed Bars - LGBTQ+ Friendly", "Halicarnassus")]
    [InlineData("226 CLUB 11-2AM est GAMES, MUSIC & MORE!", "Siren")]
    [InlineData("Lucid Dream's sushi and bathhouse your favorite venue is now open. Come see us @ primal famfrit Shirogane W13P48 until 00h", "Famfrit")]
    [InlineData("It's our last night of the Weekend of Gift Giving over at Crystal > Mateus > Emp > W9 > P42! Info: starlight-initiative.carrd.co", "Mateus")]
    [InlineData("Goblin stray looking to make pals. Let's yap and drink by the fire", "Mateus")]
    [InlineData("[fc] Bookwyrm Treasure Trove is recruiting treasure hunters", "Siren")]
    [InlineData("[Art Commissions Open!] https://vgen.co/itjustani", "Siren")]
    [InlineData("Serenity 2 year Anniversary and Christmas party. Prize giveaways!", "Siren")]
    [InlineData("<Ahoy!> is recruiting! Looking for a social, active, casual FC", "Siren")]
    [InlineData("Come check out my apt | Drinks | Gamba", "Siren")]
    [InlineData("[FC] Starlit Cactuars recruiting | Mount farms | Discord events | Playful members", "Siren")]
    [InlineData("[CWLS] :- Azem_Legacy -: Dungeons Daily Roulettes Treasure maps, light RP", "Siren")]
    [InlineData("CELESTIAL 3 Year Anniversary IS OPEN | 7 Venues", "Siren")]
    [InlineData("RAVISH 3 Hours of TECHNO & Tentacles from 9pm EDT", "Siren")]
    [InlineData("YEAR END BEACH PARTY 16 Venues are in!", "Siren")]
    public void AnAdWithNothingCertainAtItsEndsKeepsItsLine(string ad, string listedOn) =>
        Assert.Equal(ListingDetails.FirstLine(PartyFinderText.Normalise(ad)), Trimmed(ad, listedOn));

    [Theory]
    // Real ads outside the corpus, once titled by a part of their name or by other text
    [InlineData("[RP] 404 Bar | 9pm ET TONIGHT | Underground Bar Bard Band", "Ultros", "404 Bar | 9pm ET TONIGHT | Underground Bar Bard Band")]
    [InlineData("[NSFW RP] The Maid's Basin has been reborn. It's gone spicy again... Mat Goblet W13 P13", "Mateus", "The Maid's Basin has been reborn. It's gone spicy again... Mat Goblet W13 P13")]
    [InlineData("[Balmung] <BLACK IVY> lounge and host club Forbidden Forest!Join us tonight from 6-9 pm EDT at Shiro W21P13!", "Balmung", "<BLACK IVY> lounge and host club Forbidden Forest!Join us tonight from 6-9 pm EDT at Shiro W21P13!")]
    [InlineData("[RP-18+] {Midnight Echoes - Open Tonight} 8pm-12am [EST] Lav Beds W4 P6 Mateus | Live Music", "Mateus", "{Midnight Echoes - Open Tonight} 8pm-12am [EST] Lav Beds W4 P6 Mateus | Live Music")]
    [InlineData("[RP][COEURL] | KYOUKAI BATHHOUSE! Mortals & Otherworldly Welcome| OPEN NOW! | Mists W9 P59", "Coeurl", "KYOUKAI BATHHOUSE! Mortals & Otherworldly Welcome| OPEN NOW!")]
    [InlineData("[Ultros][FC] Odds & Ends <Misc.> is a Social-PvE group looking for friends to join us!", "Ultros", "[FC] Odds & Ends <Misc.> is a Social-PvE group looking for friends to join us!")]
    [InlineData("[Cuchulainn] <BLACK IVY>Lounge and Host Club | Bath House | Join us tonight 6:30-9:30 pm EST | LB W13 P27!", "Cuchulainn", "<BLACK IVY>Lounge and Host Club | Bath House | Join us tonight 6:30-9:30 pm EST")]
    [InlineData("[Library RP] The Ethereal Athenaeum opened. it's doors are open once more! Mat | LB | W1 | P58", "Mateus", "[Library RP] The Ethereal Athenaeum opened. it's doors are open once more!")]
    [InlineData("[ART] The Prancing Moogle's weekly Art Party returns? Let us cheer on your comission work! Brynhildr Goblet W8P6 5PM PST", "Brynhildr", "[ART] The Prancing Moogle's weekly Art Party returns? Let us cheer on your comission work!")]
    // Brackets of only tags or worlds, at either end, one after another
    [InlineData("[SFW RP] The Velvet Room", "Siren", "The Velvet Room")]
    [InlineData("(18+) [Crystal - Balmung] The Velvet Room", "Siren", "The Velvet Room")]
    [InlineData("The Velvet Room [RP | Siren] (21+)", "Siren", "The Velvet Room")]
    [InlineData("【RP】【Typhon】フリーカンパニー「Encounter Unit」募集", "Typhon", "フリーカンパニー「Encounter Unit」募集")]
    [InlineData("|[18+]| The Velvet Room", "Siren", "The Velvet Room")]
    // A time or address in a bracket, alone or with tags
    [InlineData("[9PM EST] The Velvet Room (open Siren Mist W5 P12)", "Siren", "The Velvet Room")]
    // An address or time set off by a mark, and the marks left over
    [InlineData("The Velvet Room | 9pm EST | Siren Mist W5 P12", "Siren", "The Velvet Room")]
    [InlineData("The Velvet Room - Siren Mist W5 P12 |", "Siren", "The Velvet Room")]
    [InlineData("The Velvet Room, Siren Mist W5 P12", "Siren", "The Velvet Room")]
    [InlineData("The Velvet Room @ Siren Mist W5 P12", "Siren", "The Velvet Room")]
    [InlineData("The Velvet Room is open! Siren Mist W5 P12", "Siren", "The Velvet Room is open!")]
    [InlineData("Siren Mist W5 P12 | The Velvet Room", "Siren", "The Velvet Room")]
    [InlineData("Siren Mist W5 P12! The Velvet Room", "Siren", "The Velvet Room")]
    [InlineData("9pm EST - The Velvet Room", "Siren", "The Velvet Room")]
    // A time right before a bracket is another part, not one in it
    [InlineData("The Velvet Room | 9pm EST(18+)", "Siren", "The Velvet Room")]
    // Past one that isn't set off from the next, to one that is
    [InlineData("The Velvet Room | 9pm EST Siren Mist W5 P12", "Siren", "The Velvet Room")]
    public void WhatIsCertainlyNoNameGoesFromTheEnds(string ad, string listedOn, string expected) =>
        Assert.Equal(expected, Trimmed(ad, listedOn));

    [Theory]
    // A sentence goes on into the time or address, so taking it would leave "open until"
    [InlineData("The Velvet Room is open until 3am EST")]
    [InlineData("Come see us at Siren Mist W5 P12")]
    [InlineData("9pm EST The Velvet Room")]
    [InlineData("The Velvet Room | Open: 9pm EST")]
    // A comma joins two of them, so neither goes when the other can't
    [InlineData("The Velvet Room is open until 3am EST, Siren Mist W5 P12")]
    [InlineData("9pm EST, Siren Mist W5 P12 The Velvet Room")]
    // A bracket with any other word may hold the name, and one inside the line stays
    [InlineData("[Cafe RP] The Velvet Room")]
    [InlineData("[FC] The Velvet Room")]
    [InlineData("[54] The Velvet Room")]
    [InlineData("The [RP] Velvet Room")]
    [InlineData("[★] The Velvet Room")]
    [InlineData("[RP The Velvet Room")]
    // What is before a bracket or quote still open stays with it
    [InlineData("The Velvet Room (DJs | 9pm EST, bar)")]
    [InlineData("\"The Velvet Room | 9pm EST\"")]
    // Nothing else is left, or only tags or worlds are
    [InlineData("[18+] [RP]")]
    [InlineData("Siren Mist W5 P12")]
    [InlineData("OPEN NOW | Siren Mist W5 P12")]
    [InlineData("RP | 9pm EST")]
    [InlineData("Siren | 9pm EST | ★ 7")]
    [InlineData("★ 7 | 9pm EST")]
    [InlineData("- The Velvet Room -")]
    [InlineData("")]
    public void TheLineStaysWhole(string ad) => Assert.Equal(ListingDetails.FirstLine(PartyFinderText.Normalise(ad)), Trimmed(ad));

    [Theory]
    [InlineData("rp")]
    [InlineData("18")]
    [InlineData("21")]
    [InlineData("sfw")]
    [InlineData("nsfw")]
    [InlineData("immersive")]
    [InlineData("heavy")]
    [InlineData("lgbtq")]
    [InlineData("lgbtqia")]
    [InlineData("ooc")]
    [InlineData("only")]
    [InlineData("non")]
    [InlineData("afk")]
    [InlineData("open")]
    [InlineData("now")]
    public void ABracketOfATagGoes(string tag)
    {
        Assert.Equal("The Velvet Room", Trimmed($"[{tag}] The Velvet Room"));
        Assert.Equal("The Velvet Room", Trimmed($"The Velvet Room ({tag.ToUpperInvariant()})"));
    }
}
