using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Plugin.SelfTest;
using Jaunt.Core.Browser;
using Jaunt.Core.Display;
using Jaunt.Core.Listings;
using Jaunt.Core.Text;
using Jaunt.Listings;
using Jaunt.Text;
using Jaunt.Windows;

namespace Jaunt;

// Dalamud's self-test window (/xldev, Dalamud menu, Open Self-Test; group Jaunt): the checks of
// docs/smoke-test.md that need no look at the screen and no click, one step per check. Each step works
// on its own scratch copies (a scratch folder, cache, settings object and a stand-in for FFXIV Venues),
// so it never touches the user's cache files and runs the same alone or after the others. The
// settings step saves through Dalamud and puts the user's settings back on disk before it ends.
internal sealed class SelfTests(ConfigWindow configWindow, ListingsWindow listingsWindow, Configuration configuration, Gazetteer gazetteer)
{
    // Frames to wait for a background save or fetch: about 5 s at 60 fps
    private const int Timeout = 300;

    // The sample cache's files, each embedded as Jaunt.smoke-test-cache/<path>
    private static readonly string[] SampleFiles =
    [
        ListingCache.MarksFile, ListingCache.FetchTimesFile,
        .. new[] { ListingSource.Xivpf, ListingSource.FfxivVenues, ListingSource.Partake, ListingSource.RpEventCalendar }.Select(ListingCache.SourceFile),
    ];

    private static readonly DateTimeOffset SampleFetched = new(2026, 11, 14, 0, 0, 0, TimeSpan.Zero);

    // Two venues in FFXIV Venues' shape, one on a misspelt world the gazetteer corrects
    private const string VenuesJson = """
        [{"id":"st-1","name":"Self-test Lounge","location":{"world":"Cuchulainn","district":"Mist","ward":14,"plot":33,"apartment":0,"room":0,"subdivision":false},"website":"https://example.com/","discord":null,"schedule":[],"approved":true},
         {"id":"st-2","name":"Self-test Bar","location":{"world":"Bismark","district":"Goblet","ward":3,"plot":7,"apartment":0,"room":0,"subdivision":false},"website":null,"discord":null,"schedule":[],"approved":true}]
        """;

    // Four listings in xivpf's shape: a venue ad, one the game has also sent, a raid and an ad outside North America
    private const string XivpfJson = """
        [{"listing":{"id":9000001,"category":"None","description":{"en":"Self-test Club Mist W14 P33","ja":"Self-test Club Mist W14 P33"},"created_world":{"name":"Cuchulainn"}}},
         {"listing":{"id":9000002,"category":"None","description":{"en":"Self-test Den Goblet W3 P7"},"created_world":{"name":"Gilgamesh"}}},
         {"listing":{"id":9000004,"category":"None","description":{"en":"Self-test Abroad Mist W1 P1"},"created_world":{"name":"Bismarck"}}},
         {"listing":{"id":9000003,"category":"HighEndDuty","description":{"en":"Self-test raid"},"created_world":{"name":"Cuchulainn"}}}]
        """;

    // Four events in Partake's shape at the self-test clock's 20:00: one tonight, one that ended, one with no world and one outside Europe
    private const string PartakeJson = """
        {"data":{"events":[
          {"id":9100001,"title":"Self-test Gala","startsAt":"2026-11-14T21:00:00Z","endsAt":"2026-11-15T01:00:00Z","location":"LB W19 P58","server":{"name":"Lich"},"dataCenter":{"name":"Light"},"team":{"websiteUrl":"https://example.com/","discordUrl":null}},
          {"id":9100002,"title":"Self-test Matinee","startsAt":"2026-11-14T12:00:00Z","endsAt":"2026-11-14T15:00:00Z","location":"Mist W1 P1","server":{"name":"Lich"},"dataCenter":{"name":"Light"},"team":null},
          {"id":9100003,"title":"Self-test Nowhere","startsAt":"2026-11-14T21:00:00Z","endsAt":"2026-11-14T23:00:00Z","location":"TBA","server":null,"dataCenter":null,"team":null},
          {"id":9100004,"title":"Self-test Abroad","startsAt":"2026-11-14T21:00:00Z","endsAt":"2026-11-14T23:00:00Z","location":"Mist W1 P1","server":{"name":"Gilgamesh"},"dataCenter":{"name":"Aether"},"team":null}]}}
        """;


