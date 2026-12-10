using Jaunt.Core.Browser;
using Jaunt.Core.Text;

namespace Jaunt.Core.Tests;

public class RegionFilterTests
{
    private static readonly TravelRegion NorthAmerica = Of("Siren");
    private static readonly TravelRegion Europe = Of("Moogle");
    private static readonly TravelRegion Japan = Of("Tonberry");
    private static readonly TravelRegion Oceania = Of("Bismarck");

    private TravelRegion? home = Europe;
    private readonly RegionFilter regions;

    public RegionFilterTests() => regions = new RegionFilter(TestGazetteer.Instance, () => home);

    private static TravelRegion Of(string world) => TestGazetteer.Instance.TravelRegion(world)!;

    [Fact]
    public void ListsEveryRegionByName() =>
        Assert.Equal(
            [
                (Europe, "Europe", "Europe (home)"), (Japan, "Japan", "Japan (home)"),
                (NorthAmerica, "North America", "North America (home)"), (Oceania, "Oceania", "Oceania (home)"),
            ],
            regions.Regions);

    [Fact]
    public void FollowsTheCharacterUntilOneIsPicked()
    {
        Assert.Same(Europe, regions.Current);
        home = Japan;
        Assert.Same(Japan, regions.Current);
        Assert.Equal((false, "Japan"), (regions.Changed, regions.CurrentLabel));

        regions.Pick(Oceania);
        Assert.Same(Oceania, regions.Current);
        Assert.Equal((true, "Oceania"), (regions.Changed, regions.CurrentLabel));

        // Only one at a time
        regions.Pick(NorthAmerica);
        Assert.Same(NorthAmerica, regions.Current);
        Assert.Same(Japan, regions.Home);
    }

    [Fact]
    public void PickingTheCharactersOwnRegionIsNoChange()
    {
        regions.Pick(Japan);
        regions.Pick(Europe);

        Assert.Same(Europe, regions.Current);
        Assert.False(regions.Changed);
    }

    [Fact]
    public void LoggingOutGoesBackToFollowingTheCharacter()
    {
        regions.Pick(Japan);
        home = null;
        Assert.Null(regions.Current);
        Assert.Equal((false, ""), (regions.Changed, regions.CurrentLabel));

        regions.Reset();
        home = NorthAmerica;

        Assert.Same(NorthAmerica, regions.Current);
        Assert.False(regions.Changed);
    }

    [Fact]
    public void LeavesOutARegionNoLongerInUse()
    {
        var gazetteer = new Gazetteer([new("Cloudtest01", "NA Cloud DC (Beta)", "7"), new("Siren", "Aether", "2")], []);

        Assert.Equal("North America", Assert.Single(new RegionFilter(gazetteer, () => null).Regions).Label);
    }

    [Fact]
    public void ARegionItDoesNotKnowGoesByItsDataCentres()
    {
        var gazetteer = new Gazetteer([new("A", "Second", "X"), new("B", "First", "X")], []);

        Assert.Equal("First, Second", Assert.Single(new RegionFilter(gazetteer, () => null).Regions).Label);
    }

    [Fact]
    public void TravelReachesOceaniaFromAnywhereAndCrossesTheAtlantic()
    {
        (TravelRegion From, TravelRegion To)[] allowed =
        [
            (NorthAmerica, NorthAmerica), (NorthAmerica, Europe), (NorthAmerica, Oceania),
            (Europe, Europe), (Europe, NorthAmerica), (Europe, Oceania),
            (Japan, Japan), (Japan, Oceania),
            (Oceania, Oceania),
        ];

        foreach (var (from, _, _) in regions.Regions)
        {
            foreach (var (to, _, _) in regions.Regions)
                Assert.Equal(allowed.Contains((from, to)), RegionFilter.CanTravel(from, to));
        }

        var unknown = new TravelRegion("X", [new("A", "First", "X")]);
        Assert.True(RegionFilter.CanTravel(unknown, unknown));
        Assert.False(RegionFilter.CanTravel(unknown, Oceania));
    }
}
