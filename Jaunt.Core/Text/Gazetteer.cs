namespace Jaunt.Core.Text;

/// <summary>
/// The place names the address parser recognises: worlds, data centres and districts from the game's
/// data, plus the abbreviations and Japanese names players use for them (<see cref="CommunityAliases"/>).
/// </summary>
public sealed class Gazetteer
{
    internal enum Keyword
    {
        None,
        WardSuffix, // 区
        WardPrefix, // 第
        PlotSuffix, // 番地, 番
        RoomSuffix, // 号室, 号
        WingSuffix, // 号棟
        Wing, // wing
        Apartment, // アパ, apt
        Building, // an apartment building's name
        Room, // 個室, room
        Subdivision, // 拡張
        MainDivision, // 表
    }

    internal sealed class Entry
    {
        public District? District { get; set; }

        /// <summary>Worlds this name means; more than one only when regions share it.</summary>
        public List<GameWorld> Worlds { get; } = [];

        /// <summary>A world's full name, trusted anywhere in an ad rather than only beside an address.</summary>
        public bool FullName { get; set; }

        public bool DataCenter { get; set; }

        /// <summary>Names its worlds only for a listing in their region, or one on an unknown world.</summary>
        public bool RegionOnly { get; set; }

        public Keyword Keyword { get; set; }
    }

    private const int MinPrefixLength = 3;

    // Common words that are also a world's prefix and that ads put next to addresses.
    private static readonly HashSet<string> NotPrefixes = ["gil"];

    private readonly Dictionary<string, Entry> entries = new(StringComparer.Ordinal);
    private readonly Dictionary<string, GameWorld> worldsByName = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> cjkWords = new(StringComparer.Ordinal);
    private readonly Dictionary<string, GameWorld> joinedWorlds = new(StringComparer.Ordinal);

    /// <param name="worlds">Every public world.</param>
    /// <param name="districtNames">Each district's names, in any of the game's languages.</param>
    public Gazetteer(IEnumerable<GameWorld> worlds, IEnumerable<KeyValuePair<District, string>> districtNames)
    {
        foreach (var world in worlds)
        {
            worldsByName[world.Name] = world;
            AddWorld(world.Name, world, fullName: true);
            Add(world.DataCenter).DataCenter = true;
        }

        Regions = [.. worldsByName.Values.Select(w => w.Region).Distinct().Select(r => new TravelRegion(r, worldsByName.Values))];

        foreach (var (name, world) in CommunityAliases.Worlds)
        {
            if (worldsByName.TryGetValue(world, out var w))
                AddWorld(name, w, fullName: CommunityAliases.FullJapaneseNames.Contains(name));
        }

        foreach (var (name, world) in CommunityAliases.RegionalWorlds)
        {
            if (worldsByName.TryGetValue(world, out var w))
            {
                AddWorld(name, w, fullName: false);
                Add(name).RegionOnly = true;
            }
        }

        foreach (var (name, world) in CommunityAliases.JoinedWorlds)
        {
            if (worldsByName.TryGetValue(world, out var w))
                joinedWorlds[name] = w;
        }

        foreach (var name in CommunityAliases.DataCenters)
            Add(name).DataCenter = true;
        foreach (var (district, name) in districtNames.Concat(CommunityAliases.Districts))
            Add(name).District = district;
        foreach (var (name, keyword) in CommunityAliases.Keywords)
            Add(name).Keyword = keyword;
    }

    internal IReadOnlySet<string> CjkWords => cjkWords;

    internal int MaxCjkWordLength { get; private set; } = 1;

    /// <summary>The most tokens any name spans.</summary>
    internal int MaxNameTokens { get; private set; } = 1;

    /// <summary>The data centre a public world is in, or null for a name that is no public world's.</summary>
    public string? DataCentreOf(string? world) => FindWorld(world)?.DataCenter;

    internal GameWorld? FindWorld(string? name) => name is not null && worldsByName.TryGetValue(name, out var w) ? w : null;

