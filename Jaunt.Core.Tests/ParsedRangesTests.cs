using Jaunt.Core.Text;

namespace Jaunt.Core.Tests;

/// <summary>Where in an ad's text the address and opening-time parsers read what they read.</summary>
public class ParsedRangesTests
{
    private static string[] Addresses(string ad, string listedOn = "Siren")
    {
        var normalised = PartyFinderText.Normalise(ad);
        return [.. TestGazetteer.Parser.Ranges(normalised, listedOn).Select(r => normalised.Text[r])];
    }

    private static string[] Times(string ad)
    {
        var text = PartyFinderText.Normalise(ad).Text;
        return [.. OpeningTimes.Ranges(text, new DateOnly(2026, 11, 20)).Select(r => text[r])];
    }

    [Theory]
    // The world and district before the ward and plot, and the data centre before the world
    [InlineData("Velvet Room | Light Alpha Empyreum W18 P30 | discord", "Light Alpha Empyreum W18 P30")]
    [InlineData("Come see us @ primal famfrit Shirogane W13P48 until 00h", "primal famfrit Shirogane W13P48")]
    // also when the address starts with its world
    [InlineData("Final Hour Light Phoenix W29 P16 Mist", "Light Phoenix W29 P16 Mist")]
    [InlineData("Final Hour | Light Phoenix W29 P16", "Light Phoenix W29 P16")]
    // The district and world after it
    [InlineData("Velvet Room W8 P45 Mist Sagi come by", "W8 P45 Mist Sagi")]
    // Only the ward and plot when the ad names neither
    [InlineData("Velvet Room W8 P45 come by", "W8 P45")]
    [InlineData("雑談BAR【BACKBEAT】Ridill エンピ3-11|小さなBAR", "Ridill エンピ3-11")]
    public void AnAddressRangeCoversWhatItWasReadFrom(string ad, string expected) =>
        Assert.Equal([expected], Addresses(ad));

    [Fact]
    public void EachAddressHasItsRange() =>
        Assert.Equal(["Mist W1 P2", "Goblet W3 P4"], Addresses("Two houses: Mist W1 P2 and Goblet W3 P4"));

    [Fact]
    public void AnAdWithNoAddressHasNoRange() => Assert.Empty(Addresses("Velvet Room, come by"));

    [Theory]
    [InlineData("Velvet Room 8pm-12am EST Mist W1 P2", new[] { "8pm-12am EST" })]
    [InlineData("SHADOWSONG OPEN@12amET Raffle", new[] { "12amET" })]
    [InlineData("Velvet Room Nov 21 at 7PM ST", new[] { "Nov 21", "7PM ST" })]
    [InlineData("Velvet Room open 24/7", new[] { "24/7" })]
    [InlineData("Velvet Room come by", new string[0])]
    public void ATimeRangeCoversWhatItWasReadFrom(string ad, string[] expected) => Assert.Equal(expected, Times(ad));
}
