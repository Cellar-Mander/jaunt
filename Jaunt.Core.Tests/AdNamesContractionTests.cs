using Jaunt.Core.Listings;
using Jaunt.Core.Text;

namespace Jaunt.Core.Tests;

/// <summary>
/// A word such as "It's" is "it is", not a possessive: it starts a sentence, so a name too long to be
/// one is never cut after it, and one that leads the text leaves the title to the line.
/// </summary>
public class AdNamesContractionTests
{
    [Fact]
    public void AnAdThatOpensWithItsIsTitledByItsLine()
    {
        const string ad = "It's our last night of the Weekend of Gift Giving over at Crystal > Mateus > Emp > W9 > P42! Info: starlight-initiative.carrd.co";
        var title = ListingDetails.Title(PartyFinderText.Normalise(ad), TestGazetteer.Parser, "Mateus", new DateOnly(2026, 12, 13));
        Assert.Equal(ListingDetails.Shorten(ad), title);
    }

    [Theory]
    [InlineData("It's")]
    [InlineData("That's")]
    [InlineData("Let's")]
    [InlineData("Here's")]
    [InlineData("There's")]
    [InlineData("What's")]
    [InlineData("Who's")]
    [InlineData("Where's")]
    [InlineData("How's")]
    [InlineData("He's")]
    [InlineData("She's")]
    [InlineData("It’s")]
    public void ALeadingContractionIsNoName(string word) =>
        Assert.Null(AdNames.Find($"{word} our last night of the gift giving weekend at the lake"));

    [Theory]
    [InlineData("[NSFW RP] The Maid's Basin has been reborn. It's gone spicy again... Mat Goblet W13 P13", "The Maid's Basin has been reborn")]
    [InlineData("[Library RP] The Ethereal Athenaeum opened. it's doors are open once more! Mat | LB | W1 | P58", "The Ethereal Athenaeum opened")]
    [InlineData("Goblin stray looking to make pals. Let's yap and drink by the fire", "Goblin stray looking to make pals")]
    public void AContractionEndsANameTooLongToBeOne(string ad, string expected) =>
        Assert.Equal(expected, ListingDetails.Title(PartyFinderText.Normalise(ad), TestGazetteer.Parser, "Mateus", new DateOnly(2026, 12, 13)));

    [Theory]
    [InlineData("Lucid Dream's sushi and bathhouse your favorite venue is now open", "Lucid Dream's")]
    [InlineData("Kit's sushi and bathhouse your favorite venue of the whole server", "Kit's")]
    public void APossessiveTheSentenceGoesOnFromStillEndsTheName(string line, string expected)
    {
        // revert-check: not revert-sensitive (guards the possessive cut the contraction rule sits beside)
        Assert.Equal(expected, AdNames.Find(line));
    }
}
