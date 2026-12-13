using System.Net;
using Jaunt.Core.Browser;
using Jaunt.Core.Display;
using Jaunt.Core.Images;
using Jaunt.Core.Listings;
using Jaunt.Core.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace Jaunt.Core.Tests;

/// <summary>
/// Writes every file the plugin saves, with made-up data in every field, as the current code saves it.
/// Each release's files are kept in Fixtures/saved-files, for <see cref="OlderReleasesTests"/>: when a
/// release saves something new, fill it in here. The kept files never change, so what they hold must stay.
/// </summary>
internal static class SavedFilesSample
{
    public static readonly DateTimeOffset Now = new(2026, 11, 14, 20, 0, 0, TimeSpan.Zero);

    public const string AdText = " Sample Tavern | Siren Empyreum W16 | open until 11pm ST";
    public const string ShoutText = "Sample Stage is open now! Siren Mist W3 P12";
    public const string Banner = "https://example.com/banner.png";

    public static readonly string Poster = Blacklist.KeyOf("Sample Player", "Siren")!;
    public static readonly string Shouter = Shouts.IdOf("Sample Player", "Siren");
    public static readonly AddressKey Plot = new("SIREN", District.Empyreum, 16, 20, null, false);
    public static readonly AddressKey Apartment = new("LICH", District.LavenderBeds, 5, null, 41, true);

    /// <summary>Discord and the website have no picture, so the venue's icon comes from its banner.</summary>
    public static readonly IReadOnlyList<ImageSource> Icon =
        [new DiscordSource("SampleInvite"), new FaviconSource(new Uri("https://example.com/")), new PictureSource(new Uri(Banner))];

    public static readonly IReadOnlyList<ImageSource> Splash = [new PictureSource(new Uri(Banner))];
    public static readonly IReadOnlyList<ImageSource> NoPicture = [new PictureSource(new Uri("https://example.com/gone.png"))];

    /// <summary>Stands in for the plugin's Configuration, and is saved under its name.</summary>
    public sealed class Configuration : ConfigurationBase
    {
        public int Version { get; set; }
    }

    private sealed class PluginNames : DefaultSerializationBinder
    {
        public override void BindToName(Type serializedType, out string? assemblyName, out string? typeName)
        {
            if (serializedType == typeof(Configuration))
                (assemblyName, typeName) = ("Jaunt", "Jaunt.Configuration");
            else
                base.BindToName(serializedType, out assemblyName, out typeName);
        }
    }

    /// <summary>The settings as Dalamud's PluginConfigurations.SerializeConfig writes them.</summary>
    public static string Json(Configuration settings) => JsonConvert.SerializeObject(settings, Formatting.Indented, new JsonSerializerSettings
    {
        TypeNameAssemblyFormatHandling = TypeNameAssemblyFormatHandling.Simple,
        TypeNameHandling = TypeNameHandling.Objects,
        SerializationBinder = new PluginNames(),
    });

