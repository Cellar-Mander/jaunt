using Jaunt.Core.Text;

namespace Jaunt.Core.Browser;

/// <summary>
/// The region the listing browser lists: the logged-in character's own until the player picks another,
/// then that one until they log out. Never saved. Cheap enough to ask every frame. Use from one thread.
/// </summary>
public sealed class RegionFilter
{
    private readonly Func<TravelRegion?> home;
    private TravelRegion? picked;

    /// <param name="gazetteer">Its regions are the ones to pick from.</param>
    /// <param name="home">The character's home region (<see cref="Gazetteer.TravelRegion"/>), or null while none is logged in.</param>
    public RegionFilter(Gazetteer gazetteer, Func<TravelRegion?> home)
    {
        this.home = home;
        // The game's data still has worlds of a region no longer in use (the NA Cloud DC). With no region
        // it knows, as on another publisher's servers, it lists them all
        var known = gazetteer.Regions.Where(r => KindOf(r) is not null).ToList();
        Regions =
        [
            .. (known.Count > 0 ? known : gazetteer.Regions).Select(r => (r, LabelOf(r))).OrderBy(r => r.Item2, StringComparer.Ordinal)
                .Select(r => (r.r, r.Item2, $"{r.Item2} (home)")),
        ];
    }

    /// <summary>Every region in use with its label, and its label as the character's own, in the order the menu lists them.</summary>
    public IReadOnlyList<(TravelRegion Region, string Label, string HomeLabel)> Regions { get; }

    /// <summary>The logged-in character's home region, or null while none is logged in.</summary>
    public TravelRegion? Home => home();

    /// <summary>The region to list, or null while no character is logged in.</summary>
    public TravelRegion? Current => home() is { } own ? picked ?? own : null;

    /// <summary>Whether a region other than the character's own is listed.</summary>
    public bool Changed => !ReferenceEquals(Current, home());

    /// <summary><see cref="Current"/>'s label, or empty while no character is logged in.</summary>
    public string CurrentLabel
    {
        get
        {
            var current = Current;
            // Indexed, as enumerating through the list's interface allocates and the chip asks every frame
            for (var i = 0; i < Regions.Count; i++)
            {
                if (ReferenceEquals(Regions[i].Region, current))
                    return Regions[i].Label;
            }

            return "";
        }
    }

    /// <summary>Lists the region until <see cref="Reset"/>.</summary>
    public void Pick(TravelRegion region) => picked = region;

    /// <summary>Goes back to following the character. Call when one logs out.</summary>
    public void Reset() => picked = null;

    /// <summary>
    /// Whether Data Centre Travel goes from a home region to another: every region reaches its own data
    /// centres and Oceania, and since December 2026 North America and Europe reach each other.
    /// </summary>
    public static bool CanTravel(TravelRegion from, TravelRegion to) =>
        ReferenceEquals(from, to) || (KindOf(from), KindOf(to)) is
            (not null, PartyFinderRegion.Oceania)
            or (PartyFinderRegion.NorthAmerica, PartyFinderRegion.Europe)
            or (PartyFinderRegion.Europe, PartyFinderRegion.NorthAmerica);

    /// <summary>The region by its data centres, or null when this knows none of them.</summary>
    internal static PartyFinderRegion? KindOf(TravelRegion region) =>
        region.DataCentres.Select(Schedules.RegionOf).FirstOrDefault(r => r is not null);

    // A region Jaunt doesn't know, as on another publisher's servers, goes by its data centres
    private static string LabelOf(TravelRegion region) => KindOf(region) switch
    {
        PartyFinderRegion.Europe => "Europe",
        PartyFinderRegion.Japan => "Japan",
        PartyFinderRegion.NorthAmerica => "North America",
        PartyFinderRegion.Oceania => "Oceania",
        _ => string.Join(", ", region.DataCentres),
    };
}
