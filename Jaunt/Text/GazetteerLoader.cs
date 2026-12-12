using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Dalamud.Game;
using Dalamud.Plugin.Services;
using Jaunt.Core.Text;
using Lumina.Excel.Sheets;

namespace Jaunt.Text;

/// <summary>Builds the address parser's <see cref="Gazetteer"/> from the game's data.</summary>
internal static class GazetteerLoader
{
    // The five housing territories
    internal static readonly (uint Territory, District District)[] Districts =
    [
        (339, District.Mist), (340, District.LavenderBeds), (341, District.Goblet), (641, District.Shirogane), (979, District.Empyreum),
    ];

    // Ads use the district names of every client language, not just the player's.
    private static readonly ClientLanguage[] Languages = [ClientLanguage.English, ClientLanguage.German, ClientLanguage.French, ClientLanguage.Japanese];

    public static Gazetteer Load(IDataManager data)
    {
        // Lumina's World schema is a column out: DataCenter holds an older grouping (Phoenix in Chaos,
        // Famfrit in Aether), and the data centre each world is in now is the column it calls Unknown0
        var centres = data.GetExcelSheet<WorldDCGroupType>();
        var worlds = data.GetExcelSheet<World>()
            .Where(w => w.IsPublic && centres.HasRow(w.Unknown0))
            .Select(w => (World: w, Centre: centres.GetRow(w.Unknown0)))
            .Select(p => new GameWorld(
                p.World.Name.ExtractText(),
                p.Centre.Name.ExtractText(),
                p.Centre.Region.RowId.ToString(CultureInfo.InvariantCulture)))
            .ToList();

        var territories = data.GetExcelSheet<TerritoryType>();
        var names = new List<KeyValuePair<District, string>>();
        foreach (var language in Languages)
        {
            var places = data.GetExcelSheet<PlaceName>(language);
            foreach (var (territory, district) in Districts)
            {
                var placeId = territories.GetRowOrDefault(territory)?.PlaceName.RowId;
                var name = placeId is { } id ? places.GetRowOrDefault(id)?.Name.ExtractText() : null;
                if (!string.IsNullOrEmpty(name))
                    names.Add(new(district, name));
            }
        }

        return new Gazetteer(worlds, names);
    }
}
