using Jaunt.Core.Browser;
using Jaunt.Core.Display;
using Jaunt.Core.Listings;
using Jaunt.Core.Text;

namespace Jaunt.Core.Tests;

/// <summary>
/// Per-frame code that allocates makes the garbage collector pause the game. Each test here runs a
/// per-frame method like the game would and checks it allocates nothing; see "Per-frame code" in
/// CONTRIBUTING.md.
/// </summary>
public class PerFrameAllocationTests
{
    // The first runs allocate while the JIT compiles the code, so they don't count
    private const int WarmUpRuns = 3;
    private const int Frames = 100_000;

    private static readonly DateTimeOffset Now = new(2026, 11, 14, 20, 0, 0, TimeSpan.Zero);
    private static readonly AddressKey Tavern = new("SIREN", District.Empyreum, 16, 20, null, false);

    private static readonly EntryMark[] Marks = [EntryMark.Favourite, EntryMark.Visited, EntryMark.Hidden];

    // The list's star and tick for each row drawn, and each mark button's tooltip in the detail pane
    [Fact]
    public void EntryMarksDoNotAllocatePerFrame()
    {
        var cache = new ListingCache();
        var favouriteAd = cache.SeenAd(ListingSource.InGamePartyFinder, "a", "Tavern Empyreum W16 P20", "Siren", Now);
        favouriteAd.Favourite = true;
        var plainAd = cache.SeenAd(ListingSource.InGamePartyFinder, "b", "Tavern Empyreum W16 P20", "Siren", Now);
        var calendarEvent = cache.Seen(ListingSource.Partake, "e", "Gala", Now, oneOff: true);
        var place = cache.Place(Tavern);
        place.Visited = true;

        // Marked by its place, by a listing past the first, and not at all; each target too
        MarkEntry[] entries =
        [
            Entry([Tavern], plainAd),
            Entry([], plainAd, favouriteAd),
            Entry([], plainAd, calendarEvent),
            Entry([], plainAd),
        ];
        PlaceMark?[] places = [place, null, null, null];

        AssertNoAllocation(() => DrawMarks(entries, places));
    }

    // Each ad's title, by the event and the venue at its address and one read from its text
    [Fact]
    public void AdTitlesDoNotAllocatePerFrame()
    {
        var cache = new ListingCache { Parser = TestGazetteer.Parser };
        FfxivVenues.Record(cache, [new("v", "The Tavern", new(new("Siren", "Empyreum", 16, 20, 0, 0, false), null, null, []))], Now);
        Partake.Record(cache, [new("e", "Harvest Ball", Now, Now.AddHours(3), "Siren", "Aether", "Empyreum W16 P20", [])], Now);
        CachedListing[] ads =
        [
            cache.SeenAd(ListingSource.InGamePartyFinder, "c", "Harvest Ball at the Tavern | Empyreum W16 P20", "Siren", Now),
            cache.SeenAd(ListingSource.InGamePartyFinder, "a", "Gala at the Tavern | Empyreum W16 P20", "Siren", Now),
            cache.SeenAd(ListingSource.InGamePartyFinder, "b", "Gala | Empyreum W16 P20", "Siren", Now),
        ];
        Assert.Equal(["Harvest Ball", "The Tavern", "Gala"], ads.Select(a => a.Title));

        AssertNoAllocation(() =>
        {
            var read = 0;
            for (var frame = 0; frame < Frames; frame++)
                read += ads[frame % ads.Length].Title.Length;
            return read;
        });
    }

    // The region chip's label and whether it is lit, and whether the list must be worked out or warmed
    [Fact]
    public void RegionFilterDoesNotAllocatePerFrame()
    {
        var home = TestGazetteer.Instance.TravelRegion("Siren");
        var regions = new RegionFilter(TestGazetteer.Instance, () => home);
        regions.Pick(TestGazetteer.Instance.TravelRegion("Moogle")!);
        AssertNoAllocation(() => regions.CurrentLabel.Length + (regions.Changed ? 1 : 0) + (ReferenceEquals(regions.Current, home) ? 1 : 0));
    }

    // A Settings help text, drawn on each frame its icon is hovered
    [Fact]
    public void HelpTextDoesNotAllocatePerFrame()
    {
        var help = new Utf8Text(new string('a', 2000));
        AssertNoAllocation(() => help.Span.Length);
    }

    // The selected listing's About, measured and drawn on each frame; the same text as another string too
    [Fact]
    public void ListingTextDoesNotAllocatePerFrame()
    {
        var about = new string('a', 2000);
        var sameAbout = new string(about.AsSpan());
        var slot = new Utf8Slot();
        AssertNoAllocation(() => slot.Of(about).Length + slot.Of(sameAbout).Length);
    }

