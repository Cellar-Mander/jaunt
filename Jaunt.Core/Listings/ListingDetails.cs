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
    /// A title for an ad, which has none of its own: the venue name its own site link gives
    /// (<see cref="LinkNames.Find"/>), else its first line, less the worlds, tags, addresses and times at its ends
    /// (<see cref="AdLine.Trim"/>), cut to <see cref="MaxTitleLength"/> characters with "…" at the end when longer.
    /// Empty for an empty ad.
    /// </summary>
    public static string Title(string adText) => Title(PartyFinderText.Normalise(adText), null, null, DateOnly.FromDateTime(DateTime.UtcNow));

    /// <summary>
    /// As <see cref="Title(string)"/>, from the ad's text already normalised. Worlds and addresses are
    /// trimmed only when a parser is given.
    /// </summary>
    /// <param name="parser">Reads the ad's addresses, or null to leave them unread.</param>
    /// <param name="listedOn">The world the ad is listed on, for the parser.</param>
    /// <param name="seen">The date the ad was seen, for reading its dates (29 February only in a leap year).</param>
    public static string Title(NormalisedText normalised, AddressParser? parser, string? listedOn, DateOnly seen)
    {
        if (SiteName(normalised, parser) is { } name)
            return name;
        IReadOnlyList<Range> parsed = [.. OpeningTimes.Ranges(normalised.Text, seen), .. parser?.Ranges(normalised, listedOn) ?? []];
        return Shorten(AdLine.Trim(FirstLine(normalised), parsed, parser is null ? _ => false : parser.NamesOnlyWorlds));
    }

    /// <summary>The venue name the ad's own site link gives, or null. A world's name is never a venue's: garudakfc.carrd.co isn't "Garuda".</summary>
    internal static string? SiteName(NormalisedText normalised, AddressParser? parser) =>
        LinkNames.Find(normalised.Text, WebLinks.Find(normalised)) is { } name && parser?.NamesOnlyWorlds(name) != true ? name : null;

    /// <summary>The first line of the ad's normalised text, which its title is taken from, whole.</summary>
    public static string FirstLine(NormalisedText normalised)
    {
        var text = normalised.Text;
        var lineEnd = text.IndexOf('\n', StringComparison.Ordinal);
        // Stryker disable once Equality : normalised text is trimmed, so it never starts with a line break and lineEnd is never 0
        return lineEnd < 0 ? text : text[..lineEnd];
    }

    /// <summary>
    /// A title cut to <see cref="MaxTitleLength"/> characters, with "…" at the end when longer, and one
    /// shorter than cut inside an emoji: half of one is no valid text, and normalising it throws.
    /// </summary>
    internal static string Shorten(string title)
    {
        if (title.Length <= MaxTitleLength)
            return title;
        var end = MaxTitleLength - 1;
        if (char.IsHighSurrogate(title[end - 1]))
            end--;
        return title[..end].TrimEnd() + "…";
    }
}
