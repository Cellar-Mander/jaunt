using System.Text.Json.Nodes;
using System.Xml.Linq;
using Jaunt.Core.Browser;
using Jaunt.Core.Display;
using Jaunt.Core.Images;
using Jaunt.Core.Listings;
using Jaunt.Core.Text;
using Newtonsoft.Json;

namespace Jaunt.Core.Tests;

/// <summary>
/// Loads the files each release saved, kept in Fixtures/saved-files/&lt;version&gt; as that release's code
/// wrote them (<see cref="SavedFilesSample"/>), so updating Jaunt never loses marks, settings or listings.
/// </summary>
public sealed class OlderReleasesTests : IDisposable
{
    // The first release (v0.1.0.0-rc1) saved no poster, and Party Finder ads by their listing ID alone
    private const string First = "0.1.0.0";

    private static readonly string Repo = FindRepo();
    private static readonly string Kept = Path.Combine(Repo, "Jaunt.Core.Tests", "Fixtures", "saved-files");

    private readonly string temporary = Directory.CreateTempSubdirectory("jaunt-saved-files-").FullName;

    public static TheoryData<string> Releases => [.. Directory.EnumerateDirectories(Kept).Select(d => Path.GetFileName(d)).Order()];

    public void Dispose() => Directory.Delete(temporary, recursive: true);

