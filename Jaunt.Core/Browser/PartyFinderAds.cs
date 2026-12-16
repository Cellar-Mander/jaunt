using System.Globalization;
using Jaunt.Core.Listings;
using Jaunt.Core.Text;

namespace Jaunt.Core.Browser;

public static class PartyFinderAds
{
    /// <summary>
    /// The ID an in-game or xivpf Party Finder ad is cached under: its listing ID and its region
    /// ("40604@2"), as each region numbers its listings on its own, so two ads can be up with one ID.
    /// </summary>
    /// <param name="id">The listing ID, which the game and xivpf share.</param>
    public static string KeyOf(string id, TravelRegion region) => $"{id}@{region.Region}";

    /// <summary>
    /// The listing ID, which the game and xivpf share, of the in-game or xivpf Party Finder ad among an
    /// entry's listings that the game's Party Finder can open: the one listed longest
    /// (<see cref="Schedules.ListedUntil"/>, the first on a tie), if it is still listed and not on a world
    /// outside <paramref name="current"/>, whose ads the game doesn't show and whose IDs may be another ad's there.
    /// Null otherwise, or when none is such an ad with a numeric ID. An unknown world counts as in any region.
    /// </summary>
    /// <param name="current">The region the character is in, every data centre of which the game's Party Finder shows, or null when unknown, which counts as any.</param>
    public static ulong? Openable(
        IEnumerable<CachedListing> listings, DateTimeOffset now, int cooldownMinutes, Gazetteer gazetteer, TravelRegion? current)
    {
        CachedListing? best = null;
        ulong bestId = 0;
        var bestUntil = DateTimeOffset.MinValue;
        foreach (var listing in listings)
        {
            var id = IdOf(listing);
            if (id is null)
                continue;
            var until = Schedules.ListedUntil(listing.Source, listing.LastSeen, cooldownMinutes);
            if (best is null || until > bestUntil)
            {
                best = listing;
                bestId = id.Value;
                bestUntil = until;
            }
        }

        if (best is null || now >= bestUntil)
            return null;

        var region = gazetteer.TravelRegion(best.ListedOn);
        var elsewhere = region is not null && current is not null && !ReferenceEquals(region, current);
        return elsewhere ? null : bestId;
    }

    /// <summary>
    /// The Party Finder ads, from the game or xivpf, that a re-post has replaced: the same poster's next ad
    /// (by <see cref="CachedListing.FirstSeen"/>) was first seen while this one still counted as listed
    /// (<see cref="Schedules.ListedUntil"/>). A character recruits one party at a time, so the older ad is
    /// gone, and would otherwise lend the entry stale times or text. An ad that had lapsed before its poster's
    /// next one keeps the openings it announced. The game's and xivpf's copies of one ad share its ID, so
    /// neither replaces the other. Ads without a poster are never replaced; ads first seen at the same
    /// moment replace neither.
    /// </summary>
    /// <param name="cooldownMinutes">The refresh cooldown, which sets how long an ad counts as listed.</param>
    public static HashSet<CachedListing> Replaced(IEnumerable<CachedListing> listings, int cooldownMinutes)
    {
        var byPoster = new Dictionary<string, List<(CachedListing Ad, DateTimeOffset At)>>(StringComparer.Ordinal);
        foreach (var listing in listings)
        {
            // No pattern variables here: Stryker's mutants of a condition binding one leave it unassigned, and it then mutates nothing in the method
            var poster = listing.Poster;
            var at = listing.FirstSeen;
            if (listing.Source is not (ListingSource.InGamePartyFinder or ListingSource.Xivpf) || poster is null || at is null)
                continue;
            if (!byPoster.TryGetValue(poster, out var ads))
                byPoster[poster] = ads = [];
            ads.Add((listing, at.Value));
        }

        var replaced = new HashSet<CachedListing>(ReferenceEqualityComparer.Instance);
        foreach (var ads in byPoster.Values)
        {
            ads.Sort((a, b) => a.At.CompareTo(b.At));
            for (var i = 0; i < ads.Count; i++)
            {
                var (ad, at) = ads[i];
                // The poster's next ad: the first one after it, under another ID
                var next = ads.FindIndex(i + 1, n => n.At > at && !string.Equals(n.Ad.Id, ad.Id, StringComparison.Ordinal));
                if (next == -1)
                    continue;
                if (ads[next].At < Schedules.ListedUntil(ad.Source, ad.LastSeen, cooldownMinutes))
                    replaced.Add(ad);
            }
        }

        return replaced;
    }

    /// <summary>A Party Finder ad's listing ID; null for other sources, or an ID that isn't a number. One cached before <see cref="KeyOf"/> has no region.</summary>
    private static ulong? IdOf(CachedListing listing)
    {
        if (listing.Source is not (ListingSource.InGamePartyFinder or ListingSource.Xivpf))
            return null;
        return ulong.TryParse(listing.Id.Split('@')[0], NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;
    }
}
