using System.Globalization;
using System.Text;
using Jaunt.Core.Browser;
using Jaunt.Core.Text;

namespace Jaunt.Core.Listings;

/// <summary>
/// The names of the cached FFXIV Venues venues by address, to title an ad at a venue's address whose
/// text has the venue's name in it. The rules are in <c>docs/design.md</c> under "Listing browser",
/// "Known venue names".
/// </summary>
/// <remarks>Never changes once made, so any thread can read it; the cache makes another when its venues change.</remarks>
internal sealed class VenueNames
{
    private readonly Dictionary<AddressKey, List<(string Title, string Words)>> venues = [];

    private VenueNames()
    {
    }

    /// <summary>Names the venues by address, or null when none has both a name and a plot or apartment.</summary>
    /// <param name="listings">The cached FFXIV Venues listings.</param>
    /// <param name="failed">Told why a venue couldn't be read, which is then left out.</param>
    public static VenueNames? Of(IEnumerable<CachedListing> listings, Gazetteer gazetteer, Action<Exception>? failed)
    {
        var names = new VenueNames();
        foreach (var listing in listings)
        {
            try
            {
                names.Add(listing, gazetteer);
            }
            catch (Exception e)
            {
                failed?.Invoke(e);
            }
        }

        return names.venues.Count > 0 ? names : null;
    }

    private void Add(CachedListing listing, Gazetteer gazetteer)
    {
        if (FfxivVenues.Address(listing.Venue?.Location, gazetteer) is not { } address || AddressKey.Of(address) is not { WardOnly: false } key)
            return;
        var words = Words(listing.ShownTitle);
        if (words.StartsWith("the ", StringComparison.Ordinal))
            words = words[4..];
        // A name of symbols alone has no words to look for
        if (words.Length == 0)
            return;
        if (!venues.TryGetValue(key, out var there))
            venues.Add(key, there = []);
        there.Add((listing.ShownTitle, words));
    }

    /// <summary>
    /// The name as shown (<see cref="FfxivVenues.Title"/>) of the one venue at any of the ad's addresses
    /// that its text names, or null when it names none, or venues with different names.
    /// </summary>
    /// <param name="text">The ad's normalised text, all of it.</param>
    public string? Find(IReadOnlyList<AddressKey> places, string text)
    {
        string? found = null;
        string? words = null;
        foreach (var place in places)
        {
            if (!venues.TryGetValue(place, out var there))
                continue;
            words ??= Words(text);
            foreach (var venue in there)
            {
                if (!Holds(words, venue.Words))
                    continue;
                if (found is not null && !string.Equals(found, venue.Title, StringComparison.Ordinal))
                    return null;
                found = venue.Title;
            }
        }

        return found;
    }

    /// <summary>
    /// Whether the text has the name as whole words. Only a Latin letter or digit on both sides of an
    /// edge makes it inside a word, as Japanese, and Latin run into it ("CafeOffStream内"), has no spaces.
    /// </summary>
    private static bool Holds(string text, string name)
    {
        for (var at = text.IndexOf(name, StringComparison.Ordinal); at >= 0; at = text.IndexOf(name, at + 1, StringComparison.Ordinal))
        {
            var end = at + name.Length;
            if ((at == 0 || !(IsLatinOrDigit(text[at - 1]) && IsLatinOrDigit(name[0])))
                && (end == text.Length || !(IsLatinOrDigit(text[end]) && IsLatinOrDigit(name[^1]))))
                return true;
        }

        return false;
    }

    private static bool IsLatinOrDigit(char c) => char.IsDigit(c) || (char.IsLetter(c) && c < '\u0250');

    /// <summary>
    /// The text's words, to compare names by: NFKC, in lower case without accents, "&amp;" as "and", and one
    /// space for each run of anything but letters and digits between them. Apostrophes are dropped, as ads
    /// write "SIRENS COVE" for "Siren's Cove".
    /// </summary>
    private static string Words(string text)
    {
        var plain = SearchQuery.Fold(text.Normalize(NormalizationForm.FormKC)).ToLower(CultureInfo.InvariantCulture).Replace("&", " and ", StringComparison.Ordinal);
        var words = new StringBuilder(plain.Length);
        foreach (var c in plain)
        {
            if (char.IsLetterOrDigit(c))
                words.Append(c);
            else if (c is not ('\'' or '’') && words.Length > 0 && words[^1] != ' ')
                words.Append(' ');
        }

        return words.ToString().TrimEnd();
    }
}
