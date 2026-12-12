using Jaunt.Core.Listings;
using Jaunt.Core.Text;

namespace Jaunt.Core.Browser;

/// <summary>
/// A housing address as duplicates are matched on: world (case ignored), district, ward, and plot or
/// apartment, or neither for an address that names only the ward. A room inside the house is left out;
/// so is whether a plot is in the subdivision, which its number already says.
/// </summary>
public readonly record struct AddressKey(string World, District District, int Ward, int? Plot, int? Apartment, bool Subdivision)
{
    /// <summary>Names only the ward, not which plot or apartment in it.</summary>
    public bool WardOnly => Plot is null && Apartment is null;

    /// <summary>The ward-only key for the ward this address is in.</summary>
    public AddressKey InWard => new(World, District, Ward, null, null, false);

    // The generated one prints every property, and InWard has an InWard, without end
    public override string ToString() =>
        $"{World} {District} W{Ward}" + (Plot.HasValue ? $" P{Plot.Value}" : "") + (Apartment.HasValue ? $" A{Apartment.Value}{(Subdivision ? " sub" : "")}" : "");

    /// <summary>The key for an address, or null when it lacks a world or a district.</summary>
    public static AddressKey? Of(HousingAddress address)
    {
        if (address.World is null || !address.District.HasValue)
            return null;
        var world = address.World;
        var district = address.District.Value;
        if (address.Plot.HasValue)
            // Stryker disable once Boolean : every plot key has the same Subdivision, so its value never tells two apart
            return new AddressKey(world.ToUpperInvariant(), district, address.Ward, address.Plot.Value, null, false);
        if (address.Apartment.HasValue)
            return new AddressKey(world.ToUpperInvariant(), district, address.Ward, null, address.Apartment.Value, address.Subdivision == true);
        return new AddressKey(world.ToUpperInvariant(), district, address.Ward, null, null, false);
    }
}

/// <summary>One listing as the browser would list it, for <see cref="Duplicates.Merge"/>.</summary>
/// <param name="Item">The listing, as the caller describes it.</param>
/// <param name="Address">Its first address's key; null never merges.</param>
/// <param name="Listed">The openings the browser lists for it (<see cref="Schedules.Listed"/>), earliest first.</param>
/// <param name="AdText">An ad's text, from the game, xivpf or a shout; null for other sources. Blank text never merges.</param>
public sealed record MergeCandidate<T>(T Item, AddressKey? Address, ListingSchedule Schedule, IReadOnlyList<Occurrence> Listed, string? AdText = null);

/// <summary>Listings shown as one entry.</summary>
/// <param name="Members">In the order they were given; one for a listing with no duplicate.</param>
/// <param name="Schedule">
/// 24/7 when any member is; one-off only when every member is. Its occurrences are <see cref="Listed"/>.
/// </param>
/// <param name="Listed">Every member's listed openings, overlapping ones combined, earliest first.</param>
public sealed record MergedListing<T>(IReadOnlyList<T> Members, ListingSchedule Schedule, IReadOnlyList<Occurrence> Listed);

/// <summary>
/// Finds listings that are the same thing listed more than once, in one source or several: the same
/// address (<see cref="AddressKey"/>) with listed openings that overlap, or Party Finder ads with exactly
/// the same text, as a re-post or the xivpf copy of an ad gets a new ID. A name never decides a match
/// (decision <c>25e33e0a</c>). See "Duplicates" under "Listing browser" in <c>docs/design.md</c>.
/// </summary>
public static class Duplicates
{
    /// <summary>
    /// Groups the candidates into entries. Two candidates at one address are one entry when any of
    /// their listed openings overlap, or either is 24/7; the grouping is transitive. A candidate whose
    /// address names only the ward also joins the plot or apartment in that ward it overlaps, when
    /// there is exactly one, as a busy ward can have several venues open at once. Ads with exactly the
    /// same non-blank text are one entry whatever their address or openings. Openings at an address, and
    /// in a ward, are sorted by start rather than compared pairwise, so this takes n log n time however
    /// many share an address.
    /// </summary>
    /// <param name="now">An opening without a start is open now, so it counts as starting now.</param>
    public static IReadOnlyList<MergedListing<T>> Merge<T>(IReadOnlyList<MergeCandidate<T>> candidates, DateTimeOffset now)
    {
        var parent = new int[candidates.Count];
        var places = new Dictionary<AddressKey, Place>();
        var byText = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < candidates.Count; i++)
        {
            parent[i] = i;
            var candidate = candidates[i];
            var text = candidate.AdText;
            if (!string.IsNullOrWhiteSpace(text) && !byText.TryAdd(text, i))
                Union(parent, i, byText[text]);

            if (candidate.Address is not { } key)
                continue;
            var place = places.GetValueOrDefault(key);
            if (place is null)
                places[key] = place = new Place();
            place.Add(i, candidate, now);
        }

