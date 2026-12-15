using Jaunt.Core.Listings;
using Jaunt.Core.Text;

namespace Jaunt.Core.Tests;

/// <summary>
/// Each word <see cref="AdNames"/> knows, one row each, so none can drop out of its list unnoticed,
/// and the edges of its rules.
/// </summary>
public class AdNamesWordTests
{
    [Theory]
    [InlineData("sfwrp")]
    [InlineData("nsfwrp")]
    [InlineData("ooc")]
    [InlineData("ic")]
    [InlineData("lgbt")]
    [InlineData("lgbtq")]
    [InlineData("lgbtqia")]
    [InlineData("mature")]
    [InlineData("open")]
    [InlineData("now")]
    [InlineData("tonight")]
    [InlineData("today")]
    [InlineData("only")]
    [InlineData("immersive")]
    [InlineData("heavy")]
    [InlineData("opening")]
    [InlineData("venuead")]
    [InlineData("hiring")]
    [InlineData("recruiting")]
    [InlineData("non")]
    [InlineData("afk")]
    [InlineData("eu")]
    [InlineData("na")]
    [InlineData("oce")]
    [InlineData("jp")]
    public void ABracketOfATagIsPassedOver(string tag)
    {
        Assert.Equal("Velvet Room", AdNames.Find($"[{tag}] Velvet Room"));
        Assert.Equal("Velvet Room", AdNames.Find($"[{tag.ToUpperInvariant()}] Velvet Room"));
    }

    [Theory]
    [InlineData("opens")]
    [InlineData("present")]
    [InlineData("presents")]
    [InlineData("presenting")]
    [InlineData("is")]
    [InlineData("until")]
    [InlineData("till")]
    [InlineData("til")]
    [InlineData("host")]
    [InlineData("hosts")]
    [InlineData("ft")]
    [InlineData("ft.")]
    [InlineData("feat")]
    [InlineData("feat.")]
    [InlineData("mon")]
    [InlineData("tue")]
    [InlineData("wed")]
    [InlineData("thu")]
    [InlineData("fri")]
    [InlineData("sat")]
    [InlineData("sun")]
    [InlineData("monday")]
    [InlineData("tuesday")]
    [InlineData("wednesday")]
    [InlineData("thursday")]
    [InlineData("friday")]
    [InlineData("saturday")]
    [InlineData("sunday")]
    // and a tag after the first word
    [InlineData("open")]
    [InlineData("tonight")]
    public void AStopWordEndsTheName(string word) =>
        Assert.Equal("Velvet Room", AdNames.Find($"Velvet Room {word} Lounge Bar"));

    [Theory]
    [InlineData("am")]
    [InlineData("pm")]
    [InlineData("a")]
    [InlineData("p")]
    [InlineData("st")]
    [InlineData("est")]
    [InlineData("cst")]
    [InlineData("pst")]
    [InlineData("et")]
    [InlineData("edt")]
    [InlineData("cdt")]
    [InlineData("pdt")]
    [InlineData("mst")]
    [InlineData("ct")]
    [InlineData("pt")]
    [InlineData("gmt")]
    [InlineData("bst")]
    [InlineData("cet")]
    [InlineData("aest")]
    [InlineData("aedt")]
    public void AClockTimeEndsTheNameWrittenApartOrTogether(string suffix)
    {
        Assert.Equal("Velvet Room", AdNames.Find($"Velvet Room 9 {suffix} Lounge"));
        Assert.Equal("Velvet Room", AdNames.Find($"Velvet Room 9{suffix} Lounge"));
    }

    [Theory]
    [InlineData("Come")]
    [InlineData("Join")]
    [InlineData("Visit")]
    [InlineData("Welcome")]
    [InlineData("Follow")]
    [InlineData("Stop")]
    [InlineData("Swing")]
    [InlineData("Head")]
    [InlineData("Step")]
    [InlineData("Please")]
    public void AnInvitationIsPassedOver(string invitation) =>
        Assert.Equal("Velvet Room", AdNames.Find($"{invitation} our Velvet Room tonight"));

    [Theory]
    [InlineData("To")]
    [InlineData("By")]
    [InlineData("Us")]
    [InlineData("Our")]
    [InlineData("In")]
    [InlineData("Into")]
    [InlineData("For")]
    [InlineData("A")]
    [InlineData("An")]
    [InlineData("And")]
    [InlineData("My")]
    [InlineData("Over")]
    [InlineData("On")]
    [InlineData("Down")]
    [InlineData("Out")]
    public void AnInvitationPassesOverSmallWordsWithACapital(string word) =>
        Assert.Equal("Velvet Room", AdNames.Find($"Come {word} Velvet Room"));

