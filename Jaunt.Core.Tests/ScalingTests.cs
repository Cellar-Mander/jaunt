using System.Collections;
using Jaunt.Core.Browser;
using Jaunt.Core.Listings;
using Jaunt.Core.Text;

namespace Jaunt.Core.Tests;

/// <summary>
/// The work of finding duplicates, filtering and loading the cache grows in line with the listings,
/// as "Limits" in <c>docs/design.md</c> says. Each test counts the work for n and 2n listings as
/// elements read or bytes allocated, never time, so a busy machine can't change the answer. Each says
/// what its count can't see.
/// </summary>
public class ScalingTests
{
    // A cache of every region held about 1,100 listings, with at most 11 of those listed at one address
    private const int Listings = 500;
    private const int AtOneAddress = 12;

    private static readonly DateTimeOffset Now = new(2026, 11, 14, 20, 0, 0, TimeSpan.Zero);
    private static readonly string Poster = Blacklist.KeyOf("Sample Player", "Siren")!;

    public enum Spread
    {
        AnAddressEach,
        ADozenAtEachAddress,
        ADozenInEachWardHalfNamingNoPlot,
        AllAtOneAddress,
        AllInOneWardHalfNamingNoPlot,
        OneTextAtAnAddressEach,
        OneTextWithNoAddress,
        NothingToMatchOn,
    }

    public static TheoryData<Spread, bool> Spreads => Every(Enum.GetValues<Spread>(), [true, false]);

    // Counts reads of the candidates and of their openings, so comparing each with every other shows,
    // at one address or in one ward as well as across them.
    // Not seen: passes over Merge's own indexes (a long chain of parents, a list searched for each
    // entry), comparing texts, and sorting a merged entry's openings
    [Theory]
    [MemberData(nameof(Spreads))]
    public void FindingDuplicatesGrowsInLineWithTheListings(Spread spread, bool overlapping)
    {
        // revert-check: not revert-sensitive (guards unchanged code against growing faster; planted faults check it instead)
        AssertGrowsInLine(count =>
        {
            var reads = new Reads();
            var candidates = Enumerable.Range(0, count).Select(i => Candidate(i, spread, overlapping, reads));

            var merged = Duplicates.Merge(new Counted<MergeCandidate<int>>(candidates, reads), Now);

            Assert.Equal(count, merged.Sum(m => m.Members.Count));
            return reads.Count;
        });
    }

    private static MergeCandidate<int> Candidate(int i, Spread spread, bool overlapping, Reads reads)
    {
        AddressKey? address = spread switch
        {
            Spread.AnAddressEach or Spread.OneTextAtAnAddressEach => new("SIREN", District.Mist, i, 1, null, false),
            Spread.ADozenAtEachAddress => new("SIREN", District.Mist, i / AtOneAddress, 1, null, false),
            Spread.ADozenInEachWardHalfNamingNoPlot => new("SIREN", District.Mist, i / AtOneAddress, i % 2 == 0 ? null : i % AtOneAddress, null, false),
            Spread.AllAtOneAddress => new("SIREN", District.Mist, 1, 1, null, false),
            // Paired with the next plot's listing by their openings, below, so each ward-only listing joins one
            Spread.AllInOneWardHalfNamingNoPlot => new("SIREN", District.Mist, 1, i % 2 == 0 ? null : (i % 60) + 1, null, false),
            _ => null,
        };
        var text = spread is Spread.OneTextAtAnAddressEach or Spread.OneTextWithNoAddress ? "Tavern night" : $"Tavern night {i}";
        // A recurring listing's current opening and the next
        var start = overlapping ? Now : Now.AddHours(2 * (spread == Spread.AllInOneWardHalfNamingNoPlot ? i / 2 : i));
        Occurrence[] openings = [new(start, start.AddHours(1)), new(start.AddDays(700), start.AddDays(700).AddHours(1))];
        return new(i, address, new ListingSchedule(false, false, openings), new Counted<Occurrence>(openings, reads), text);
    }

    // Counts comparisons of links as well as reads, so looking for each link in a list of those kept shows.
    // Not seen: comparisons with ==, which a Uri can't count
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AMergedEntrysLinksGrowInLineWithItsListings(bool shared)
    {
        // revert-check: not revert-sensitive (guards unchanged code against growing faster; planted faults check it instead)
        AssertGrowsInLine(count =>
        {
            var reads = new Reads();
            var links = Enumerable.Range(0, count).Select(i =>
                new Counted<WebLink>([new WebLink("link", new CountedUri(shared ? "https://example.com/" : $"https://example.com/{i}", reads))], reads));

            Assert.Equal(shared ? 1 : count, Duplicates.Links(new Counted<IReadOnlyList<WebLink>>(links, reads)).Count);
            return reads.Count;
        });
    }