    /// <summary>The world a name in <see cref="CommunityAliases.JoinedWorlds"/> means, read only joined onto a district.</summary>
    internal GameWorld? JoinedWorld(string name) => joinedWorlds.GetValueOrDefault(name);

    internal Entry? Find(string key) => entries.GetValueOrDefault(key);

    /// <summary>
    /// Whether the text has words and each names a world or a data centre, as "Cuchulainn" or
    /// "Balmung / Crystal": an ad's label for where it is listed, not a name.
    /// </summary>
    internal bool NamesOnlyWorlds(string text)
    {
        var tokens = AddressTokenizer.Tokenize(text, CjkWords, MaxCjkWordLength);
        var words = tokens.Count - 1; // the last is the End token
        if (words == 0)
            return false;
        // The longest name at each place, as "Cu Chu" is one world
        for (var k = 0; k < words;)
        {
            // Stryker disable once Linq,Arithmetic : a longer length reads the same key, as Take stops at the last word, and its overshoot past the last word ends the loop as reaching it does
            var length = Math.Min(MaxNameTokens, words - k);
            while (length > 0 && Find(Key(tokens.Skip(k).Take(length).Select(t => t.Text))) is not ({ Worlds.Count: > 0 } or { DataCenter: true }))
                length--;
            if (length == 0)
                return false;
            k += length;
        }

        return true;
    }

    /// <summary>Every region with a public world, always the same objects, so they compare by reference.</summary>
    public IReadOnlyList<TravelRegion> Regions { get; }

    /// <summary>The one of <see cref="Regions"/> the world is in, or null for an unknown world.</summary>
    public TravelRegion? TravelRegion(string? world) => Regions.FirstOrDefault(r => r.IncludesWorld(world));

    /// <summary>Whether the world or the data centre is in any region, so a listing there can be listed.</summary>
    public bool Knows(string? world, string? dataCentre = null) =>
        Regions.Any(r => r.IncludesWorld(world) || r.IncludesDataCentre(dataCentre));

    /// <summary>
    /// The world whose name starts with <paramref name="word"/>, which ads use as an abbreviation
    /// ("Krak", "Sagi"): the one in <paramref name="region"/>, or when none there starts with it, the
    /// one anywhere. Null when there is none, or several where it looked.
    /// </summary>
    internal GameWorld? WorldByPrefix(string word, string? region)
    {
        if (word.Length < MinPrefixLength || NotPrefixes.Contains(word))
            return null;

        GameWorld? inRegion = null, anywhere = null;
        int countInRegion = 0, count = 0;
        foreach (var world in worldsByName.Values)
        {
            if (!world.Name.StartsWith(word, StringComparison.OrdinalIgnoreCase))
                continue;
            anywhere = world;
            count++;
            if (world.Region == region)
            {
                inRegion = world;
                countInRegion++;
            }
        }

        return countInRegion switch
        {
            1 => inRegion,
            0 when count == 1 => anywhere,
            _ => null,
        };
    }

    /// <summary>The lookup key for a run of tokens: their texts joined by spaces.</summary>
    internal static string Key(IEnumerable<string> texts) => string.Join(' ', texts);

    private void AddWorld(string name, GameWorld world, bool fullName)
    {
        var entry = Add(name);
        if (!entry.Worlds.Contains(world))
            entry.Worlds.Add(world);
        entry.FullName |= fullName;
    }

    private Entry Add(string name)
    {
        // CJK runs are kept whole here; they become the words that split runs in ad text.
        var tokens = AddressTokenizer.Tokenize(PartyFinderText.Normalise(name).Text, null, 0).Where(t => t.Kind != TokenKind.End).ToList();
        foreach (var t in tokens.Where(t => t.Kind == TokenKind.Cjk))
        {
            cjkWords.Add(t.Text);
            MaxCjkWordLength = Math.Max(MaxCjkWordLength, t.Text.Length);
        }

        MaxNameTokens = Math.Max(MaxNameTokens, tokens.Count);
        var key = Key(tokens.Select(t => t.Text));
        if (!entries.TryGetValue(key, out var entry))
            entries[key] = entry = new Entry();
        return entry;
    }
}