    // Three occurrences in the RP Event Calendar's shape: two of a housing event with a misspelt
    // district, and an open-world one-off; each carries a contact that must not be kept
    private const string RpCalendarJson = """
        [{"uId":"st-a@google.com","eventName":"[M] Self-test Tavern","server":"Balmung","location":"Mists Ward 6, Plot 29","eventURL":"https://example.com/tavern","contacts":"Selftest#0001","description":"Contacts: Selftest#0001","startTimeUTC":"2026-11-15T01:00:00Z","endTimeUTC":"2026-11-15T04:00:00Z","isRecurring":true,"lastValidated":"2026-08-30T00:00:00"},
         {"uId":"st-a@google.com","eventName":"[M] Self-test Tavern","server":"Balmung","location":"Mists Ward 6, Plot 29","eventURL":"https://example.com/tavern","contacts":"Selftest#0001","description":"Contacts: Selftest#0001","startTimeUTC":"2026-11-22T01:00:00Z","endTimeUTC":"2026-11-22T04:00:00Z","isRecurring":true,"lastValidated":"2026-08-30T00:00:00"},
         {"uId":"st-b@google.com","eventName":"Self-test Market","server":"Mateus","location":"North Shroud, Hyrstmill","eventURL":"https://xiv.fyi/stMk","contacts":"Selftest#0002","description":"Contacts: Selftest#0002","startTimeUTC":"2026-11-16T01:00:00Z","endTimeUTC":"2026-11-16T03:00:00Z","isRecurring":false,"lastValidated":null}]
        """;


    private sealed class SelfTestFailure(string message) : Exception(message);

    // One check: its body yields to wait a frame and throws SelfTestFailure to fail
    private sealed class Step(string name, Func<IEnumerable<object?>> body) : ISelfTestStep
    {
#pragma warning disable IDISP006 // Dalamud never disposes a step; CleanUp disposes the enumerator instead
        private IEnumerator<object?>? running;
#pragma warning restore IDISP006

        public string Name => name;

        // Called by Dalamud once per frame while the step is current
        public SelfTestStepResult RunStep()
        {
            running ??= body().GetEnumerator();
            try
            {
                if (running.MoveNext())
                    return SelfTestStepResult.Waiting;
                Plugin.Log.Information($"Self-test PASS: {name}");
                CleanUp();
                return SelfTestStepResult.Pass;
            }
            catch (Exception e)
            {
                if (e is SelfTestFailure)
                    Plugin.Log.Warning($"Self-test FAIL: {name} ({e.Message})");
                else
                    Plugin.Log.Error(e, $"Self-test FAIL: {name} (exception)");
                CleanUp();
                return SelfTestStepResult.Fail;
            }
        }

        // Runs the body's finally blocks, which delete its scratch files; Dalamud may call it twice
        public void CleanUp()
        {
            running?.Dispose();
            running = null;
        }
    }

    public IEnumerable<ISelfTestStep> Steps() =>
    [
        new Step("/jaunt toggles the listings window", JauntToggles),
        new Step("/jaunt config opens Settings and keeps it open", JauntConfigOpens),
        new Step("Settings survive Dalamud's save and load", SettingsRoundTrip),
        new Step("Sample cache: expiry, Clear, Un-hide and a background save", SampleCacheRoundTrip),
        new Step("Unreadable files are moved aside, and marks come from the backup", UnreadableCache),
        new Step("FFXIV Venues: first fetch is recorded", FirstFetch),
        new Step("FFXIV Venues: no fetch inside the 8 h cooldown", Cooldown),
        new Step("FFXIV Venues: a failed fetch counts and keeps venues", FailedFetch),
        new Step("xivpf: first fetch records None ads beside the game's", XivpfFirstFetch),
        new Step("Partake: first fetch records upcoming events, then waits 8 h", PartakeFirstFetch),
        new Step("RP Event Calendar: first fetch records events, then waits 8 h", RpCalendarFirstFetch),
        new Step("RP Event Calendar: an xiv.fyi link looked up shows the site it leads to", RpCalendarForwarders),
        new Step("The open listing browser and Settings draw without allocating", DrawsWithoutAllocating),
        new Step("Places outside housing are read from the game's data in English", PlacesFromGameData),
        new Step("Worlds' data centres, and ads' names leaving them and addresses out", AdNamesFromGameData),
    ];