    [Fact]
    public void AnInvitationKeepsTheBeforeANameButNotBeforeLowerCase()
    {
        // revert-check: not revert-sensitive ('guards how an invitation in lower case or with one capital is read, which stays')
        Assert.Equal("The Velvet Room", AdNames.Find("Come over The Velvet Room"));
        Assert.Null(AdNames.Find("Come The velvet room"));
    }

    [Theory]
    // An amount, a range of hours, and a dash at the very end
    [InlineData("Velvet Room 150M DRT tonight", "Velvet Room")]
    [InlineData("Velvet Room 8-11 Lounge", "Velvet Room")]
    [InlineData("Velvet Room 8-", "Velvet Room")]
    [InlineData("Club Rose- Lounge", "Club Rose")]
    // Decoration before a bracket is passed over, the first mark included
    [InlineData("*[Cafe RP] Velvet Room", "Velvet Room")]
    [InlineData("-[Cafe RP] Velvet Room", "Velvet Room")]
    // An aside starting with a dash
    [InlineData("(-Cozy) Velvet Room", "Velvet Room")]
    // "The" alone
    [InlineData("The | Mist W1 P2", "The")]
    // Characters at the ends of the Japanese ranges; fullwidth punctuation is past them
    [InlineData("Velvet Room 一【Moon】", "Moon")]
    [InlineData("Velvet Room ヿ【Moon】", "Moon")]
    [InlineData("Velvet Room ぀【Moon】", "Moon")]
    [InlineData("Velvet Room 鿿【Moon】", "Moon")]
    [InlineData("Velvet Room｜Mist W1 P2", "Velvet Room")]
    // An unclosed bracket in a Japanese ad gives no name
    [InlineData("雑談【Bar Mist", null)]
    // A bracket of only marks gives no name, and the next one is read
    [InlineData("【★】雑談【Moon】", "Moon")]
    // Marks around a bracketed name; what can end a name stays
    [InlineData("[»Velvet Room«] Bar", "Velvet Room")]
    [InlineData("['Til Dawn] Bar", "'Til Dawn")]
    [InlineData("[Velvet Room!] Bar", "Velvet Room!")]
    [InlineData("[Velvet Room?] Bar", "Velvet Room?")]
    [InlineData("[Velvet (Room)] Bar", "Velvet (Room)")]
    [InlineData("[Velvet Rockin'] Bar", "Velvet Rockin'")]
    [InlineData("[Velvet Rockin’] Bar", "Velvet Rockin’")]
    public void ReadsTheEdgesOfItsRules(string line, string? expected)
    {
        // revert-check: not revert-sensitive ('only lost a row for the removed possessive cut: these edges stay')
        Assert.Equal(expected, AdNames.Find(line));
    }

    [Theory]
    // The venue alone, however short the two are
    [InlineData("Bingo @ The Velvet Room", "The Velvet Room")]
    // A time or hours at the start of the venue's side leave it with no name
    [InlineData("Bingo Night @ 9 pm The Velvet Room", "Bingo Night")]
    [InlineData("Bingo Night @ 8-11 The Velvet Room", "Bingo Night")]
    // A venue that starts with a tag word keeps it, and one of a letter is still the venue, so no name
    [InlineData("Bingo @ Open House", "Open House")]
    [InlineData("Bingo @ X", null)]
    // An event before a side in lower case is kept on its own
    [InlineData("Eventname Abcdefghij Klmnopqrst Uvwxyzab @ the bar", "Eventname Abcdefghij Klmnopqrst Uvwxyzab")]
    public void AnEventAtAVenueIsTitledByTheVenue(string line, string? expected) => Assert.Equal(expected, AdNames.Find(line));

