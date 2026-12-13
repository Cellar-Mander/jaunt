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
        Assert.Equal("The Velvet Room", AdNames.Find("Come over The Velvet Room"));
        Assert.Null(AdNames.Find("Come The velvet room | Drinks"));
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
    // A name with a possessive that runs to the end, too long to be one
    [InlineData("Abcdefghij Klmnopqrst Uvwxyzabcd Efghijkl's", null)]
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
    public void ReadsTheEdgesOfItsRules(string line, string? expected) => Assert.Equal(expected, AdNames.Find(line));

    [Theory]
    // Event and venue joined when they fit in 40 characters, with the word as written
    [InlineData("Eventname Abcdefgh @ Venuename Abcdefghi", "Eventname Abcdefgh @ Venuename Abcdefghi")]
    [InlineData("Eventname Abcdefghi @ Venuename Abcdefghi", "Venuename Abcdefghi")]
    // A time or hours at the start of the venue's side leave it with no name
    [InlineData("Bingo Night @ 9 pm The Velvet Room", "Bingo Night")]
    [InlineData("Bingo Night @ 8-11 The Velvet Room", "Bingo Night")]
    // A long event before a side in lower case is kept on its own
    [InlineData("Eventname Abcdefghij Klmnopqrst Uvwxyzab @ the bar", "Eventname Abcdefghij Klmnopqrst Uvwxyzab")]
    public void JoinsAnEventToAVenueOnlyWhenBothFit(string line, string expected) => Assert.Equal(expected, AdNames.Find(line));

    [Fact]
    public void ANameOfExactlyTheLimitIsNotCutAtAPossessive()
    {
        const string name = "Lucid Dream's sushi and bathhouse placex";
        Assert.Equal(AdNames.MaxLength, name.Length);
        Assert.Equal(name, AdNames.Find(name));
    }
}