    // The game's worlds and data centres, which the unit tests only copy: a data centre written before
    // the world is part of the address, never of the name
    private IEnumerable<object?> AdNamesFromGameData()
    {
        // World.DataCenter is out of date for some worlds, so the gazetteer reads the right column
        foreach (var (world, centre) in new[] { ("Phoenix", "Light"), ("Cerberus", "Chaos"), ("Famfrit", "Primal"), ("Siren", "Aether"), ("Seraph", "Dynamis") })
            Check(gazetteer.DataCentreOf(world) == centre, $"{world} was read as on {gazetteer.DataCentreOf(world)}, not {centre}");

        var parser = new AddressParser(gazetteer);
        foreach (var (ad, world, name) in new[]
        {
            ("Final Hour ♪ The after party ♪ Light/Phoenix/Mist/W29/P16! The SFW multi genre DJ.", "Phoenix", "Final Hour The after party"),
            ("Lucid Dream's sushi and bathhouse your favorite venue is now open. Come see us @ primal famfrit Shirogane W13P48 until 00h", "Famfrit", "Lucid Dream's"),
        })
        {
            var normalised = PartyFinderText.Normalise(ad);
            var title = ListingDetails.Title(normalised, parser, world, new DateOnly(2026, 12, 12));
            var read = string.Join("; ", parser.Ranges(normalised, world).Select(r => normalised.Text[r]));
            var centres = string.Join(", ", gazetteer.TravelRegion(world)?.DataCentres ?? []);
            Check(title == name, $"\"{ad}\" was titled \"{title}\", not \"{name}\"; its addresses were read from \"{read}\"; {world}'s region has data centres {centres}");
        }

        yield break;
    }

    // Whatever the client's language: zones and labels by their English names, an aetheryte where the
    // map shows it, the aetheryte serving a zone without one, and no zone for a housing district's twin
    private IEnumerable<object?> PlacesFromGameData()
    {
        var places = GamePlacesLoader.Load(Plugin.DataManager);
        var hyrstmill = places.InLocation("North Shroud, Hyrstmill", "Mateus");
        Check(hyrstmill.Count == 1 && hyrstmill[0].Spot == "Hyrstmill" && hyrstmill[0].Point is { X: > 28.3f and < 28.7f, Y: > 19.5f and < 19.9f },
            $"North Shroud, Hyrstmill gave {string.Join("; ", hyrstmill.Select(p => p.Display()))}");
        var aetheryte = places.InAd("Meet at the Limsa aetheryte!", null);
        Check(aetheryte.Count == 1 && aetheryte[0].Point is { X: > 9.4f and < 9.8f, Y: > 11.0f and < 11.4f },
            $"the Limsa aetheryte gave {string.Join("; ", aetheryte.Select(p => p.Display()))}");
        var oldGridania = places.InLocation("Old Gridania, Apkallu Falls", "Mateus");
        Check(oldGridania.Count == 1 && oldGridania[0].Copied() == "Mateus, tp New Gridania",
            $"Old Gridania copied {string.Join("; ", oldGridania.Select(p => p.Copied()))}");
        Check(places.InLocation("Mist", "Mateus").Count == 0, "Mist was read as a zone outside housing");
        yield break;
    }

    // Frames to watch each window draw for
    private const int WatchedFrames = 120;

    // Needs both windows already open, as docs/smoke-test.md says, since opening the browser fetches.
    // Frames that rebuilt the list, filled a cache or paused for a GC are left out (AllocationWatch); the rest must
    // allocate nothing, and most frames must be such steady ones, or a cache refilled every frame would
    // hide an allocation
    private IEnumerable<object?> DrawsWithoutAllocating()
    {
        Check(listingsWindow.IsOpen && configWindow.IsOpen,
            "open the listing browser (/jaunt) with a listing selected and Settings (/jaunt config) with every group expanded, then run this step");

        (string Name, AllocationWatch Watch)[] windows = [("listing browser", listingsWindow.DrawAllocations), ("Settings", configWindow.DrawAllocations)];
        var start = windows.Select(w => w.Watch.Frames).ToArray();
        var seen = (int[])start.Clone();
        var steady = new int[windows.Length];
        var worst = new long[windows.Length];
        for (var frame = 0; frame < WatchedFrames; frame++)
        {
            yield return null;
            for (var i = 0; i < windows.Length; i++)
            {
                var watch = windows[i].Watch;
                if (watch.Frames == seen[i])
                    continue;
                seen[i] = watch.Frames;
                if (watch.Last is { } bytes)
                {
                    steady[i]++;
                    worst[i] = Math.Max(worst[i], bytes);
                }
            }
        }

        for (var i = 0; i < windows.Length; i++)
        {
            var drawn = windows[i].Watch.Frames - start[i];
            Check(drawn > 0, $"the {windows[i].Name} didn't draw; uncollapse it");
            Check(steady[i] * 2 >= drawn, $"the {windows[i].Name} filled a cache or paused for a GC on {drawn - steady[i]} of {drawn} frames");
            Check(worst[i] == 0, $"the {windows[i].Name} allocated up to {worst[i]} bytes in a frame");
        }
    }

