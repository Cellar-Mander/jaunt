using Jaunt.Core.Listings;

namespace Jaunt.Core.Tests;

/// <summary>
/// A word such as "It's" is "it is", not a possessive: it starts a sentence, so a name too long to be
/// one is never cut after it, and one that leads the text leaves the title to the line.
/// </summary>
public class AdNamesContractionTests
{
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
    [InlineData("Lucid Dream's sushi and bathhouse your favorite venue is now open", "Lucid Dream's")]
    [InlineData("Kit's sushi and bathhouse your favorite venue of the whole server", "Kit's")]
    public void APossessiveTheSentenceGoesOnFromStillEndsTheName(string line, string expected)
    {
        // revert-check: not revert-sensitive (guards the possessive cut the contraction rule sits beside)
        Assert.Equal(expected, AdNames.Find(line));
    }
}
