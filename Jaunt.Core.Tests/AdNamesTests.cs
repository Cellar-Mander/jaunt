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
    // Only square and corner brackets hold a name; one in ( or <, tags or not, is passed over
    [InlineData("(Primal/Cafe/AFK) Tinctures and Teapots is now open! Come warm yourself", "Tinctures and Teapots")]
    [InlineData("<RP Venue> Ivywild Alehouse - Enjoy a drink beneath the Shroud!", "Ivywild Alehouse")]
    // A bracket with tags that goes on past a separator gives the name before it
    [InlineData("[RP-18+] {Midnight Echoes - Open Tonight} Live Music", "Midnight Echoes")]
    // A slash joins the text before it to the tags after as one more tag, as Relax/AFK, so the name is past the bracket
    [InlineData("[Relax/AFK] 『 Senpan Tea House 』is Open! Peace, quiet, & a good cup of tea.", "Senpan Tea House")]
    [InlineData("{Immerive RP/SFW} The Cozy Treehouse is open 8-11CST for books, warm drinks", "The Cozy Treehouse")]
    // A name doesn't start in lower case, as the middle of a sentence does
    [InlineData("(Cozy Corner) Open late | Drinks", null)]
    // Segments of only tags are passed over
    [InlineData("OPEN NOW! The Rainbow Rose cabaret, LGBTQ+ friendly", "The Rainbow Rose cabaret")]
    [InlineData("18+ | Aurora Borealis Club | Open 8pm-1am CST | Ada Shiro w11p19", "Aurora Borealis Club")]
    [InlineData("NOW MOONFLOWER | Bass Without Borders | Alpha-Mist-W6-P2", "MOONFLOWER")]
    // A venue type in capitals before an article labels the name that follows; without one it is the name's own word
    [InlineData("18+ BAR A DEMON'S DEN | 6PM 9PM EST | 3 Floors themed Bars - LGBTQ+ Friendly", "A DEMON'S DEN")]
    [InlineData("·18+ ·BAR A DEMON'S DEN | 3 Floors themed Bars", "A DEMON'S DEN")]
    [InlineData("BAR THE NIGHTBLOOM | 18+ bathhouse", "THE NIGHTBLOOM")]
    [InlineData("18+ DEMON'S DEN | 6PM 9PM EST | 3 Floors themed Bars", "DEMON'S DEN")]
    [InlineData("18+ CLUB SKYFALL OPEN NOW DJ x BINGO", "CLUB SKYFALL")]
    [InlineData("Bar A DEMON'S DEN | Mist", "Bar A DEMON'S DEN")]
    [InlineData("18+ BAR A DEMON'S DEN Live DJs tonight", "A DEMON'S DEN")]
    // Only a venue type is passed over, and only before a name in capitals; these titles are poor, but not this rule's to fix
    [InlineData("RECRUIT A FRIEND! Help me out!", "RECRUIT")]
    [InlineData("BAR A drink and a dance | Mist", null)]
    [InlineData("BAR A | Mist", "BAR A")]
    // A lone venue type is no name: a later bracket holds it, past tags and other types, or the ad gives none
    [InlineData("[18+ | AFK | Lala-friendly] Bathhouse Open 24/7 | [The Dead Of Night] | Bathhouse/Lounge/Club | Aether- Fae - Gob - W12, P38", "The Dead Of Night")]
    [InlineData("[18+ | Lala-friendly] Nightclub | Bathhouse 24/7 | [The Dead Of Night] | Club 8:30pm - 11pm EST", "The Dead Of Night")]
    [InlineData("18+ Bathhouse | [18+] [Lounge] [The Dead Of Night]", "The Dead Of Night")]
    [InlineData("Bathhouse Open | [18+ Lala-friendly] | [The Dead Of Night]", "The Dead Of Night")]
    [InlineData("Bathhouse Open | [9PM ST] | Mist", null)]
    [InlineData("BATHHOUSE / RESTAURANT REVERY | 18+ | OPEN NOW", null)]
    [InlineData("VENUE is OPEN NOW!!! Don't miss the DJs", null)]
    [InlineData("AFK CLUB. Epic designs. Visitors welcome.", null)]
    // Nor is a lone tag
    [InlineData("[ BAR ] Come on in AFK and Relax", null)]
    // A bracket of venue types and tags labels the ad, as one of tags does
    [InlineData("[ BAR ] SAKURA CIRCUIT - OPEN NOW", "SAKURA CIRCUIT")]
    [InlineData("[ SPA ] SAPPHIC FOXHOLE - W18P34 OPEN NOW", "SAPPHIC FOXHOLE")]
    [InlineData("[Bathhouse] || SNOW DRIFT || Snow Theme Sauna", "SNOW DRIFT")]
    [InlineData("[Café/AFK] Witch Hat Lo-fi is OPEN! | Whimsy vibes", "Witch Hat Lo-fi")]
    [InlineData("(Cafe/AFK) Tinctures and Teapots opens its doors once again", "Tinctures and Teapots")]
    [InlineData("(18+ RP Venue!) Dawnstar sports bar is open!", "Dawnstar sports bar")]
    [InlineData("[Bathhouse/Lounge] SNOW DRIFT", "SNOW DRIFT")]
    [InlineData("【Bar 21+】雑談【Moon】", "Moon")]
    [InlineData("【Club B2】雑談【Moon】", "Club B2")]
    // A number before a venue type is part of the name; an age is not
    [InlineData("[RP] 404 Bar | 9pm ET TONIGHT | Underground Bar Bard Band", "404 Bar")]
    [InlineData("226 CLUB 11-2AM est GAMES, MUSIC & MORE!", "226 CLUB")]
    [InlineData("18+ Bathhouse | [The Dead Of Night]", "The Dead Of Night")]
    [InlineData("Open from 9 Bar & Grill tonight", "Bar & Grill")]
    // A name that is or starts with a venue type is still a name
    [InlineData("[Cafe724] Mist 16-55", "Cafe724")]
    [InlineData("「Cafe724」anima.mist.16-55 開放中", "Cafe724")]
    [InlineData("プレオープン中 [Bar][La Foresta d'Oor] 2階がBarとなっております", "La Foresta d'Oor")]
    [InlineData("The Lounge | Open now", "The Lounge")]
    [InlineData("Bar Tender | Open now", "Bar Tender")]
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
    // Decoration around the name is left out, matched or not
    [InlineData("18+ ›› PILLOWTALK ‹‹ OPEN Raiden, Goblet, W10, P43 Cosy hideaway", "PILLOWTALK")]
    [InlineData("»» Velvet Room ««", "Velvet Room")]
    [InlineData("Velvet Room ✧ | Mist W3 P12", "Velvet Room")]
    [InlineData("Y'shtola's Rest | Mist W3 P12", "Y'shtola's Rest")]
    // A part in lower case on either side of @ is the sentence, not a name
    [InlineData("Lucid Dream's sushi and bathhouse your favorite venue is now open. Come see us @ primal famfrit", "Lucid Dream's")]
    [InlineData("tonight only @ The Velvet Room", "The Velvet Room")]
    // Invitations before the name are passed over
    [InlineData("|[18+]| RP | ] Come by the Honeysuckle Teahouse tonight for warm tea", "Honeysuckle Teahouse")]
    [InlineData("Follow the stars to MIDNIGHT ECHOES. Drinks | Live Music", "MIDNIGHT ECHOES")]
    [InlineData("Welcome To The Velvet Room | Drinks", "The Velvet Room")]
    [InlineData("Come check out my apt", null)]
    [InlineData("Come check out my apt | Drinks | Gamba", null)]
    // "is" ends a name, and a run in capitals may follow "The"
    [InlineData("The DRUNKEN BARD Christmas bash is on", "The DRUNKEN BARD")]
    // A word run on to punctuation still stops the name; a glued tag is a tag
    [InlineData("SHADOWSONG OPEN@ Raffle", "SHADOWSONG")]
    [InlineData("NSFW18+ LAVENDER TOUCH is OPEN Dance Club", "LAVENDER TOUCH")]
    // A name too long to be one is cut after a possessive that the sentence goes on from
    [InlineData("Lucid Dream's sushi and bathhouse your favorite venue is now open", "Lucid Dream's")]
    [InlineData("Lucid Dream's sushi and bathhouse is now open", "Lucid Dream's sushi and bathhouse")]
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

    [Theory]
    // "Grand" or "soft" before an opening is part of the tag, before the name or after it
    [InlineData("Soft Opening | Nova District | Staff Recruitment . Goblin.Goblet.W29P35 Just vibing in an empty building tonight", "Nova District")]
    [InlineData("Grand Opening! Take-A-Rest Saloon is open for business!", "Take-A-Rest Saloon")]
    [InlineData("GRAND OPENING OF ANTIQUE Cafe | Today 6-9 pm ST | Light Odin Empy W3 P17", "ANTIQUE Cafe")]
    [InlineData("TECH-X CLUB GRAND OPENING 8:30PM AEDT TONIGHT RAVANA MIST W15P4", "TECH-X CLUB")]
    [InlineData("The BACKSTREET Soft Opening! RP Bar, Cocktails, and Bass.", "The BACKSTREET")]
    [InlineData("[RP Venue] Hellsfire Roulette Tavern soft open! Come by and test the game", "Hellsfire Roulette Tavern")]
    [InlineData("VA11 GRAND REOPENING 9 VENUES | 8PM-2AM EST", "VA11")]
    [InlineData("Grand Opening Moon Den | Mist W1 P1", "Moon Den")]
    [InlineData("Grand Company Lounge Grand Opening! | Mist W1 P1", "Grand Company Lounge")]
    public void PassesOverAGrandOrSoftOpening(string line, string expected) => Assert.Equal(expected, AdNames.Find(line));

    [Theory]
    // "Grand" or "soft" is a name's own word when no opening follows, or a sentence's when a word in lower case comes before it
    [InlineData("The Grand Hotel | Mist W1 P1", "The Grand Hotel")]
    [InlineData("Soft Serve Cafe | Open now", "Soft Serve Cafe")]
    [InlineData("Hotel Grand | Mist W1 P1", "Hotel Grand")]
    [InlineData("Of Mice and Moogles | Mist W1 P1", "Of Mice and Moogles")]
    [InlineData("The Dealers of Death invite you to the grand reopening of Fightsino.", null)]
    public void KeepsGrandOrSoftThatOpensNothing(string line, string? expected)
    {
        // revert-check: not revert-sensitive ('guards names and sentences the fix must leave as they were')
        Assert.Equal(expected, AdNames.Find(line));
    }

    [Theory]
    // Each kind of venue an ad may put before an article and its name, as "BAR A DEMON'S DEN"
    [InlineData("BAR")]
    [InlineData("CLUB")]
    [InlineData("NIGHTCLUB")]
    [InlineData("CAFE")]
    [InlineData("CAFÉ")]
    [InlineData("TAVERN")]
    [InlineData("PUB")]
    [InlineData("INN")]
    [InlineData("LOUNGE")]
    [InlineData("BATHHOUSE")]
    [InlineData("SPA")]
    [InlineData("TEAHOUSE")]
    [InlineData("RESTAURANT")]
    [InlineData("CASINO")]
    [InlineData("VENUE")]
    public void PassesOverAVenueTypeBeforeAnArticle(string type)
    {
        Assert.Equal("A MIDNIGHT ROSE", AdNames.Find($"{type} A MIDNIGHT ROSE | Mist W1 P1"));
        Assert.Equal("AN EVENING GLOW", AdNames.Find($"{type} AN EVENING GLOW | Mist W1 P1"));
    }

    [Fact]
    public void ReadsTheLeadOfABracketThatEndsInPunctuation()
    {
        // revert-check: not revert-sensitive (pins that only a slash, not every separator, makes a bracket's lead a tag)
        Assert.Equal("Ahoy", AdNames.Find("<Ahoy!> is recruiting! Looking for a social, active, casual FC"));
        Assert.Equal("Art Commissions", AdNames.Find("[Art Commissions Open!] https://vgen.co/itjustani"));
    }

    [Theory]
    // Times, dates and addresses the parsers read are never part of the name
    [InlineData("SHADOWSONG OPEN@12amET 666M DRT-Raffle-Gamba Dyna-Kraken-Mist-W2 P45", "SHADOWSONG")]
    [InlineData("Lucid Dream's sushi and bathhouse, your favorite venue is now open. Come see us @ primal famfrit Shirogane W13P48 until 00h", "Lucid Dream's sushi and bathhouse")]
    [InlineData("[RP-18+] {Midnight Echoes - Open Tonight} 8pm-12am [EST] Lav Beds W4 P6 Mateus | Live Music", "Midnight Echoes")]
    [InlineData("[18+ LGBTQ+] [Relax/AFK] ★Real Emotion Celsius★ Ultros-Gob-W2P30 | realemotioncelsius.carrd.co | Come chill & vibe with us!", "Real Emotion Celsius")]
    [InlineData("The DRUNKEN BARD Bards Choice Night is from 6-10pm CST IN PRIMEL EXO GOB W10 P12", "The DRUNKEN BARD")]
    [InlineData("Come see us @ primal famfrit Shirogane W13P48 until 00h", null)]
    [InlineData("Cozy Corner 21/11/26 7PM ST | Mist W10 P36", "Cozy Corner")]
    [InlineData("18+ BAR A DEMON'S DEN | 6PM 9PM EST | Halicarnassus Mist W 21 P 1 | 3 Floors themed Bars - LGBTQ+ Friendly", "A DEMON'S DEN")]
    public void LeavesOutWhatTheParsersRead(string ad, string? expected)
    {
        var normalised = Text.PartyFinderText.Normalise(ad);
        var title = ListingDetails.Title(normalised, TestGazetteer.Parser, "Siren", new DateOnly(2026, 11, 20));
        Assert.Equal(expected ?? ListingDetails.Shorten(ListingDetails.FirstLine(normalised)), title);
    }

    [Theory]
    // A leading bracket that names only worlds or data centres says where the ad is listed, not what it is called
    [InlineData("[Cuchulainn] <BLACK IVY>Lounge and Host Club | Bath House | Join us tonight 6:30-9:30 pm EST | LB W13 P27!", "BLACK IVY")]
    [InlineData("[Balmung] <BLACK IVY> lounge and host club Forbidden Forest!Join us tonight from 6-9 pm EDT at Shiro W21P13!", "BLACK IVY")]
    [InlineData("[RP][COEURL] | KYOUKAI BATHHOUSE! Mortals & Otherworldly Welcome| OPEN NOW! | Mists W9 P59", "KYOUKAI BATHHOUSE")]
    [InlineData("[Crystal - Balmung] The Den | Open tonight 9pm EST | Mist W1 P1", "The Den")]
    [InlineData("「Typhon」フリーカンパニー「Encounter Unit」メンバー募集 初心者さん", "Encounter Unit")]
    [InlineData("【RP】【Typhon】フリーカンパニー「Encounter Unit」募集", "Encounter Unit")]
    // An aside in < after the world is still passed over, as one in lower case or not leading the line
    [InlineData("[Ultros] Odds & Ends <Misc.> is recruiting pals of all playstyles to join us!", "Odds & Ends")]
    [InlineData("[Balmung] <come on in> The Den | Mist W1 P1", "The Den")]
    public void PassesOverABracketNamingOnlyTheWorld(string ad, string expected)
    {
        var normalised = Text.PartyFinderText.Normalise(ad);
        Assert.Equal(expected, ListingDetails.Title(normalised, TestGazetteer.Parser, "Siren", new DateOnly(2026, 12, 13)));
    }

    [Fact]
    public void TheWorldIsNoNameRightBeforeAnotherBracket()
    {
        const string ad = "[Mateus][RP-FC] https://thecrystalhussars.carrd.co/ is recruiting";
        Assert.Equal(ListingDetails.Shorten(ad), ListingDetails.Title(Text.PartyFinderText.Normalise(ad), TestGazetteer.Parser, "Mateus", new DateOnly(2026, 12, 13)));
    }

    [Fact]
    public void AJapaneseAdOfOnlyItsWorldHasNoName()
    {
        var normalised = Text.PartyFinderText.Normalise("【ティアマット】");
        Assert.Equal("【ティアマット】", ListingDetails.Title(normalised, TestGazetteer.Parser, "Tiamat", new DateOnly(2026, 12, 13)));
    }

    [Theory]
    // A name with a world's or data centre's word in it, and a world-named venue past the line's start, are names
    [InlineData("[PRIMAL ART CLUB] is in session at Maker Space! Come hang out", "PRIMAL ART CLUB")]
    [InlineData("【Snow light】メンバー募集!雑談、ミラプリ", "Snow light")]
    [InlineData("深夜のBAR【GUNGNIR】のんびりゆったり話をしませう", "GUNGNIR")]
    // Without the world before it, a name in < in capitals is as often a free company's tag
    [InlineData("<UMBRA> Order Obscura | 21+ RP", "Order Obscura")]
    public void KeepsANameThatIsNotOnlyTheWorld(string ad, string expected)
    {
        // revert-check: not revert-sensitive ('guards: these read the same before the world bracket was passed over')
        var normalised = Text.PartyFinderText.Normalise(ad);
        Assert.Equal(expected, ListingDetails.Title(normalised, TestGazetteer.Parser, "Siren", new DateOnly(2026, 12, 13)));
    }

    [Theory]
    [InlineData("[ART] The Prancing Moogle's weekly Art Party returns? Let us cheer on your comission work! Brynhildr Goblet W8P6 5PM PST", "The Prancing Moogle's")]
    [InlineData("[FC] Starlit Cactuars recruiting | Mount farms | Discord events | Playful members", "Starlit Cactuars")]
    [InlineData("[CWLS] :- Azem_Legacy -: Dungeons Daily Roulettes Treasure maps, light RP", "Azem_Legacy")]
    [InlineData("[Ultros][FC] Odds & Ends <Misc.> is a Social-PvE group looking for friends to join us!", "Odds & Ends")]
    [InlineData("[fc] Bookwyrm Treasure Trove is recruiting treasure hunters", "Bookwyrm Treasure Trove")]
    public void PassesOverABracketOfOnlyTheAdsTopic(string ad, string expected)
    {
        // A bracket of only what the ad is about, as art or a free company, labels it rather than naming it
        var normalised = Text.PartyFinderText.Normalise(ad);
        Assert.Equal(expected, ListingDetails.Title(normalised, TestGazetteer.Parser, "Siren", new DateOnly(2026, 12, 13)));
    }

    [Theory]
    [InlineData("[SYNTRYX] 18+ NSFW Cyberpunk Nightclub! OPEN 11pm EST | Live DJ | Siren | Empyreum W11 P45 | syntryx.carrd.co", "SYNTRYX")]
    [InlineData("[KFC] Open now!!! It's Finger Lickin' Good! Garuda, Mist Ward 27 Plot 44 garudakfc.carrd.co", "KFC")]
    [InlineData("[NEPENTHE] | a darker mhachian fight club. | raff - empy - w17 - p30 | 10pm EST - 2am EST", "NEPENTHE")]
    [InlineData("[Art Jam] 29 Nov, 13:00 ST: Cosy Colours - Meet and Greet for Warriors of Art! Goblet (Twin), W7 P20", "Art Jam")]
    [InlineData("[Zalera FC] [21+] Old FC seeking New Friends MSQ - Lore - Music Casual Sprouts Welcome Empy W8 P22", "Zalera FC")]
    [InlineData("[WTB] 1x Wibbly-Wobbly Jibanyan. Siren only. Offering 500k.", "WTB")]
    [InlineData("[Art Club] Live music tonight | Mist W1 P1", "Art Club")]
    [InlineData("【FC】Chocobo メンバー募集中です!", "FC")]
    public void KeepsABracketedNameBesideATopic(string ad, string expected)
    {
        // revert-check: not revert-sensitive ('guards one-word and topic-worded names that read the same before topics were passed over')
        // A one-word name in capitals is still a name, as is one with a topic word among others; a bracket of trade is no topic here
        var normalised = Text.PartyFinderText.Normalise(ad);
        Assert.Equal(expected, ListingDetails.Title(normalised, TestGazetteer.Parser, "Siren", new DateOnly(2026, 12, 13)));
    }

    [Fact]
    public void WithoutTheWorldsABracketNamingOneIsTheName()
    {
        // revert-check: not revert-sensitive ('pins Find without the world check, as before')
        Assert.Equal("Cuchulainn", AdNames.Find("[Cuchulainn] <BLACK IVY> Lounge"));
    }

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