        JoinWardOnly(places, parent);
        foreach (var place in places.Values)
            place.JoinOverlapping(parent);

        var members = new Dictionary<int, List<int>>();
        var order = new List<int>();
        for (var i = 0; i < candidates.Count; i++)
        {
            var root = Root(parent, i);
            var group = members.GetValueOrDefault(root);
            if (group is null)
            {
                members[root] = group = [];
                order.Add(root);
            }

            group.Add(i);
        }

        var merged = new List<MergedListing<T>>(order.Count);
        foreach (var root in order)
        {
            var group = members[root];
            if (group.Count == 1)
            {
                var only = candidates[group[0]];
                merged.Add(new MergedListing<T>([only.Item], only.Schedule, only.Listed));
                continue;
            }

            merged.Add(Combine(group.Select(i => candidates[i]).ToList(), now));
        }

        return merged;
    }

    /// <summary>
    /// The zone for an ad's times that state none, from the listings at its address: an FFXIV Venues
    /// venue's own zone, else the zone in which one of the ad's unzoned start times falls exactly on a
    /// listed start there (such as a Partake event's, which comes in UTC with no zone). Null when
    /// neither gives one, so the region default applies.
    /// </summary>
    /// <param name="times">The ad's opening times as written.</param>
    /// <param name="seen">When the ad was last seen.</param>
    /// <param name="venueZone">The zone of an FFXIV Venues venue at the address, or null.</param>
    /// <param name="starts">Starts listed at the address by venues and events, in UTC.</param>
    public static TimeZoneInfo? UnstatedZone(IReadOnlyList<OpeningTime> times, DateTimeOffset seen, TimeZoneInfo? venueZone, IReadOnlyCollection<DateTimeOffset> starts)
    {
        var unzoned = times.Where(Unzoned).ToList();
        if (unzoned.Count == 0)
            return null;
        if (venueZone is not null)
            return venueZone;
        if (starts.Count == 0)
            return null;

        foreach (var zone in OpeningTimeResolver.WritableZones)
        {
            foreach (var time in unzoned)
            {
                var start = OpeningTimeResolver.Resolve(time, seen, zone).Start;
                if (start.HasValue && starts.Contains(start.Value))
                    return zone;
            }
        }

        return null;
    }

    /// <summary>
    /// Whether an ad whose schedule lists nothing at <paramref name="now"/> would list nothing at any
    /// address: none of its start times lacks a zone, so <see cref="UnstatedZone"/> can't move them.
    /// The browser drops such an ad before parsing its addresses.
    /// </summary>
    /// <param name="times">The ad's opening times as written.</param>
    /// <param name="schedule">Its schedule in the region's default zone (<see cref="Schedules.ForAd(IReadOnlyList{OpeningTime}, DateTimeOffset, PartyFinderRegion, bool, DateTimeOffset, TimeZoneInfo?, DateTimeOffset?)"/>).</param>
    public static bool ListsNothingAnywhere(IReadOnlyList<OpeningTime> times, ListingSchedule schedule, DateTimeOffset now) =>
        Schedules.Listed(schedule, now).Count == 0 && !times.Any(Unzoned);

    // A start time an address's zone would read in place of the region default
    private static bool Unzoned(OpeningTime time) => time.Start is not null && OpeningTimeResolver.Written(time.Zone) is null;

    /// <summary>
    /// A merged entry's links: each member's in turn, the same URI once. The FFXIV RP Event Calendar's
    /// forwarder links (<see cref="RpEventCalendar.IsForwarder"/>) are left out when another member gives
    /// a page, as they forward to the venue's page, which would then show again under Location.
    /// </summary>
    /// <param name="byMember">Each member's links, in the order the entry's title ranks them.</param>
    public static IReadOnlyList<WebLink> Links(IEnumerable<IReadOnlyList<WebLink>> byMember)
    {
        var links = new List<WebLink>();
        var seen = new HashSet<Uri>();
        foreach (var link in byMember.SelectMany(l => l))
        {
            if (seen.Add(link.Uri))
                links.Add(link);
        }

        if (links.Exists(l => !RpEventCalendar.IsForwarder(l.Uri) && !WebLinks.IsDiscordInvite(l.Uri)))
            links.RemoveAll(l => RpEventCalendar.IsForwarder(l.Uri));
        return links;
    }

    /// <summary>
    /// Whose title a merged entry shows: FFXIV Venues' name first (decision <c>25e33e0a</c>), then
    /// events', then a Party Finder ad's, then a shout's, which is one long line.
    /// </summary>
    public static int TitleRank(ListingSource source) => source switch
    {
        ListingSource.FfxivVenues => 0,
        ListingSource.Partake => 1,
        ListingSource.RpEventCalendar => 2,
        ListingSource.Shout => 4,
        _ => 3,
    };

    /// <summary>
    /// Whose text a merged entry's About takes first: a shout's, which is usually longer than
    /// a Party Finder ad and about the opening at hand; then other ads' and events'; a venue's standing
    /// description last. Ties go to the one that stops being listed soonest.
    /// </summary>
    public static int AboutRank(ListingSource source) => source switch
    {
        ListingSource.Shout => 0,
        ListingSource.FfxivVenues => 2,
        _ => 1,
    };

    /// <summary>Whose addresses a merged entry shows: an ad's first, as it can name the room, then the structured sources'.</summary>
    public static int AddressRank(ListingSource source) => source switch
    {
        ListingSource.InGamePartyFinder or ListingSource.Xivpf or ListingSource.Shout => 0,
        ListingSource.FfxivVenues => 1,
        ListingSource.RpEventCalendar => 2,
        _ => 3,
    };

    /// <summary>
    /// Joins each ward-only candidate to the one plot or apartment in its ward that it overlaps, if only
    /// one does: to that place's members it overlaps, by adding its openings to the place's before the
    /// place joins those that overlap, or to every member when the candidate or one member is 24/7.
    /// </summary>
    private static void JoinWardOnly(Dictionary<AddressKey, Place> places, int[] parent)
    {
        var wards = new Dictionary<AddressKey, Ward>();
        foreach (var key in places.Keys)
        {
            if (key.WardOnly)
                wards[key] = new Ward();
        }

        foreach (var (key, place) in places)
        {
            if (!key.WardOnly && wards.TryGetValue(key.InWard, out var ward))
                ward.Places.Add(place);
        }

        foreach (var (key, ward) in wards)
        {
            if (ward.Places.Count == 0)
                continue;
            ward.Index();
            var wardOnly = places[key];
            foreach (var member in wardOnly.Members)
            {
                if (ward.OnlyOverlapping(wardOnly, member) is not { } place)
                    continue;
                if (member.AlwaysOpen && !place.JoinedWhole)
                {
                    // Every other 24/7 candidate naming only this ward is joined to this one, so once is enough
                    place.JoinedWhole = true;
                    foreach (var other in place.Members)
                        Union(parent, member.Index, other.Index);
                }
                else if (member.AlwaysOpen || place.AlwaysOpen)
                {
                    // A 24/7 place joins all its members, and a joined whole all of them
                    Union(parent, member.Index, place.Members[0].Index);
                }
                else
                {
                    for (var k = 0; k < member.SpanCount; k++)
                        place.Spans.Add(wardOnly.Spans[member.FirstSpan + k]);
                }
            }
        }
    }

    private static void Union(int[] parent, int i, int j) => parent[Root(parent, i)] = Root(parent, j);

    private static int Root(int[] parent, int i)
    {
        while (parent[i] != i)
        {
            parent[i] = parent[parent[i]];
            i = parent[i];
        }

        return i;
    }

    /// <summary>
    /// An opening as a span of ticks that overlaps another's exactly when <see cref="Overlap(Occurrence, Occurrence, DateTimeOffset)"/>
    /// says the openings do: from its start up to, not including, its end. One with neither is the moment
    /// now, a span of one tick. One that ends before it starts overlaps only a span holding both its end and start.
    /// </summary>
    private static (long From, long To) Ticks(Occurrence occurrence, DateTimeOffset now)
    {
        var from = (occurrence.Start ?? now).UtcTicks;
        var to = occurrence.End ?? occurrence.Start + DayGroups.AssumedLength;
        return (from, to?.UtcTicks ?? from + 1);
    }

    /// <summary>One of a candidate's openings as <see cref="Ticks"/> gives it.</summary>
    private readonly record struct Span(long From, long To, int Owner);

    /// <summary>A candidate at a place: where its openings' spans are in <see cref="Place.Spans"/>.</summary>
    private readonly record struct Member(int Index, bool AlwaysOpen, int FirstSpan, int SpanCount);

    /// <summary>The candidates at one address, and the spans of their openings.</summary>
    private sealed class Place
    {
        public List<Member> Members { get; } = [];

        /// <summary>Its members' spans, then those of ward-only candidates joining it.</summary>
        public List<Span> Spans { get; } = [];

        /// <summary>Whether a member is 24/7, so overlaps every candidate.</summary>
        public bool AlwaysOpen { get; private set; }

        /// <summary>Whether a 24/7 candidate naming only the ward joined every member.</summary>
        public bool JoinedWhole { get; set; }

        public void Add<T>(int index, MergeCandidate<T> candidate, DateTimeOffset now)
        {
            var first = Spans.Count;
            var alwaysOpen = candidate.Schedule.AlwaysOpen;
            AlwaysOpen |= alwaysOpen;
            // A 24/7 candidate overlaps everything, so its openings don't matter
            if (!alwaysOpen)
            {
                foreach (var occurrence in candidate.Listed)
                {
                    var (from, to) = Ticks(occurrence, now);
                    Spans.Add(new Span(from, to, index));
                }
            }

            Members.Add(new Member(index, alwaysOpen, first, Spans.Count - first));
        }

        /// <summary>
        /// Joins the owners of every two spans that overlap, through others. Each span joins the span
        /// starting before its end that reaches furthest, if that reaches past its start, so overlaps it.
        /// Following those joins from any span ends at a span reaching furthest of all starting before its
        /// end, and spans that overlap, through others, lead to the same one: two different ones would
        /// leave a moment that every span starting before it ends by, and every other starts at or after.
        /// </summary>
        public void JoinOverlapping(int[] parent)
        {
            if (AlwaysOpen)
            {
                foreach (var member in Members)
                    Union(parent, member.Index, Members[0].Index);
            }

            Spans.Sort((a, b) => a.From.CompareTo(b.From));
            var (reach, reacher) = Reach(Spans);
            foreach (var span in Spans)
            {
                var before = StartingBefore(Spans, span.To);
                if (before > 0 && reach[before - 1] > span.From)
                    Union(parent, span.Owner, reacher[before - 1]);
            }
        }
    }

    /// <summary>The places in a ward that name a plot or apartment, for the candidates naming only the ward.</summary>
    private sealed class Ward
    {
        private readonly List<Span> spans = [];
        private readonly List<int> alwaysOpen = [];
        private long[] reach = [];
        private int[] reacher = [];
        private long[] nextReach = [];

        public List<Place> Places { get; } = [];

        /// <summary>
        /// Sorts the places' spans by start (each span's owner standing for its place) and notes, for each
        /// first so many, the place reaching furthest, and how far the others reach.
        /// </summary>
        public void Index()
        {
            for (var p = 0; p < Places.Count; p++)
            {
                if (Places[p].AlwaysOpen)
                    alwaysOpen.Add(p);
                spans.AddRange(Places[p].Spans.Select(s => s with { Owner = p }));
            }

            spans.Sort((a, b) => a.From.CompareTo(b.From));
            reach = new long[spans.Count];
            reacher = new int[spans.Count];
            nextReach = new long[spans.Count];
            // The first span sets the place, as any reaches past long.MinValue
            var (furthest, place, next) = (long.MinValue, 0, long.MinValue);
            for (var k = 0; k < spans.Count; k++)
            {
                var span = spans[k];
                // Stryker disable once Equality : on a tie the place reaching furthest and the next reach as far, so either found is the same
                var further = span.To > furthest;
                if (span.Owner == place)
                    furthest = Math.Max(furthest, span.To);
                else if (further)
                    (next, furthest, place) = (furthest, span.To, span.Owner);
                else
                    next = Math.Max(next, span.To);
                (reach[k], reacher[k], nextReach[k]) = (furthest, place, next);
            }
        }

        /// <summary>The one place a ward-only member overlaps, or null when it overlaps none or several.</summary>
        public Place? OnlyOverlapping(Place wardOnly, Member member)
        {
            if (member.AlwaysOpen)
                return Places.Count == 1 ? Places[0] : null;

            var only = -1;
            bool Another(int place)
            {
                if (only >= 0 && place != only)
                    return true;
                only = place;
                return false;
            }

            foreach (var place in alwaysOpen)
            {
                if (Another(place))
                    return null;
            }

            for (var k = 0; k < member.SpanCount; k++)
            {
                var span = wardOnly.Spans[member.FirstSpan + k];
                var before = StartingBefore(spans, span.To);
                if (before == 0)
                    continue;
                // A place other than the furthest reaching past its start makes two
                if (nextReach[before - 1] > span.From || (reach[before - 1] > span.From && Another(reacher[before - 1])))
                    return null;
            }

            return only >= 0 ? Places[only] : null;
        }
    }

    /// <summary>For each first so many spans, the furthest end among them, and whose it is.</summary>
    private static (long[] Reach, int[] Reacher) Reach(List<Span> spans)
    {
        var reach = new long[spans.Count];
        var reacher = new int[spans.Count];
        // The first span sets the owner, as any reaches past long.MinValue
        var (furthest, owner) = (long.MinValue, 0);
        for (var k = 0; k < spans.Count; k++)
        {
            // Stryker disable once Equality : on a tie either span reaches as far, and a prefix always gives the same one
            var further = spans[k].To > furthest;
            if (further)
                (furthest, owner) = (spans[k].To, spans[k].Owner);
            (reach[k], reacher[k]) = (furthest, owner);
        }

        return (reach, reacher);
    }

    /// <summary>How many of the spans, sorted by start, start before the moment.</summary>
    private static int StartingBefore(List<Span> spans, long moment)
    {
        var (low, high) = (0, spans.Count);
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (spans[middle].From < moment)
                low = middle + 1;
            else
                high = middle;
        }

        return low;
    }

    /// <summary>
    /// Whether two openings overlap. One with a start but no end counts as lasting
    /// <see cref="DayGroups.AssumedLength"/>, so an ad that opened at 9pm without a closing time matches
    /// one open now until midnight. One with neither counts as the moment now: inside the other's span,
    /// or the same moment as another with neither.
    /// </summary>
    internal static bool Overlap(Occurrence a, Occurrence b, DateTimeOffset now)
    {
        var aStart = a.Start ?? now;
        var bStart = b.Start ?? now;
        return (a.End ?? a.Start + DayGroups.AssumedLength, b.End ?? b.Start + DayGroups.AssumedLength) switch
        {
            ({ } aEnd, { } bEnd) => aStart < bEnd && bStart < aEnd,
            ({ } aEnd, null) => aStart <= bStart && bStart < aEnd,
            (null, { } bEnd) => bStart <= aStart && aStart < bEnd,
            _ => aStart == bStart,
        };
    }

    private static MergedListing<T> Combine<T>(List<MergeCandidate<T>> group, DateTimeOffset now)
    {
        var items = group.Select(c => c.Item).ToList();
        if (group.Any(c => c.Schedule.AlwaysOpen))
            return new MergedListing<T>(items, ListingSchedule.Always, Schedules.Listed(ListingSchedule.Always, now));

        var all = group.SelectMany(c => c.Listed).OrderBy(o => o.Start ?? now).ToList();
        var listed = new List<Occurrence>(all.Count);
        foreach (var occurrence in all)
        {
            if (listed.Count > 0 && Overlap(listed[^1], occurrence, now))
                listed[^1] = Union(listed[^1], occurrence);
            else
                listed.Add(occurrence);
        }

        var oneOff = group.All(c => c.Schedule.OneOff);
        return new MergedListing<T>(items, new ListingSchedule(false, oneOff, listed), listed);
    }

    /// <summary>Two overlapping openings as one: the earlier start (unknown if either is) and the later end.</summary>
    private static Occurrence Union(Occurrence a, Occurrence b)
    {
        DateTimeOffset? start = a.Start.HasValue && b.Start.HasValue ? Utc(Math.Min(a.Start.Value.UtcTicks, b.Start.Value.UtcTicks)) : null;
        DateTimeOffset? end = (a.End, b.End) switch
        {
            ({ } aEnd, { } bEnd) => Utc(Math.Max(aEnd.UtcTicks, bEnd.UtcTicks)),
            // An opening without an end lies inside the other, so the other's end is the later
            ({ } aEnd, null) => aEnd,
            (null, { } bEnd) => bEnd,
            _ => null,
        };
        return new Occurrence(start, end);
    }

    private static DateTimeOffset Utc(long ticks) => new(ticks, TimeSpan.Zero);
}
