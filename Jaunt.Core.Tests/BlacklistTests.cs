using Jaunt.Core.Listings;

namespace Jaunt.Core.Tests;

public class BlacklistTests
{
    private readonly Blacklist blacklist = new();

    private bool Has(string name, string? world) => Blacklist.KeyOf(name, world) is { } key && blacklist.Players.Contains(key);

    [Fact]
    public void FindsAPlayerByNameAndHomeWorldWhateverTheCase()
    {
        blacklist.Set([("Some Player", "Siren"), ("A'nother Player", "Odin")]);

        Assert.True(Has("Some Player", "Siren"));
        Assert.True(Has(" some PLAYER ", "SIREN "));
        Assert.True(Has("A'nother Player", "Odin"));
        Assert.False(Has("Some Player", "Odin"));
        Assert.False(Has("Some Playe", "Siren"));
    }

    [Theory]
    [InlineData(null, "Siren")]
    [InlineData(" ", "Siren")]
    [InlineData("Some Player", null)]
    [InlineData("Some Player", "")]
    public void APlayerWithoutANameOrHomeWorldHasNoKey(string? name, string? world)
    {
        Assert.Null(Blacklist.KeyOf(name, world));

        blacklist.Set([(name, world), ("Other Player", "Siren")]);

        Assert.Equal([Blacklist.KeyOf("Other Player", "Siren")!], blacklist.Players);
    }

    [Fact]
    public void AKeyHoldsNoName()
    {
        // The same hash as a shouter's ID, saved with every ad, so it must not change between versions
        Assert.Equal(Shouts.IdOf("SOME PLAYER", "SIREN"), Blacklist.KeyOf("Some Player", "Siren"));
        Assert.Matches("^[0-9a-f]{16}$", Blacklist.KeyOf("Some Player", "Siren"));
    }

    [Fact]
    public void ThePlayersAreTheSameObjectUntilTheyChange()
    {
        var none = blacklist.Players;
        blacklist.Set([]);
        Assert.Same(none, blacklist.Players);

        blacklist.Set([("Some Player", "Siren"), ("Other Player", "Odin")]);
        var two = blacklist.Players;
        blacklist.Set([("Other Player", "Odin"), ("Some Player", "Siren")]);
        Assert.Same(two, blacklist.Players);

        blacklist.Set([("Other Player", "Odin")]);
        Assert.NotSame(two, blacklist.Players);
        Assert.False(Has("Some Player", "Siren"));
    }
}
