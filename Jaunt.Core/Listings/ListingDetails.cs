using Jaunt.Core.Text;

namespace Jaunt.Core.Listings;

/// <summary>What the parsers read from one ad: its addresses and website links, in the order written.</summary>
public sealed record ListingDetails(IReadOnlyList<HousingAddress> Addresses, IReadOnlyList<WebLink> Links)
{
    /// <summary>Whether the ad recruits (<see cref="Recruitment.Recruits"/>); false for listings that aren't ads.</summary>
    public bool Recruits { get; init; }

    /// <summary>The longest title taken from an ad, in characters, before it is cut with an ellipsis.</summary>
    public const int MaxTitleLength = 60;

    /// <summary>Parses an ad's text, as the game sends it.</summary>
    /// <param name="listedOn">The world the ad is listed on, for addresses that name none.</param>
    public static ListingDetails Parse(AddressParser parser, string adText, string? listedOn) =>
        Parse(parser, PartyFinderText.Normalise(adText), listedOn);

    /// <summary>As <see cref="Parse(AddressParser, string, string?)"/>, from the ad's text already normalised.</summary>
    /// <param name="listedOn">The world the ad is listed on, for addresses that name none.</param>
    public static ListingDetails Parse(AddressParser parser, NormalisedText normalised, string? listedOn) =>
        new(parser.Parse(normalised, listedOn), WebLinks.Find(normalised)) { Recruits = Recruitment.Recruits(normalised) };

    /// <summary>
    /// A title for an ad, which has none of its own: the venue name or event title its first line
    /// leads with (<see cref="AdNames.Find"/>), else that line cut to <see cref="MaxTitleLength"/>
    /// characters with "…" at the end when longer. Empty for an empty ad.
    /// </summary>
    public static string Title(string adText) => Title(PartyFinderText.Normalise(adText));

    /// <summary>As <see cref="Title(string)"/>, from the ad's text already normalised.</summary>
    public static string Title(NormalisedText normalised)
    {
        var line = FirstLine(normalised);
        return AdNames.Find(line) ?? Shorten(line);
    }

    /// <summary>The first line of the ad's normalised text, which its title is taken from, whole.</summary>
    public static string FirstLine(NormalisedText normalised)
    {
        var text = normalised.Text;
        var lineEnd = text.IndexOf('\n', StringComparison.Ordinal);
        // Stryker disable once Equality : normalised text is trimmed, so it never starts with a line break and lineEnd is never 0
        return lineEnd < 0 ? text : text[..lineEnd];
    }

    /// <summary>A title cut to <see cref="MaxTitleLength"/> characters, with "…" at the end when longer.</summary>
    internal static string Shorten(string title) =>
        title.Length <= MaxTitleLength ? title : title[..(MaxTitleLength - 1)].TrimEnd() + "…";
}
