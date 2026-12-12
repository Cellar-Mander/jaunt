using Jaunt.Core.Listings;

namespace Jaunt.Core.Tests;

/// <summary>The name an ad leads with, from the shapes Party Finder ads take.</summary>
public class AdNamesTests
{
    [Theory]
    // Leading tags in brackets are passed over; the first segment names the venue, cut where the ad says it's open or when
    [InlineData("[SFW RP] Tipsy Whispers coffee lounge 8PM-12AM EST Hali/LB/W21/P11", "Tipsy Whispers coffee lounge")]
    [InlineData("[21+ RP] Ruby Hearts | 8pm-2am EST | RP Bar, Music | Dyna - Hali - Shiro - W7- P37", "Ruby Hearts")]
    [InlineData("(18+) The Cuddle Puddle is open now Jen, Gob w6p38", "The Cuddle Puddle")]
    [InlineData("{RP 18+} CALLISTO-POPUP! GAMBA & VIBES! Raff LB W8 P57", "CALLISTO-POPUP")]
    // A bracket with no tag in it is the name
    [InlineData("[TWINKBUCKS CAFE ] RP Cafe Open Now 6pm-8:30pm EST Raff|Emp|w24|p46", "TWINKBUCKS CAFE")]
    [InlineData("【Nu Memoria】Ton Mist W13 P32 | Midnight Dive Bar", "Nu Memoria")]
    [InlineData("[Cafe RP] The Laughing Catte is OPEN! Mat | Shiro | W2 | P38", "The Laughing Catte")]
    [InlineData("[9PM ST] | THE NIGHTBLOOM | Loui Mist W2P35 | 18+ bathhouse", "THE NIGHTBLOOM")]
    // Only square and corner brackets hold a name; a bracket of any other kind ends the search
    [InlineData("(Cozy Corner) Open late Mist W2 P3", null)]
    // Segments of only tags are passed over
    [InlineData("OPEN NOW! The Rainbow Rose cabaret, LGBTQ+ friendly", "The Rainbow Rose cabaret")]
    [InlineData("18+ | Aurora Borealis Club | Open 8pm-1am CST | Ada Shiro w11p19", "Aurora Borealis Club")]
    [InlineData("NOW MOONFLOWER | Bass Without Borders | Alpha-Mist-W6-P2", "MOONFLOWER")]
    // A run in capitals ends where the ad goes on in lower case
    [InlineData("VALKYRIE Primal Ultros LB W19 P58 Cute glams", "VALKYRIE")]
    [InlineData("THE RED MONKEY Bar & Lounge Cozy vibes LEVI/SHIRO/W13/P47", "THE RED MONKEY")]
    // but a name of two words is kept whole, and "New" or "Ad" starts a name rather than tags it
    [InlineData("VELVET Lounge | Siren Mist W3 P12", "VELVET Lounge")]
    [InlineData("New Moon Cafe | Siren Mist W3 P12", "New Moon Cafe")]
    [InlineData("Ad Astra | Siren Mist W3 P12", "Ad Astra")]
    // An age or rating after the name ends it
    [InlineData("VixXxeN OPEN 18+ NSFW Dynamis - Kraken Empyreum W12 P2", "VixXxeN")]
    [InlineData("Velvet Temptress 18+ NSFW DJs Kraken Empyreum W12 P2", "Velvet Temptress")]
    // A time, day or "is open" ends it, and one before it is passed over
    [InlineData("TONIGHT at 9pm EST WIDOW'S WEAVE 18+ CEMETERY VENUE GOL | LB | W19, P58", "WIDOW'S WEAVE")]
    [InlineData("Cat's Garden Café is Open Light/Twin/L.B/W24/P36", "Cat's Garden Café")]
    [InlineData("SELUNE 2nd Anniversary Sunday 6pm ST Light Alpha Goblet W3 P60", "SELUNE")]
    [InlineData("Nebula 9p-1aEST Golem LB P3 W3", "Nebula")]
    [InlineData("Starlit Hall from 7 to 10 Golem LB P3 W3", "Starlit Hall")]
    [InlineData("Starlit Hall this Friday Golem LB P3 W3", "Starlit Hall")]
    [InlineData("Starlit Hall on Fri. Golem LB P3 W3", "Starlit Hall")]
    [InlineData("EPSILON 50M DRT Kraken|Mist|W19|P2", "EPSILON")]
    [InlineData("Starlit Hall 8 - 11 Golem LB P3 W3", "Starlit Hall")]
    [InlineData("Starlit Hall 8:30 EST Golem LB P3 W3", "Starlit Hall")]
    // An ampersand is part of the name, and an ordinal isn't a time
    [InlineData("Sip & Brew cafe | Cac LB W19 P51", "Sip & Brew cafe")]
    [InlineData("21st Century Club | Mist W3 P12", "21st Century Club")]
    [InlineData("Starlit Hall 11st Mist W3 P12", "Starlit Hall")]
    [InlineData("Starlit Hall 1ST Mist W3 P12", "Starlit Hall")]
    // A bracketed name may have a number in it, but not an age or a time
    [InlineData("[Club 1999] Mist W3 P12 retro night", "Club 1999")]
    // An event at a venue keeps both, joined as written, when short, else the venue
    [InlineData("BINGO NIGHT @ THE DOG HAUS Malboro Gob W17 P43 Join us 10pm-2am EST", "BINGO NIGHT @ THE DOG HAUS")]
    [InlineData("Winter Wonderland Glam Contest at The Starlight Market | Gob W7", "The Starlight Market")]
    [InlineData("@ Club Pulse | Crystal, Diabolos, Mist W26 P45", "Club Pulse")]
    [InlineData("Karaoke Night at 9 | Club Pulse | Mist W26 P45", "Karaoke Night")]
    [InlineData("Cafe at the End | Mist W3 P12", "Cafe at the End")]
    // A dash beside a space separates; one inside a word doesn't
    [InlineData("Cryptonite - Dancing through the decades! - Zodiark-LB-W17/P58", "Cryptonite")]
    [InlineData("Club Rose-Gold -Zodiark-LB-W17/P58", "Club Rose-Gold")]
    [InlineData("1-UP Arcade Mist W10 P5", "1-UP")]
    [InlineData("Club Rose~ Zodiark LB", "Club Rose")]
    [InlineData("Club Rose — Zodiark LB", "Club Rose")]
    // Too long or no letters: no name
    [InlineData("Please visit our Medieval Tavern and leave a message in the book Omega Goblet W30 P18", null)]
    [InlineData("18+ | 404", null)]
    [InlineData("", null)]
    // Japanese ads give a name only in brackets, passing over one too short to be a name
    [InlineData("雑談BAR【BACKBEAT】Ridill エンピ3-11|アメリカンスタイルの小さなBAR", "BACKBEAT")]
    [InlineData("Bar「Plat」 Gaia-ifritエンピ1-55 休憩・雑談・放置", "Plat")]
    [InlineData("寒いのでココアでも飲みながらのんびり雑談しませんか フェンリル・エンピ17ー6", null)]
    [InlineData("【売】黄金ジェム納品証【雑談店】 Tiamatミスト3区", "雑談店")]
    public void ReadsTheNameTheAdLeadsWith(string line, string? expected) => Assert.Equal(expected, AdNames.Find(line));

    [Fact]
    public void ANameOfExactlyTheLimitIsKept()
    {
        var name = "A" + new string('b', AdNames.MaxLength - 1);
        Assert.Equal(name, AdNames.Find($"[{name}] Mist W1 P1"));
        Assert.Null(AdNames.Find($"[{name}b] Mist W1 P1"));
    }

    [Fact]
    public void ANameOfTwoCharactersIsKeptAndOfOneIsNot()
    {
        Assert.Equal("Ab", AdNames.Find("[Ab] Mist W1 P1"));
        Assert.Null(AdNames.Find("[A] Mist W1 P1"));
    }

    [Fact]
    public void AnUnclosedBracketIsReadAsText() =>
        Assert.Equal("The Den", AdNames.Find("[The Den | Mist W1 P1"));
}