    public enum Ads
    {
        AnAddressEach,
        OneAdPostedAgain,
        OneAddressWithATitleEach,
    }

    public static TheoryData<Ads, string> Searches => Every(Enum.GetValues<Ads>(), ["", "tavern -quiet", "nowhere"]);

    // Counts reads of each entry's listings, openings and search texts, so filtering every entry again
    // for each one shows. Not seen: passes that read only an entry's title or the list being built, and
    // sorting the entries of a day, which takes n log n comparisons
    [Theory]
    [MemberData(nameof(Searches))]
    public void FilteringGrowsInLineWithTheListings(Ads ads, string search)
    {
        // revert-check: not revert-sensitive (guards unchanged code against growing faster; planted faults check it instead)
        AssertGrowsInLine(count =>
        {
            var configuration = new TestConfiguration { Filters = new BrowserFilters { SfwOnly = false } };
            var list = Refreshed(CacheOf(ads, count), configuration);
            var reads = new Reads();
            foreach (var row in list.Groups.SelectMany(g => g.Entries).Select(e => e.Item).Distinct().ToList())
                CountReads(row, reads);

            configuration.Filters.Search = search;
            list.ApplyFilters(Now);

            Assert.Equal(ads == Ads.AnAddressEach ? count : 1, list.UnfilteredCount);
            Assert.Equal(search == "nowhere" ? 0 : list.UnfilteredCount, list.ListingCount);
            return reads.Count;
        });
    }

    private static ListingCache CacheOf(Ads ads, int count)
    {
        var cache = new ListingCache();
        for (var i = 0; i < count; i++)
        {
            var (ward, plot) = ads == Ads.AnAddressEach ? ((i / 60) + 1, (i % 60) + 1) : (16, 20);
            var title = ads == Ads.OneAdPostedAgain ? "Tavern" : $"Tavern {(char)('A' + (i / 26 / 26))}{(char)('A' + (i / 26 % 26))}{(char)('A' + (i % 26))}";
            cache.SeenAd(ListingSource.InGamePartyFinder, $"{i}", $"{title} | Siren Empyreum W{ward} P{plot}", "Siren", Now.AddMinutes(-5), poster: Poster);
        }

        return cache;
    }

    private static BrowserList Refreshed(ListingCache cache, TestConfiguration configuration)
    {
        var region = TestGazetteer.Instance.TravelRegion("Siren");
        var players = new HashSet<string>();
        var list = new BrowserList(
            cache, TestGazetteer.Instance, TestGamePlaces.Create(), configuration, new RegionFilter(TestGazetteer.Instance, () => region),
            () => players, () => { }, () => { }, text => text, _ => { }, TimeZoneInfo.Utc);
        list.Refresh(Now);
        return list;
    }

    /// <summary>Counts reads of the lists in an entry the browser list holds, which only it can make, so they are swapped in place.</summary>
    private static void CountReads(BrowserRow row, Reads reads)
    {
        Set(nameof(BrowserRow.Members), new Counted<BrowserRow>(row.Members, reads));
        Set(nameof(BrowserRow.Listed), new Counted<Occurrence>(row.Listed, reads));
        Set(nameof(BrowserRow.SearchFields), new Counted<string>(row.SearchFields, reads));
        Set(nameof(BrowserRow.Marks), row.Marks with { Members = new Counted<CachedListing>(row.Marks.Members, reads) });

        void Set(string property, object value) => typeof(BrowserRow).GetProperty(property)!.SetValue(row, value);
    }

    public static TheoryData<ListingSource, bool> Files => Every(Enum.GetValues<ListingSource>(), [true, false]);

    // Counts bytes allocated, and listings recorded or marked (Changes). Reading a listing allocates it,
    // so a pass that copies, parses or records the listings again for each one shows. Not seen: a scan
    // of the cached listings for each one that allocates nothing per listing scanned, such as
    // Listings.Any(l => l.Id == id), as nothing a test can pass in is called for a listing scanned
    [Theory]
    [MemberData(nameof(Files))]
    public void LoadingGrowsInLineWithTheListings(ListingSource source, bool marked)
    {
        // revert-check: not revert-sensitive (guards unchanged code against growing faster; planted faults check it instead)
        // More than the other tests, as copying a listing's reference is little beside reading the listing
        const int count = 2 * Listings;
        Load(source, marked, count); // first-call setup out of the way

        var once = Load(source, marked, count);
        var twice = Load(source, marked, 2 * count);

        AssertInLine(count, once.Changes, twice.Changes);
        AssertInLine(count, once.Bytes, twice.Bytes);
    }