    // Each row drawn without an icon picks its pictogram
    [Fact]
    public void IconInterestDoesNotAllocatePerFrame()
    {
        Tagging[] taggings =
        [
            new(Interests.None, false), new(Interests.Chill, false),
            new(Interests.Bars | Interests.Cafes | Interests.Roleplay, false, Interests.Bars),
        ];
        AssertNoAllocation(() =>
        {
            var found = 0;
            foreach (var tagging in taggings)
                found += (int)Placeholders.IconInterest(tagging);
            return found;
        });
    }

    // Each row drawn colours its status line by whether it is open now
    [Fact]
    public void OccurrenceIsOpenDoesNotAllocatePerFrame()
    {
        // revert-check: not revert-sensitive (IsOpen allocated nothing before this change either; this guards against one being added)
        Occurrence[] openings =
        [
            new(Now.AddHours(-1), Now.AddHours(1)),
            new(Now.AddHours(1), Now.AddHours(2)),
            new(null, null),
            new(Now.AddHours(-2), Now.AddHours(-1)),
        ];

        AssertNoAllocation(() => CountOpen(openings));
    }

    // Each link's tooltip while hovered, and its address when clicked. .NET builds AbsoluteUri on first
    // read, so the first frame that hovers a link allocates; it must say so, or the in-game self-test
    // counts it as a steady frame that allocated (ebd 1df9030e)
    [Fact]
    public void LinkAddressAllocatesOnlyOnAFillItReports()
    {
        _ = WebLinks.Address(new Uri("https://example.com/warm-up"), out _); // the JIT allocates on the first call
        Uri[] links = [new("https://ffxivvenues.com/"), new("https://creativecommons.org/licenses/by-sa/4.0/"), new("https://Venue.carrd.co/a b#menu")];
        foreach (var link in links)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            var address = WebLinks.Address(link, out var filled);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.True(allocated == 0 || filled, $"the first read of {link} allocated {allocated} bytes without saying it filled");
            Assert.Equal(link.AbsoluteUri, address);
        }

        AssertNoAllocation(() => ReadAddresses(links));
    }

    // The address a link's tooltip shows, cut when long: it allocates only on the first hover, which it reports
    [Fact]
    public void ShownLinkAddressAllocatesOnlyOnAFillItReports()
    {
        _ = WebLinks.ShownAddress(new Uri("https://example.com/shown-warm-up"), out _); // the JIT allocates on the first call
        Uri[] links = [new("https://ffxivvenues.com/"), new("https://example.com/r?q=" + new string('q', 2000))];
        foreach (var link in links)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            _ = WebLinks.ShownAddress(link, out var filled);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.True(filled);
            Assert.True(allocated > 0);
        }

        AssertNoAllocation(() => ReadShownAddresses(links));
    }

    private static int ReadShownAddresses(Uri[] links)
    {
        var read = 0;
        for (var frame = 0; frame < Frames; frame++)
        {
            read += WebLinks.ShownAddress(links[frame % links.Length], out var filled).Length;
            Assert.False(filled);
        }

        return read;
    }

    private static int ReadAddresses(Uri[] links)
    {
        var read = 0;
        for (var frame = 0; frame < Frames; frame++)
        {
            read += WebLinks.Address(links[frame % links.Length], out var filled).Length;
            Assert.False(filled);
        }

        return read;
    }

    private static MarkEntry Entry(AddressKey[] at, params CachedListing[] members) => new(members, at, "Tavern", "Siren, Empyreum, W16, P20", []);

    private static int DrawMarks(MarkEntry[] entries, PlaceMark?[] places)
    {
        var shown = 0;
        for (var frame = 0; frame < Frames; frame++)
        {
            var i = frame % entries.Length;
            var mark = Marks[frame % Marks.Length];
            if (EntryMarks.Has(entries[i], places[i], mark))
                shown++;
            if (EntryMarks.Target(entries[i], mark) != MarkTarget.Listings)
                shown++;
        }

        return shown;
    }

    private static int CountOpen(Occurrence[] openings)
    {
        var open = 0;
        for (var frame = 0; frame < Frames; frame++)
        {
            if (openings[frame % openings.Length].IsOpen(Now))
                open++;
        }

        return open;
    }

    private static void AssertNoAllocation(Func<int> runFrames)
    {
        for (var i = 0; i < WarmUpRuns; i++)
        {
            runFrames();
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        var result = runFrames();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(result > 0, "the measured frames should reach the code under test");
        Assert.Equal(0, allocated);
    }
}