    private static void Check(bool condition, string detail)
    {
        if (!condition)
            throw new SelfTestFailure(detail);
    }

    private static IEnumerable<object?> WaitFor(Task task, string what)
    {
        for (var frames = 0; !task.IsCompleted; frames++)
        {
            Check(frames < Timeout, $"{what} took more than {Timeout} frames");
            yield return null;
        }
    }

    // Both toggles run within one frame, so the window never draws and opening it fetches nothing
    private IEnumerable<object?> JauntToggles()
    {
        var wasOpen = listingsWindow.IsOpen;
        var configWasOpen = configWindow.IsOpen;
        try
        {
            Plugin.CommandManager.ProcessCommand("/jaunt");
            Check(listingsWindow.IsOpen != wasOpen, "the first /jaunt didn't toggle the listings window");
            Plugin.CommandManager.ProcessCommand("/jaunt");
            Check(listingsWindow.IsOpen == wasOpen, "the second /jaunt didn't toggle it back");
            Check(configWindow.IsOpen == configWasOpen, "/jaunt changed the Settings window");
        }
        finally
        {
            listingsWindow.IsOpen = wasOpen;
            configWindow.IsOpen = configWasOpen;
        }

        yield break;
    }

    private IEnumerable<object?> JauntConfigOpens()
    {
        var wasOpen = configWindow.IsOpen;
        var listingsWasOpen = listingsWindow.IsOpen;
        try
        {
            configWindow.IsOpen = false;
            Plugin.CommandManager.ProcessCommand("/jaunt config");
            Check(configWindow.IsOpen, "/jaunt config didn't open Settings");
            Plugin.CommandManager.ProcessCommand("/jaunt config");
            Check(configWindow.IsOpen, "a second /jaunt config closed Settings");
            Check(listingsWindow.IsOpen == listingsWasOpen, "/jaunt config toggled the listings window");
        }
        finally
        {
            configWindow.IsOpen = wasOpen;
            listingsWindow.IsOpen = listingsWasOpen;
        }

        yield break;
    }

    // Saves a different settings object, so the live one is never changed, then saves the user's again
    private IEnumerable<object?> SettingsRoundTrip()
    {
        var probe = new Configuration
        {
            RefreshCooldownMinutes = configuration.RefreshCooldownMinutes == 125 ? 130 : 125,
            TimeFormat = configuration.TimeFormat == Core.Display.TimeFormat.System ? Core.Display.TimeFormat.TwentyFourHour : Core.Display.TimeFormat.System,
            ExpandedSections = [Core.SettingsSection.Display],
        };
        try
        {
            Plugin.PluginInterface.SavePluginConfig(probe);
            var loaded = Plugin.PluginInterface.GetPluginConfig() as Configuration;
            Check(loaded is not null, "GetPluginConfig returned no Jaunt settings");
            Check(loaded!.RefreshCooldownMinutes == probe.RefreshCooldownMinutes, $"cooldown came back as {loaded.RefreshCooldownMinutes}, not {probe.RefreshCooldownMinutes}");
            Check(loaded.TimeFormat == probe.TimeFormat, $"time format came back as {loaded.TimeFormat}, not {probe.TimeFormat}");
            Check(loaded.ExpandedSections is { Count: 1 } sections && sections.Contains(Core.SettingsSection.Display), "the expanded sections didn't come back as saved");
        }
        finally
        {
            configuration.Save();
        }

        yield break;
    }