    private static (long Bytes, long Changes) Load(ListingSource source, bool marked, int count)
    {
        var files = SavedFiles.All(CacheOf(source, marked, count));
        // The least of a few runs, as one now and then also allocates a buffer that is usually reused
        var least = long.MaxValue;
        var changes = 0;
        for (var run = 0; run < 3; run++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            var cache = SavedFiles.Load(files);
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
            changes = cache.Changes;
            Assert.True(cache.Count >= count, $"loaded {cache.Count} of {count}");
        }

        return (least, changes);
    }

    // Every listing on one world, with one text, location, link and poster
    private static ListingCache CacheOf(ListingSource source, bool marked, int count)
    {
        const string Ad = "Tavern night | Siren Empyreum W16 P20";
        var cache = new ListingCache();
        for (var i = 0; i < count; i++)
        {
            var id = $"{i}";
            switch (source)
            {
                case ListingSource.FfxivVenues:
                    FfxivVenues.Record(cache, [new(id, "Tavern", new(new("Siren", "Empyreum", 16, 20, 0, 0, false), "https://example.com/", null, []))], Now);
                    break;
                case ListingSource.Partake:
                    Partake.Record(cache, [new(id, "Tavern night", Now.AddHours(1), Now.AddHours(4), "Siren", "Aether", "Empyreum W16 P20", ["https://example.com/"])], Now);
                    break;
                case ListingSource.RpEventCalendar:
                    RpEventCalendar.Record(cache, [new(id, "Tavern night", "Siren", "Empyreum W16 P20", null, ["https://example.com/"], [new(Now, Now.AddHours(2))], false, null)], Now);
                    break;
                case ListingSource.Xivpf:
                    // The game sent each too, so loading one also looks for the other
                    cache.SeenAd(ListingSource.InGamePartyFinder, id, Ad, "Siren", Now.AddHours(-1), poster: Poster);
                    cache.SeenAd(source, id, Ad, "Siren", Now, poster: Poster);
                    break;
                default:
                    cache.SeenAd(source, id, Ad, "Siren", Now, poster: Poster);
                    break;
            }

            if (!marked)
                continue;
            cache.Find(source, id)!.Favourite = true;
            var place = cache.Place(new AddressKey("SIREN", i < 1800 ? District.Mist : District.Empyreum, (i / 60 % 30) + 1, (i % 60) + 1, null, false));
            place.Favourite = true;
            place.Websites.Add("example.com");
        }

        return cache;
    }

    /// <summary>
    /// Twice the listings take at most 2.5 times the work. That is a little over the 2.2 times of a pass
    /// that sorts them (n log n), which is allowed, and well under the 4 times of one that is quadratic.
    /// </summary>
    private static void AssertInLine(int count, long once, long twice)
    {
        Assert.True(once >= count, $"the work counted should reach every listing, but was {once}");
        Assert.True(twice * 2 <= once * 5, $"{once} for {count} listings, {twice} for twice as many");
    }

    private static void AssertGrowsInLine(Func<int, long> work) => AssertInLine(Listings, work(Listings), work(2 * Listings));

    private static TheoryData<TFirst, TSecond> Every<TFirst, TSecond>(TFirst[] firsts, TSecond[] seconds)
    {
        var data = new TheoryData<TFirst, TSecond>();
        foreach (var first in firsts)
        {
            foreach (var second in seconds)
                data.Add(first, second);
        }

        return data;
    }

    private sealed class TestConfiguration : ConfigurationBase;

    private sealed class Reads
    {
        public long Count { get; set; }
    }

    /// <summary>A list that counts each element read from it.</summary>
    private sealed class Counted<T>(IEnumerable<T> items, Reads reads) : IReadOnlyList<T>
    {
        private readonly T[] items = [.. items];

        public int Count => items.Length;

        public T this[int index]
        {
            get
            {
                reads.Count++;
                return items[index];
            }
        }

        public IEnumerator<T> GetEnumerator()
        {
            for (var i = 0; i < items.Length; i++)
                yield return this[i];
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>A link that counts each comparison with another.</summary>
    private sealed class CountedUri(string uri, Reads reads) : Uri(uri), IEquatable<Uri>
    {
        bool IEquatable<Uri>.Equals(Uri? other) => Equals((object?)other);

        public override bool Equals(object? comparand)
        {
            reads.Count++;
            return base.Equals(comparand);
        }

        public override int GetHashCode() => base.GetHashCode();
    }
}