    /// <summary>Writes the files as they lie under Dalamud's pluginConfigs folder.</summary>
    public static async Task WriteAsync(string folder)
    {
        var files = SavedFiles.All(Cache());
        foreach (var (path, json) in files)
        {
            var full = Path.Combine(folder, "Jaunt", path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            await File.WriteAllTextAsync(full, json);
        }

        await File.WriteAllTextAsync(Path.Combine(folder, "Jaunt.json"), Json(Settings()));
        await WriteImagesAsync(Path.Combine(folder, "Jaunt", "images"));
    }

    /// <summary>Every setting away from its default, so one that is lost shows.</summary>
    public static Configuration Settings() => new()
    {
        RefreshCooldownMinutes = 45,
        TimeFormat = TimeFormat.TwentyFourHour,
        DateFormat = DateFormat.Iso,
        CalendarFormat = CalendarFormat.Outlook,
        AutoMarkVisited = false,
        ResolveForwarders = true,
        SelectedSource = ListingSource.Partake,
        SelectedId = "p-1",
        Filters = new BrowserFilters
        {
            SfwOnly = false, Favourites = true, HideVisited = true, ShowHidden = true,
            Tags = Interests.Bars | Interests.Gambling, Search = "jazz -\"open mic\"",
        },
        ExpandedSections = [SettingsSection.Display, SettingsSection.Calendar],
    };

    private static ListingCache Cache()
    {
        var cache = new ListingCache();
        foreach (var minutes in (int[])[-50, -45])
            cache.SeenAd(ListingSource.InGamePartyFinder, "40604@2", AdText, "Siren", Now.AddMinutes(minutes), poster: Poster).Hidden = true;
        cache.SeenAd(ListingSource.Xivpf, "40610@3", "Sample Lounge, Lich Goblet W2", "Lich", Now.AddMinutes(-30), poster: Poster).Favourite = true;

        FfxivVenues.Record(cache, [
            new("v-1", "Sample Tavern", new(
                new("Siren", "Empyreum", 16, 20, 0, 3, false), "https://example.com/", "https://discord.gg/SampleInvite",
                [new(5, new(1, 30, true, "America/New_York"), new(6, 15, true, "America/New_York"), new(1, 2), new(Now.AddHours(10.5), Now.AddHours(15.25)))],
                true, ["Bar", "Tarot"], Banner),
                new("A made-up tavern.", true, ["SampleInvite"])),
            new("v-2", "Sample Flat", new(new("Lich", "Lavender Beds", 5, 0, 41, 0, true), null, null, null)),
        ], Now.AddHours(-2));
        Partake.Record(cache, [new(
            "p-1", "Sample Night", Now.AddHours(1), Now.AddHours(4), "Siren", "Aether", "Mist W3 P12", ["https://example.com/night"], "MATURE", ["live-music"],
            new("A made-up night.", true, ["SampleInvite"]), ["sample.webp"], ["https://example.com/poster.png"])], Now.AddHours(-3));
        RpEventCalendar.Record(cache, [new(
            "r-1", "Sample Market", "Siren", "Ul'dah", "Teen", ["https://xiv.fyi/Smpl"], [new(Now.AddDays(1), Now.AddDays(1).AddHours(2))], true,
            new DateOnly(2026, 11, 1), new("A made-up market.", true, ["SampleInvite"]))], Now.AddHours(-4));
        cache.Forwards.TakeDue(cache.Listings, Now.AddHours(-4));
        cache.Forwards.Record([("Smpl", new Uri("https://example.com/market"))]);
        cache.SeenAd(ListingSource.Shout, Shouter, ShoutText, "Siren", Now.AddMinutes(-20), poster: Poster).Visited = true;
        cache.Find(ListingSource.FfxivVenues, "v-1")!.Favourite = true;
        cache.Find(ListingSource.Partake, "p-1")!.Visited = true;
        cache.Find(ListingSource.RpEventCalendar, "r-1")!.Hidden = true;

        var plot = cache.Place(Plot);
        plot.Title = "Sample Tavern";
        plot.ShownAddress = "Siren, Empyreum, W16, P20";
        plot.Favourite = plot.Visited = true;
        plot.VenueIds.Add("v-1");
        plot.Websites.Add("example.com");
        plot.Discords.Add("SampleInvite");
        var apartment = cache.Place(Apartment);
        apartment.Title = "Sample Flat";
        apartment.ShownAddress = "Lich, Lavender Beds, W5 subdivision, A41";
        apartment.Hidden = true;

        cache.Fetched(ListingSource.Xivpf, Now.AddMinutes(-30));
        cache.Fetched(ListingSource.Partake, Now.AddHours(-3));
        cache.Fetched(ListingSource.RpEventCalendar, Now.AddHours(-4));
        cache.Fetched(ListingSource.FfxivVenues, Now.AddHours(-2), "Aether");
        return cache;
    }

    private static async Task WriteImagesAsync(string folder)
    {
        using (var store = OpenImages(folder))
        {
            foreach (var (kind, sources) in ((ImageKind, IReadOnlyList<ImageSource>)[])[(ImageKind.Icon, Icon), (ImageKind.Splash, Splash), (ImageKind.Icon, NoPicture)])
            {
                store.Want(store.Slot(kind, sources));
                await store.Idle;
            }
        }

        // The index is what a later release has to read; the pictures it names needn't be kept here
        foreach (var picture in Directory.EnumerateFiles(folder, "*.png"))
            File.Delete(picture);
    }

    /// <summary>An image store an hour before <see cref="Now"/>, over a network that has only the banner.</summary>
    public static ImageStore OpenImages(string folder) =>
        new(folder, new OnlyTheBanner(), "Jaunt/test", (message, e) => throw new InvalidOperationException(message, e), new FixedTime(), process: (data, _) => data);

    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now.AddHours(-1);
    }

    private sealed class OnlyTheBanner : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(request.RequestUri!.AbsoluteUri == Banner ? HttpStatusCode.OK : HttpStatusCode.NotFound)
            {
                Content = new ByteArrayContent([1]),
                RequestMessage = request,
            });
    }
}