    private static string ScratchFolder()
    {
        var folder = Path.Combine(Plugin.PluginInterface.ConfigDirectory.FullName, "self-test");
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static void CopySample(string folder)
    {
        foreach (var file in SampleFiles)
        {
            var resource = $"Jaunt.smoke-test-cache/{file}";
            using var stream = typeof(SelfTests).Assembly.GetManifestResourceStream(resource)
                ?? throw new SelfTestFailure($"the build has no {resource}");
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var path = Path.Combine(folder, file.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, reader.ReadToEnd());
        }
    }

    // The same cases as "With the sample cache" in docs/smoke-test.md, on a scratch copy
    private static IEnumerable<object?> SampleCacheRoundTrip()
    {
        var folder = ScratchFolder();
        try
        {
            CopySample(folder);
            using var store = new ListingCacheStore(folder, Plugin.Log);
            var cache = store.Load();
            Check(cache.Count == 8, $"loaded {cache.Count} listings, not 8");
            var expired = cache.RemoveExpired(DateTimeOffset.UtcNow);
            Check(expired == 2, $"{expired} expired on load, not 2");
            var hidden = string.Join(", ", cache.HiddenListings().Select(l => l.Title));
            Check(hidden == "Another hidden, Hidden lounge", $"hidden venues are \"{hidden}\"");
            var cleared = cache.ClearUnmarked();
            Check(cleared == 2, $"Clear removed {cleared}, not 2");
            var unhidden = cache.Find(ListingSource.FfxivVenues, "v-8");
            Check(unhidden is not null, "\"Another hidden\" is missing after Clear");
            unhidden!.Hidden = false;

            store.Save(cache);
            foreach (var wait in WaitFor(store.Pending, "the background save"))
                yield return wait;
            Check(File.Exists(Path.Combine(folder, ListingCache.MarksBackupFile)), "the marks file before the save wasn't kept as marks.json.bak");

            var saved = new ListingCacheStore(folder, Plugin.Log).Load();
            var titles = string.Join(", ", saved.Listings.Select(l => l.Title).Order(StringComparer.Ordinal));
            Check(titles == "Another hidden, Favourite café, Hidden lounge, Visited night", $"read back \"{titles}\"");
            hidden = string.Join(", ", saved.HiddenListings().Select(l => l.Title));
            Check(hidden == "Hidden lounge", $"after Un-hide and a reload, hidden venues are \"{hidden}\"");
            Check(saved.LastFetched(ListingSource.FfxivVenues, "Materia") == SampleFetched, "the FFXIV Venues fetch time wasn't kept");
            cleared = saved.ClearUnmarked();
            Check(cleared == 1, $"Clear after Un-hide removed {cleared}, not 1");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static IEnumerable<object?> UnreadableCache()
    {
        var folder = ScratchFolder();
        try
        {
            const string broken = "{ not a cache";
            const string backup = """{"version":1,"marks":[{"source":"FfxivVenues","id":"v-1","title":"Backed-up lounge","hidden":true}]}""";
            var marks = Path.Combine(folder, ListingCache.MarksFile);
            var venues = Path.Combine(folder, "cache", "FfxivVenues.json");
            Directory.CreateDirectory(Path.GetDirectoryName(venues)!);
            File.WriteAllText(marks, broken);
            File.WriteAllText(Path.Combine(folder, ListingCache.MarksBackupFile), backup);
            File.WriteAllText(venues, broken);
            Plugin.Log.Information("Self-test: the two warnings about marks.json and FfxivVenues.json below are expected");
            using var store = new ListingCacheStore(folder, Plugin.Log);
            var cache = store.Load();
            var hidden = string.Join(", ", cache.HiddenListings().Select(l => l.Title));
            Check(hidden == "Backed-up lounge", $"hidden venues are \"{hidden}\", not the backup's");
            Check(cache.Count == 1, $"started with {cache.Count} listings, not only the backed-up mark");
            Check(!File.Exists(marks) && !File.Exists(venues), "an unreadable file is still in place");
            Check(File.Exists(marks + ".bad") && File.ReadAllText(marks + ".bad") == broken, "marks.json.bad doesn't hold the unreadable file");
            Check(File.Exists(venues + ".bad") && File.ReadAllText(venues + ".bad") == broken, "FfxivVenues.json.bad doesn't hold the unreadable file");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }

        yield break;
    }

    private IEnumerable<object?> FirstFetch()
    {
        using var rig = new VenueRig(gazetteer);
        var start = rig.Time.Now;
        rig.Listings.FetchIfDue();
        Check(rig.Cache.LastFetched(ListingSource.FfxivVenues, "Materia") == start, "the request wasn't recorded before it was sent");
        foreach (var wait in WaitFor(rig.Listings.Fetching, "the fetch"))
            yield return wait;

        Check(rig.Handler.Requests == 1, $"{rig.Handler.Requests} requests, not 1 for Materia, the only data centre in Oceania");
        Check(
            rig.Handler.LastUri?.Query.EndsWith("&dataCenter=Materia", StringComparison.Ordinal) == true,
            $"asked for {rig.Handler.LastUri}, not Materia's venues");
        Check(rig.Cache.Count == 2, $"{rig.Cache.Count} venues recorded, not 2");
        var bar = rig.Cache.Find(ListingSource.FfxivVenues, "st-2");
        var world = bar is null ? null : FfxivVenues.Show(bar, gazetteer).Address?.World;
        Check(world == "Bismarck", $"the venue on Bismark has world \"{world}\"");
        Check(rig.Saves >= 2, $"saved {rig.Saves} times, not after the request and again after the venues");
    }

    private IEnumerable<object?> Cooldown()
    {
        using var rig = new VenueRig(gazetteer);
        var start = rig.Time.Now;
        rig.Listings.FetchIfDue();
        foreach (var wait in WaitFor(rig.Listings.Fetching, "the first fetch"))
            yield return wait;

        rig.Time.Now = start + RefreshPolicy.Minimum(ListingSource.FfxivVenues)!.Value - TimeSpan.FromMinutes(1);
        rig.Listings.FetchIfDue();
        Check(rig.Handler.Requests == 1, "fetched again inside the cooldown");
        Check(rig.Cache.LastFetched(ListingSource.FfxivVenues, "Materia") == start, "a skipped fetch changed the fetch time");

        rig.Time.Now += TimeSpan.FromMinutes(1);
        rig.Listings.FetchIfDue();
        foreach (var wait in WaitFor(rig.Listings.Fetching, "the second fetch"))
            yield return wait;
        Check(rig.Handler.Requests == 2, "didn't fetch once the cooldown had passed");
        Check(rig.Cache.LastFetched(ListingSource.FfxivVenues, "Materia") == rig.Time.Now, "the second request wasn't recorded");
    }

    private IEnumerable<object?> FailedFetch()
    {
        using var rig = new VenueRig(gazetteer);
        rig.Listings.FetchIfDue();
        foreach (var wait in WaitFor(rig.Listings.Fetching, "the first fetch"))
            yield return wait;

        rig.Handler.Fail = true;
        rig.Time.Now += RefreshPolicy.Minimum(ListingSource.FfxivVenues)!.Value;
        var failedAt = rig.Time.Now;
        Plugin.Log.Information("Self-test: the warning about fetching venues below is expected");
        rig.Listings.FetchIfDue();
        foreach (var wait in WaitFor(rig.Listings.Fetching, "the failing fetch"))
            yield return wait;

        Check(rig.Handler.Requests == 2, $"{rig.Handler.Requests} requests, not 2");
        Check(rig.Cache.LastFetched(ListingSource.FfxivVenues, "Materia") == failedAt, "the failed request wasn't recorded");
        Check(rig.Cache.Count == 2, $"{rig.Cache.Count} venues left after the failure, not 2");

        rig.Listings.FetchIfDue();
        Check(rig.Handler.Requests == 2, "retried straight after the failure");
    }

    private IEnumerable<object?> XivpfFirstFetch()
    {
        var time = new ManualTime();
        var cache = new ListingCache();
        var inGame = cache.SeenAd(ListingSource.InGamePartyFinder, PartyFinderAds.KeyOf("9000002", gazetteer.TravelRegion("Gilgamesh")!), "Self-test Den Goblet W3 P7", "Gilgamesh", time.Now.AddDays(-1));
        var start = time.Now;
        var saves = 0;
        using var listings = FetchedListings.Xivpf(() => gazetteer.TravelRegion("Cuchulainn"), gazetteer, cache, new Configuration(), Plugin.Framework, Plugin.Log, () => saves++, new FakeSource(XivpfJson), time);
        listings.FetchIfDue();
        Check(cache.LastFetched(ListingSource.Xivpf) == start, "the request wasn't recorded before it was sent");
        foreach (var wait in WaitFor(listings.Fetching, "the fetch"))
            yield return wait;

        var club = cache.Find(ListingSource.Xivpf, PartyFinderAds.KeyOf("9000001", gazetteer.TravelRegion("Cuchulainn")!));
        Check(club?.Description == "Self-test Club Mist W14 P33" && club.ListedOn == "Cuchulainn", "the venue ad wasn't recorded with its text and world");
        Check(cache.Find(ListingSource.Xivpf, PartyFinderAds.KeyOf("9000003", gazetteer.TravelRegion("Cuchulainn")!)) is null, "the raid listing was recorded");
        Check(cache.Find(ListingSource.Xivpf, PartyFinderAds.KeyOf("9000004", gazetteer.TravelRegion("Bismarck")!)) is not null, "the ad on Bismarck, outside North America, wasn't recorded");
        var den = cache.Find(ListingSource.Xivpf, PartyFinderAds.KeyOf("9000002", gazetteer.TravelRegion("Cuchulainn")!));
        Check(den is not null && Xivpf.ShownInGame(cache, den), "the ad the game also sent isn't left to the in-game copy");
        Check(inGame.LastSeen == start, "the in-game copy's last seen time didn't move to the fetch");
        Check(saves >= 2, $"saved {saves} times, not after the request and again after the ads");

        time.Now += TimeSpan.FromMinutes(RefreshPolicy.DefaultCooldownMinutes - 1);
        listings.FetchIfDue();
        Check(cache.LastFetched(ListingSource.Xivpf) == start, "fetched again inside the 10 min cooldown");
    }

    private IEnumerable<object?> PartakeFirstFetch()
    {
        var time = new ManualTime();
        var cache = new ListingCache();
        var start = time.Now;
        var saves = 0;
#pragma warning disable IDISP001 // The fetcher's HttpClient disposes it
        var source = new FakeSource(PartakeJson);
#pragma warning restore IDISP001
        using var listings = FetchedListings.Partake(() => gazetteer.TravelRegion("Lich"), gazetteer, cache, new Configuration(), Plugin.Framework, Plugin.Log, () => saves++, source, time);
        listings.FetchIfDue();
        Check(cache.LastFetched(ListingSource.Partake) == start, "the request wasn't recorded before it was sent");
        foreach (var wait in WaitFor(listings.Fetching, "the fetch"))
            yield return wait;

        Check(source.Requests == 1 && source.LastMethod == HttpMethod.Post, $"sent {source.Requests} requests ({source.LastMethod}), not one POST for a short page");
        var gala = cache.Find(ListingSource.Partake, "9100001");
        Check(gala is { OneOff: true, ListedOn: "Lich", DataCentre: "Light", Location: "LB W19 P58" } && gala.StartsAt == start.AddHours(1),
            "the upcoming event wasn't recorded with its world, location and times");
        Check(cache.Find(ListingSource.Partake, "9100002") is null, "the event that ended was recorded");
        Check(cache.Find(ListingSource.Partake, "9100003") is null, "the event with no world was recorded");
        Check(cache.Find(ListingSource.Partake, "9100004") is not null, "the event on Gilgamesh, outside Europe, wasn't recorded");
        Check(saves >= 2, $"saved {saves} times, not after the request and again after the events");

        time.Now += RefreshPolicy.Minimum(ListingSource.Partake)!.Value - TimeSpan.FromMinutes(1);
        listings.FetchIfDue();
        Check(source.Requests == 1, "fetched again inside the 8 h cooldown");
    }

    private IEnumerable<object?> RpCalendarFirstFetch()
    {
        var parser = new AddressParser(gazetteer);
        var time = new ManualTime();
        var cache = new ListingCache();
        var start = time.Now;
        var saves = 0;
        using var listings = FetchedListings.RpEventCalendar(() => gazetteer.TravelRegion("Balmung"), gazetteer, cache, new Configuration(), Plugin.Framework, Plugin.Log, () => saves++, new FakeSource(RpCalendarJson), time);
        listings.FetchIfDue();
        Check(cache.LastFetched(ListingSource.RpEventCalendar) == start, "the request wasn't recorded before it was sent");
        foreach (var wait in WaitFor(listings.Fetching, "the fetch"))
            yield return wait;

        var tavern = cache.Find(ListingSource.RpEventCalendar, "st-a@google.com");
        Check(tavern is { Title: "[M] Self-test Tavern", ListedOn: "Balmung" }, "the tavern's name and server weren't kept as sent");
        var shownTavern = RpEventCalendar.Show(tavern!, parser);
        Check(
            shownTavern.Address == new HousingAddress("Balmung", WorldSource.Text, District.Mist, 6, 29),
            $"the tavern's address wasn't read from \"Mists Ward 6, Plot 29\" on Balmung ({shownTavern.Address})");
        Check(shownTavern.Title == "Self-test Tavern", $"the [M] tag wasn't removed from the shown title (\"{shownTavern.Title}\")");
        Check(tavern!.Openings.Count == 2 && tavern.LastValidated == new DateOnly(2026, 8, 30), "the tavern's two dates or validation weren't kept");
        var market = cache.Find(ListingSource.RpEventCalendar, "st-b@google.com");
        Check(market is { OneOff: true, LastValidated: null }, "the open-world market wasn't kept as a never-validated one-off");
        Check(
            RpEventCalendar.Show(market!, parser) is { Address: null, Location: "North Shroud, Hyrstmill" },
            "the open-world market doesn't show its location as text");
        cache.ChangedAll();
        var saved = string.Concat(cache.TakeChanges().Select(file => file.Json()));
        Check(!saved.Contains("Selftest#", StringComparison.Ordinal), "a contact was saved in the cache");
        Check(saves >= 2, $"saved {saves} times, not after the request and again after the events");

        time.Now += RefreshPolicy.Minimum(ListingSource.RpEventCalendar)!.Value - TimeSpan.FromMinutes(1);
        listings.FetchIfDue();
        Check(cache.LastFetched(ListingSource.RpEventCalendar) == start, "fetched again inside the 8 h minimum, with a 10 min setting");
    }

    private IEnumerable<object?> RpCalendarForwarders()
    {
        var parser = new AddressParser(gazetteer);
        var cache = new ListingCache();
        using var listings = FetchedListings.RpEventCalendar(
            () => gazetteer.TravelRegion("Balmung"), gazetteer, cache, new Configuration(), Plugin.Framework, Plugin.Log, () => { },
            new FakeSource(RpCalendarJson), new ManualTime());
        listings.FetchIfDue();
        foreach (var wait in WaitFor(listings.Fetching, "the fetch"))
            yield return wait;

        var market = cache.Find(ListingSource.RpEventCalendar, "st-b@google.com");
        var codes = market is null ? [] : RpEventCalendar.Show(market, parser, cache.Forwards).ForwarderCodes;
        Check(codes.SequenceEqual(["stMk"]), $"the market's codes to look up are {string.Join(", ", codes)}, not its one xiv.fyi link");

        using var forwarder = new FakeForwarder();
        using var lookups = new ForwarderLookups(forwarder, FetchedListings.UserAgent);
        Check(cache.Forwards.Want("stMk", DateTimeOffset.UtcNow), "the market's code wasn't due a lookup");
        foreach (var wait in WaitFor(lookups.Start("stMk", DateTimeOffset.UtcNow), "the lookup"))
            yield return wait;

        Check(lookups.Apply(cache.Forwards, DateTimeOffset.UtcNow + ForwarderLookups.Quiet), "the lookup's result wasn't applied");
        Check(forwarder.Requests == 1 && forwarder.LastUri == new Uri("https://xiv.fyi/stMk"), $"asked xiv.fyi {forwarder.Requests} times, last for {forwarder.LastUri}");
        var links = RpEventCalendar.Show(market!, parser, cache.Forwards).Links;
        Check(links.SequenceEqual([FakeForwarder.Site]), $"the market shows {string.Join(", ", links)}, not the site its link leads to");
    }

    /// <summary>xiv.fyi as a stand-in: every code redirects to one site.</summary>
    private sealed class FakeForwarder : HttpMessageHandler
    {
        public static readonly Uri Site = new("https://example.com/market");

        private int requests;

        public int Requests => Volatile.Read(ref requests);

        public Uri? LastUri { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastUri = request.RequestUri;
            Interlocked.Increment(ref requests);
            var response = new HttpResponseMessage(HttpStatusCode.Found);
            response.Headers.Location = Site;
            return Task.FromResult(response);
        }
    }

    private sealed class ManualTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 11, 14, 20, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    // Stands in for a fetched source: answers every request with the body, or fails like a network error
    private sealed class FakeSource(string body) : HttpMessageHandler
    {
        private int requests;

        public int Requests => Volatile.Read(ref requests);

        public volatile bool Fail;

        public HttpMethod? LastMethod { get; private set; }

        public Uri? LastUri { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastMethod = request.Method;
            LastUri = request.RequestUri;
            Interlocked.Increment(ref requests);
            if (Fail)
                throw new HttpRequestException("self-test: no network");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    // A fetcher on a scratch cache with default settings, the fake source, a clock the step moves, and
    // a character in Oceania, whose one data centre takes one request
    private sealed class VenueRig : IDisposable
    {
        public ManualTime Time { get; } = new();
        public FakeSource Handler { get; } = new(VenuesJson);
        public ListingCache Cache { get; } = new();
        public FetchedListings Listings { get; }
        public int Saves { get; private set; }

        public VenueRig(Gazetteer gazetteer) =>
            Listings = FetchedListings.FfxivVenues(() => gazetteer.TravelRegion("Bismarck"), Cache, new Configuration(), Plugin.Framework, Plugin.Log, () => Saves++, Handler, Time);

        // Also disposes Handler, through the fetcher's HttpClient
        public void Dispose() => Listings.Dispose();
    }
}
