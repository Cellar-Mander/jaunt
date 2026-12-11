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
    /// (<see cref="Schedules.ListedUntil"/>, the first on a tie), if it is still listed and not on a world of
    /// another data centre than <paramref name="currentDataCentre"/>, whose ads the game doesn't show.
    /// Null otherwise, or when none is such an ad with a numeric ID. An unknown world counts as any data centre.
    /// </summary>
    /// <param name="currentDataCentre">The data centre the character is on, or null when unknown, which counts as any.</param>
    public static ulong? Openable(
        IEnumerable<CachedListing> listings, DateTimeOffset now, int cooldownMinutes, Gazetteer gazetteer, string? currentDataCentre)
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

        var dataCentre = gazetteer.FindWorld(best.ListedOn?.Trim())?.DataCenter;
        var elsewhere = dataCentre is not null && currentDataCentre is not null
            && !string.Equals(dataCentre, currentDataCentre.Trim(), StringComparison.OrdinalIgnoreCase);
        return elsewhere ? null : bestId;
    }

    /// <summary>
    /// The Party Finder ads, from the game or xivpf, that a newer ad from the same poster has replaced: a
    /// character recruits one party at a time, so their ad first seen latest (<see cref="CachedListing.FirstSeen"/>)
    /// is the one up, and an older ad still counting as listed is a re-post's leftover with stale times or text.
    /// The game's and xivpf's copies of one ad share its ID, so neither replaces the other. Ads without a
    /// poster are never replaced; ads first seen at the same moment replace neither.
    /// </summary>
    public static HashSet<CachedListing> Replaced(IEnumerable<CachedListing> listings)
    {
        var ads = new List<(CachedListing Ad, string Poster, DateTimeOffset At)>();
        var newest = new Dictionary<string, (string Id, DateTimeOffset At)>(StringComparer.Ordinal);
        foreach (var listing in listings)
        {
            if (listing.Source is not (ListingSource.InGamePartyFinder or ListingSource.Xivpf)
                || listing.Poster is not { } poster || listing.FirstSeen is not { } at)
                continue;
            ads.Add((listing, poster, at));
            if (!newest.TryGetValue(poster, out var best) || at > best.At)
                newest[poster] = (listing.Id, at);
        }

        var replaced = new HashSet<CachedListing>(ReferenceEqualityComparer.Instance);
        foreach (var (ad, poster, at) in ads)
        {
            var best = newest[poster];
            if (at < best.At && !string.Equals(ad.Id, best.Id, StringComparison.Ordinal))
                replaced.Add(ad);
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