    private static string FindRepo()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "Jaunt.slnx")))
            folder = folder.Parent ?? throw new InvalidOperationException("The tests aren't running inside the repository");
        return folder.FullName;
    }

    /// <summary>As Dalamud's GetPluginConfig loads the plugin's Configuration, ignoring <c>$type</c>, and the plugin then does.</summary>
    private static SavedFilesSample.Configuration Settings(string release)
    {
        var settings = JsonConvert.DeserializeObject<SavedFilesSample.Configuration>(File.ReadAllText(Path.Combine(Kept, release, "Jaunt.json")))!;
        settings.Normalize();
        return settings;
    }

    /// <summary>As the plugin loads the cache: read the files, then drop expired listings, of which the sample has none.</summary>
    private static ListingCache Cache(string release)
    {
        var cache = ListingCache.Load(
            path => Path.Combine(Kept, release, "Jaunt", path) is var file && File.Exists(file) ? File.ReadAllText(file) : null,
            (path, e) => throw new InvalidOperationException($"{path} is unreadable", e));
        Assert.Equal(0, cache.RemoveExpired(SavedFilesSample.Now));
        return cache;
    }

    /// <summary>A copy of the release's image folder, with a picture under each name its index gives.</summary>
    private string Images(string release)
    {
        var index = File.ReadAllText(Path.Combine(Kept, release, "Jaunt", "images", "index.json"));
        File.WriteAllText(Path.Combine(temporary, "index.json"), index);
        foreach (var (_, slot) in JsonNode.Parse(index)!["Slots"]!.AsObject())
        {
            if ((string?)slot!["File"] is { } picture)
                File.WriteAllBytes(Path.Combine(temporary, picture), [1]);
        }

        return temporary;
    }

    [Theory]
    [MemberData(nameof(Releases))]
    public void SettingsLoad(string release)
    {
        var settings = Settings(release);

        Assert.Equal(45, settings.RefreshCooldownMinutes);
        Assert.Equal(TimeFormat.TwentyFourHour, settings.TimeFormat);
        Assert.Equal(DateFormat.Iso, settings.DateFormat);
        Assert.Equal(CalendarFormat.Outlook, settings.CalendarFormat);
        Assert.False(settings.AutoMarkVisited);
        Assert.Equal((ListingSource.Partake, "p-1"), (settings.SelectedSource, settings.SelectedId));
        Assert.Equal([SettingsSection.Display, SettingsSection.Calendar], settings.ExpandedSections!.Order());
        var filters = settings.Filters;
        Assert.Equal((false, true, true, true), (filters.SfwOnly, filters.Favourites, filters.HideVisited, filters.ShowHidden));
        Assert.Equal(Interests.Bars | Interests.Gambling, filters.Tags);
        Assert.Equal("jazz -\"open mic\"", filters.Search);
    }

    [Theory]
    [MemberData(nameof(Releases))]
    public void MarksLoad(string release)
    {
        var cache = Cache(release);

        Assert.Equal(
            [
                (ListingSource.InGamePartyFinder, AdId(release, "40604@2"), false, false, true),
                (ListingSource.Xivpf, AdId(release, "40610@3"), true, false, false),
                (ListingSource.FfxivVenues, "v-1", true, false, false),
                (ListingSource.Partake, "p-1", false, true, false),
                (ListingSource.RpEventCalendar, "r-1", false, false, true),
                (ListingSource.Shout, SavedFilesSample.Shouter, false, true, false),
            ],
            cache.Listings.Where(l => l.IsMarked).Select(l => (l.Source, l.Id, l.Favourite, l.Visited, l.Hidden)).OrderBy(m => m.Source));

        Assert.Equal(2, cache.Places.Count());
        var plot = cache.PlaceAt(SavedFilesSample.Plot)!;
        Assert.Equal((true, true, false), (plot.Favourite, plot.Visited, plot.Hidden));
        Assert.Equal(("Sample Tavern", "Siren, Empyreum, W16, P20"), (plot.Title, plot.ShownAddress));
        Assert.Equal(["v-1", "example.com", "SampleInvite"], [.. plot.VenueIds, .. plot.Websites, .. plot.Discords]);
        var apartment = cache.PlaceAt(SavedFilesSample.Apartment)!;
        Assert.Equal((false, false, true), (apartment.Favourite, apartment.Visited, apartment.Hidden));
    }

    private static string AdId(string release, string id) => release == First ? id.Split('@')[0] : id;

    [Theory]
    [MemberData(nameof(Releases))]
    public void AdsAndShoutsLoad(string release)
    {
        var cache = Cache(release);
        // Not known until the game or xivpf sends the ad again
        var poster = release == First ? null : SavedFilesSample.Poster;

        var inGame = cache.Find(ListingSource.InGamePartyFinder, AdId(release, "40604@2"))!;
        Assert.Equal((SavedFilesSample.AdText, "Siren", poster), (inGame.Description, inGame.ListedOn, inGame.Poster));
        Assert.Equal((SavedFilesSample.Now.AddMinutes(-50), SavedFilesSample.Now.AddMinutes(-45)), (inGame.FirstSeen, inGame.LastSeen));
        var xivpf = cache.Find(ListingSource.Xivpf, AdId(release, "40610@3"))!;
        Assert.Equal(("Sample Lounge, Lich Goblet W2", "Lich", poster), (xivpf.Description, xivpf.ListedOn, xivpf.Poster));
        Assert.Equal((SavedFilesSample.Now.AddMinutes(-30), SavedFilesSample.Now.AddMinutes(-30)), (xivpf.FirstSeen, xivpf.LastSeen));
        var shout = cache.Find(ListingSource.Shout, SavedFilesSample.Shouter)!;
        Assert.Equal((SavedFilesSample.ShoutText, "Siren", poster), (shout.Description, shout.ListedOn, shout.Poster));
        Assert.Equal((SavedFilesSample.Now.AddMinutes(-20), SavedFilesSample.Now.AddMinutes(-20)), (shout.FirstSeen, shout.LastSeen));
    }

    [Theory]
    [MemberData(nameof(Releases))]
    public void VenuesAndEventsLoad(string release)
    {
        var now = SavedFilesSample.Now;
        var cache = Cache(release);

        var venue = cache.Find(ListingSource.FfxivVenues, "v-1")!;
        Assert.Equal(("Sample Tavern", now.AddHours(-2)), (venue.Title, venue.LastSeen));
        Assert.Equal(new FfxivVenues.Location("Siren", "Empyreum", 16, 20, 0, 3, false), venue.Venue!.Location);
        Assert.Equal(("https://example.com/", "https://discord.gg/SampleInvite", true, SavedFilesSample.Banner),
            (venue.Venue.Website, venue.Venue.Discord, venue.Venue.Sfw, venue.Venue.BannerUri));
        Assert.Equal(["Bar", "Tarot"], venue.Venue.Tags);
        Assert.Equal([new(5, new(1, 30, true, "America/New_York"), new(6, 15, true, "America/New_York"), new(1, 2), new(now.AddHours(10.5), now.AddHours(15.25)))],
            venue.Venue.Schedule);
        Assert.Equal(("A made-up tavern.", true), (venue.About!.Text, venue.About.Cut));
        Assert.Equal(["SampleInvite"], venue.About.Invites);
        Assert.Equal(new FfxivVenues.Location("Lich", "Lavender Beds", 5, 0, 41, 0, true), cache.Find(ListingSource.FfxivVenues, "v-2")!.Venue!.Location);

        var night = cache.Find(ListingSource.Partake, "p-1")!;
        Assert.Equal(("Sample Night", true, now.AddHours(-3)), (night.Title, night.OneOff, night.LastSeen));
        Assert.Equal((now.AddHours(1), now.AddHours(4)), (night.StartsAt, night.EndsAt));
        Assert.Equal(("Siren", "Aether", "Mist W3 P12", "MATURE"), (night.ListedOn, night.DataCentre, night.Location, night.Rating));
        Assert.Equal(["https://example.com/night", "live-music", "sample.webp", "https://example.com/poster.png", "SampleInvite"],
            [.. night.LinkTexts, .. night.SourceTags, .. night.Attachments, .. night.DescriptionImages, .. night.About!.Invites]);
        Assert.Equal(("A made-up night.", true), (night.About.Text, night.About.Cut));

        var market = cache.Find(ListingSource.RpEventCalendar, "r-1")!;
        Assert.Equal(("Sample Market", true, now.AddHours(-4)), (market.Title, market.OneOff, market.LastSeen));
        Assert.Equal(("Siren", "Ul'dah", "Teen", new DateOnly(2026, 11, 1)), (market.ListedOn, market.Location, market.Rating, market.LastValidated));
        Assert.Equal([new ListingOpening(now.AddDays(1), now.AddDays(1).AddHours(2))], market.Openings);
        Assert.Equal(["https://example.com/market", "SampleInvite"], [.. market.LinkTexts, .. market.About!.Invites]);
        Assert.Equal(("A made-up market.", true), (market.About.Text, market.About.Cut));
    }

    [Theory]
    [MemberData(nameof(Releases))]
    public void FetchTimesLoad(string release)
    {
        var cache = Cache(release);

        Assert.Equal(SavedFilesSample.Now.AddMinutes(-30), cache.LastFetched(ListingSource.Xivpf));
        Assert.Equal(SavedFilesSample.Now.AddHours(-3), cache.LastFetched(ListingSource.Partake));
        Assert.Equal(SavedFilesSample.Now.AddHours(-4), cache.LastFetched(ListingSource.RpEventCalendar));
        Assert.Equal(SavedFilesSample.Now.AddHours(-2), cache.LastFetched(ListingSource.FfxivVenues, "Aether"));
    }

    [Theory]
    [MemberData(nameof(Releases))]
    public void KeptImagesShowWithoutFetchingAgain(string release)
    {
        using var store = SavedFilesSample.OpenImages(Images(release));

        var icon = store.Slot(ImageKind.Icon, SavedFilesSample.Icon);
        var splash = store.Slot(ImageKind.Splash, SavedFilesSample.Splash);
        var none = store.Slot(ImageKind.Icon, SavedFilesSample.NoPicture);

        Assert.True(File.Exists(icon.Path));
        Assert.True(File.Exists(splash.Path));
        Assert.NotEqual(icon.Path, splash.Path);
        Assert.Null(none.Path);
        Assert.Equal([false, false, false], [store.Want(icon), store.Want(splash), store.Want(none)]);
    }

    /// <summary>
    /// Finds what the tests above don't name: a value that loading drops is missing when saved again. A
    /// release that drops or renames a saved field on purpose has to say so here, and why that is safe.
    /// </summary>
    [Theory]
    [MemberData(nameof(Releases))]
    public void SavingAgainLosesNothing(string release)
    {
        var again = SavedFiles.All(Cache(release));
        again["../Jaunt.json"] = SavedFilesSample.Json(Settings(release));
        var images = Images(release);
        SavedFilesSample.OpenImages(images).Dispose();
        again["images/index.json"] = File.ReadAllText(Path.Combine(images, "index.json"));

        var folder = Path.Combine(Kept, release, "Jaunt");
        var kept = Directory.EnumerateFiles(Path.Combine(Kept, release), "*.json", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(folder, f).Replace('\\', '/'), File.ReadAllText);
        Assert.NotEmpty(kept);
        Assert.Empty(kept.SelectMany(f => Lost(JsonNode.Parse(f.Value), JsonNode.Parse(again[f.Key]), f.Key)));
    }

    // Where a value of the first isn't in the second, which may hold more
    private static IEnumerable<string> Lost(JsonNode? before, JsonNode? after, string path) => (before, after) switch
    {
        (JsonObject b, JsonObject a) => b.SelectMany(p => a.TryGetPropertyValue(p.Key, out var value) ? Lost(p.Value, value, $"{path} {p.Key}") : [$"{path} {p.Key}"]),
        (JsonArray b, JsonArray a) when b.Count == a.Count => b.Zip(a).SelectMany((pair, i) => Lost(pair.First, pair.Second, $"{path} {i}")),
        _ => JsonNode.DeepEquals(before, after) ? [] : [path],
    };

    /// <summary>
    /// A new version's files are written by the first run of the tests after its <c>&lt;Version&gt;</c> is
    /// set, as <c>dotnet buildingway release prepare</c> does. That run passes, as prepare stops on a
    /// failure, and the release PR can't merge until they are committed: see "Releasing" in CONTRIBUTING.md.
    /// </summary>
    [Fact]
    public async Task TheVersionsFilesAreKept()
    {
        var version = XDocument.Load(Path.Combine(Repo, "Jaunt", "Jaunt.csproj")).Descendants("Version").Single().Value;
        var folder = Path.Combine(Kept, version);
        if (Directory.Exists(folder))
            return;

        Assert.False(
            Environment.GetEnvironmentVariable("CI") == "true",
            $"No files saved by {version} are kept. Run the tests on this branch locally, which writes them to Jaunt.Core.Tests/Fixtures/saved-files/{version}, then commit them.");
        await SavedFilesSample.WriteAsync(folder);
    }

    [Fact]
    public async Task TheSampleFillsEveryField()
    {
        await SavedFilesSample.WriteAsync(temporary);
        File.Delete(Path.Combine(temporary, "Jaunt.json")); // compared with the default settings below instead

        var filled = new Dictionary<string, bool>();
        foreach (var file in Directory.EnumerateFiles(temporary, "*.json", SearchOption.AllDirectories))
            Fill(JsonNode.Parse(await File.ReadAllTextAsync(file)), Path.GetFileName(file), filled);
        Assert.DoesNotContain(filled, f => !f.Value);

        var defaults = new SavedFilesSample.Configuration();
        defaults.Normalize();
        var unset = JsonNode.Parse(SavedFilesSample.Json(defaults))!.AsObject();
        var set = JsonNode.Parse(SavedFilesSample.Json(SavedFilesSample.Settings()))!.AsObject();
        Assert.Equal(["$type", "Version"], Same(unset, set));
        Assert.Equal(["$type"], Same(unset["Filters"]!.AsObject(), set["Filters"]!.AsObject()));
    }

    private static IEnumerable<string> Same(JsonObject a, JsonObject b) => a.Where(p => JsonNode.DeepEquals(p.Value, b[p.Key])).Select(p => p.Key);

    // Whether each field is set in any of the file's entries: false or 0 is also what a lost one loads as
    private static void Fill(JsonNode? node, string path, Dictionary<string, bool> filled)
    {
        filled[path] = filled.GetValueOrDefault(path) || node is JsonObject or JsonArray { Count: > 0 } || (node is JsonValue && node.ToJsonString() is not ("\"\"" or "false" or "0"));
        if (node is JsonObject fields)
        {
            foreach (var (name, value) in fields)
                Fill(value, $"{path} {(name.All(char.IsLetter) ? name : "*")}", filled); // an image's or data centre's key is no field
        }
        else if (node is JsonArray items)
        {
            foreach (var item in items)
                Fill(item, path, filled);
        }
    }
}