    [Theory]
    // A world, district or site after "@" is no venue, and "At" may be a word of the name
    [InlineData("The Velvet Room @ Mateus | DJs")]
    [InlineData("The Velvet Room @ Mateus Goblet | DJs")]
    [InlineData("The Velvet Room at Mist | DJs")]
    [InlineData("The Velvet Room @ Discord! | DJs")]
    [InlineData("Breakfast At Tiffany's | Mist")]
    [InlineData("Party @ mist | DJs")]
    [InlineData("@ Goblet | DJs")]
    // An invitation in capitals may be part of a name
    [InlineData("WELCOME TO The Velvet Room | Drinks")]
    [InlineData("WELCOME TO THE VELVET ROOM | Drinks")]
    [InlineData("STEP INTO The Velvet Room | Drinks")]
    [InlineData("STEP")]
    // A bracket of only the topic, or one that holds the name and then tags
    [InlineData("[FC] Velvet Company | Drinks")]
    [InlineData("【FC】Velvet メンバー募集")]
    [InlineData("[Velvet Room - Open Now] DJ Night | Drinks")]
    [InlineData("{Velvet Room | NSFW} Dancing and drinks")]
    [InlineData("[Mateus] <VELVET ROOM> Lounge and Bar")]
    [InlineData("[Mateus] [RP] <VELVET ROOM> Lounge and Bar")]
    [InlineData("[Mateus] [Crystal] <VELVET ROOM> Lounge and Bar")]
    // A number, or an "A", that may start the name
    [InlineData("[RP] 404 Bar & Grill | Drinks")]
    [InlineData("1999 Club Retro | Drinks")]
    [InlineData("A Midnight Rose | Drinks")]
    // A count, or an hour whose range is cut away, after the name
    [InlineData("VELVET ROOM 3 Year Anniversary | Drinks")]
    [InlineData("Bingo @ VELVET ROOM 3 Hours of Techno")]
    [InlineData("VELVET ROOM 3 Hours of Techno @ 9 | Drinks")]
    [InlineData("Velvet Room 8 - 11 | Drinks")]
    [InlineData("Velvet Room 10 - 12 | Drinks")]
    [InlineData("Velvet Room 8:30 | Drinks")]
    public void ANameThatCannotBeToldFromOtherTextIsNotRead(string line) =>
        Assert.Null(AdNames.Find(line, null, TestGazetteer.Parser.NamesOnlyWorlds));

    [Theory]
    [InlineData("Mist")]
    [InlineData("Goblet")]
    [InlineData("Gob")]
    [InlineData("Lavender")]
    [InlineData("Lav")]
    [InlineData("LB")]
    [InlineData("Shirogane")]
    [InlineData("Shiro")]
    [InlineData("Empyreum")]
    [InlineData("Empy")]
    [InlineData("Emp")]
    [InlineData("Discord")]
    [InlineData("Twitch")]
    public void APlaceAfterAnAtSignIsNoVenue(string place) => Assert.Null(AdNames.Find($"Velvet Room @ {place} | DJs"));

    [Theory]
    // Beside each of those, what is still read
    [InlineData("Bingo @ The Velvet Room | Mist", "The Velvet Room")]
    [InlineData("Velvet Room @ the corner of Mist", "Velvet Room")]
    [InlineData("Welcome to The Velvet Room | Drinks", "The Velvet Room")]
    [InlineData("[Relax/AFK] Velvet Room | Drinks", "Velvet Room")]
    [InlineData("[RP - NSFW] Velvet Room | Drinks", "Velvet Room")]
    [InlineData("[Mateus - Open] Velvet Room | Drinks", "Velvet Room")]
    [InlineData("<UMBRA> Velvet Room | Drinks", "Velvet Room")]
    [InlineData("[Mateus] <Cozy> Velvet Room | Drinks", "Velvet Room")]
    [InlineData("18 Velvet Room | Drinks", "Velvet Room")]
    [InlineData("21 Velvet Room | Drinks", "Velvet Room")]
    [InlineData("9 pm est Velvet Room | Drinks", "Velvet Room")]
    [InlineData("FACTORY 54 - Drinks", "FACTORY 54")]
    [InlineData("FACTORY 54 | 3 floors", "FACTORY 54")]
    [InlineData("FACTORY 540 - 3 floors", "FACTORY 540")]
    [InlineData("CLUB 13 -", "CLUB 13")]
    [InlineData("CLUB 13", "CLUB 13")]
    public void ANameBesideThoseIsStillRead(string line, string expected)
    {
        // revert-check: not revert-sensitive ('guards the names the shapes above must not take with them')
        Assert.Equal(expected, AdNames.Find(line, null, TestGazetteer.Parser.NamesOnlyWorlds));
    }
}
