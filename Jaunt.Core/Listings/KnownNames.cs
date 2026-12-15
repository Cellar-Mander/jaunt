using System.Globalization;
using System.Text;
using Jaunt.Core.Browser;
using Jaunt.Core.Text;

namespace Jaunt.Core.Listings;

/// <summary>
/// The names organisers gave the cached events (Partake, the FFXIV RP Event Calendar) and venues (FFXIV
/// Venues), by address, to title an ad at the address whose text has the name in it. The rules are in
/// <c>docs/design.md</c> under "Listing browser", "Known names".
/// </summary>
/// <remarks>Never changes once made, so any thread can read it; the cache makes another when its venues or events change.</remarks>
internal sealed class KnownNames
{
    /// <summary>How long before an event starts an ad can be about it: one that says "SATURDAY" means the next.</summary>
    public static readonly TimeSpan Ahead = TimeSpan.FromDays(7);

    // Words that tell no event from another, as Words gives them: "Grand Opening", "SPA DAY", "18+ RP Night at the"
    private static readonly HashSet<string> Generic = new(StringComparer.Ordinal)
    {
        // What any event is, and when
        "event", "events", "party", "night", "nights", "day", "evening", "weekly", "monthly", "live", "music", "dj", "djs", "stage", "test", "testing",
        "open", "opening", "reopening", "grand", "soft", "now", "tonight", "today", "presents",
        "monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday",
        // Ratings and the like
        "rp", "sfw", "nsfw", "lgbt", "lgbtq", "lgbtqia", "mature", "immersive",
        // Kinds of venue
        "bar", "club", "nightclub", "cafe", "tavern", "pub", "inn", "lounge", "bathhouse", "spa", "teahouse", "restaurant", "casino", "venue",
        // Small words
        "the", "a", "an", "and", "at", "of", "with", "to", "by", "in", "on", "for", "our",
    };

    private readonly Dictionary<AddressKey, List<Name>> venues;
    private readonly Dictionary<AddressKey, List<Name>> events;
    // What was read from each event, so naming them again after a fetch parses only those that changed
    private readonly Dictionary<(ListingSource, string), EventText> eventTexts;

    private KnownNames(Dictionary<AddressKey, List<Name>> venues, Dictionary<AddressKey, List<Name>> events, Dictionary<(ListingSource, string), EventText> eventTexts)
    {
        this.venues = venues;
        this.events = events;
        this.eventTexts = eventTexts;
    }

    public static KnownNames Empty { get; } = new([], [], []);

    /// <summary>These names with the venues' named again.</summary>
    /// <param name="listings">The cached FFXIV Venues listings.</param>
    /// <param name="failed">Told why a venue couldn't be read, which is then left out.</param>
    public KnownNames WithVenues(IEnumerable<CachedListing> listings, AddressParser parser, Action<Exception>? failed) =>
        new(ByAddress(listings, listing => Venue(listing, parser.Gazetteer), failed), events, eventTexts);

    /// <summary>These names with the events' named again.</summary>
    /// <param name="listings">The cached Partake and FFXIV RP Event Calendar listings. Of two with one name, the first gives the title.</param>
    /// <param name="failed">Told why an event couldn't be read, which is then left out.</param>
    public KnownNames WithEvents(IEnumerable<CachedListing> listings, AddressParser parser, Action<Exception>? failed)
    {
        var texts = new Dictionary<(ListingSource, string), EventText>();
        return new(venues, ByAddress(listings, Event, failed), texts);

        (Name Name, IReadOnlyList<AddressKey> At)? Event(CachedListing listing)
        {
            var key = (listing.Source, listing.Id);
            if (!eventTexts.TryGetValue(key, out var text) || !text.Reads(listing))
                text = EventText.Of(listing, parser);
            texts.Add(key, text);
            return (new Name(listing.ShownTitle, text.Words, Openings(listing)), text.At);
        }
    }

    private static IReadOnlyList<ListingOpening> Openings(CachedListing listing) =>
        listing.Source != ListingSource.Partake ? listing.Openings
        : listing.StartsAt is { } start && listing.EndsAt is { } end ? [new ListingOpening(start, end)] : [];

    private static Dictionary<AddressKey, List<Name>> ByAddress(
        IEnumerable<CachedListing> listings, Func<CachedListing, (Name Name, IReadOnlyList<AddressKey> At)?> read, Action<Exception>? failed)
    {
        var names = new Dictionary<AddressKey, List<Name>>();
        foreach (var listing in listings)
        {
            try
            {
                if (read(listing) is not var (name, at))
                    continue;
                foreach (var key in at)
                {
                    if (!names.TryGetValue(key, out var there))
                        names.Add(key, there = []);
                    there.Add(name);
                }
            }
            catch (Exception e)
            {
                failed?.Invoke(e);
            }
        }

        return names;
    }

    private static (Name Name, IReadOnlyList<AddressKey> At)? Venue(CachedListing listing, Gazetteer gazetteer) =>
        FfxivVenues.Address(listing.Venue?.Location, gazetteer) is { } address && NameWords(listing.ShownTitle) is { Length: > 0 } words
            ? (new Name(listing.ShownTitle, words, []), Keys([address]))
            : null;

    private static IReadOnlyList<AddressKey> Keys(IEnumerable<HousingAddress> addresses) =>
        [.. addresses.Select(AddressKey.Of).OfType<AddressKey>().Where(k => !k.WardOnly).Distinct()];

    /// <summary>The words of an event's name and its addresses, with the fields they were read from.</summary>
    /// <param name="At">Empty when it gives no plot or apartment, or its name can't tell it from another event.</param>
    private sealed record EventText(string Title, string? Location, string? ListedOn, string Words, IReadOnlyList<AddressKey> At)
    {
        public bool Reads(CachedListing listing) =>
            string.Equals(Title, listing.Title, StringComparison.Ordinal) && string.Equals(Location, listing.Location, StringComparison.Ordinal)
            && string.Equals(ListedOn, listing.ListedOn, StringComparison.Ordinal);

        public static EventText Of(CachedListing listing, AddressParser parser)
        {
            // The name whole, as the one shown may be cut, even inside a word
            var words = NameWords(RpEventCalendar.WithoutRatingTag(listing.Title).Name);
            // "Grand Opening" or "Party Night" tells no event from another. A name of symbols alone has no words at all
            IEnumerable<HousingAddress> at = words.Split(' ').All(w => w.Length == 0 || IsGeneric(w)) ? []
                : listing.Source == ListingSource.Partake ? PartakeAddresses()
                : RpEventCalendar.Show(listing, parser).Address is { } address ? [address] : [];
            return new EventText(listing.Title, listing.Location, listing.ListedOn, words, Keys(at));

            IReadOnlyList<HousingAddress> PartakeAddresses()
            {
                var shown = Partake.Show(listing, parser.Gazetteer);
                return Partake.Addresses(shown.Location, shown.World, parser);
            }
        }
    }

    /// <summary>
    /// The name as shown of the event or else the venue at the ad's address that its text names, or null
    /// when it names none. An event whose name says no more than a venue's there gives way to the
    /// venue's name; and of several different names of one kind, none is taken.
    /// </summary>
    /// <param name="place">The address the ad is listed at, its first.</param>
    /// <param name="text">The ad's normalised text, all of it.</param>
    /// <param name="first">When the ad was put up, which an event must end after.</param>
    /// <param name="last">
    /// When the ad was last seen, which an event must start within <see cref="Ahead"/> of and have ended
    /// less than <see cref="Schedules.AdLifetime"/> before: an ad reposted nightly can count as up since its first night.
    /// </param>
    public string? Find(AddressKey place, string text, DateTimeOffset first, DateTimeOffset last)
    {
        var hasVenues = venues.TryGetValue(place, out var venuesHere);
        // Most ads are at no known address, so their text needn't be read
        if (!events.TryGetValue(place, out var eventsHere) && !hasVenues)
            return null;

        var words = Words(text);
        // The one event with a name of its own, the one named as a venue there, and the venue
        var own = default(Found);
        var asVenue = default(Found);
        var venue = default(Found);
        foreach (var name in eventsHere ?? [])
        {
            if (!name.On(first, last) || !Holds(words, name.Words))
                continue;
            if (hasVenues && venuesHere!.Exists(v => SaysNoMore(name.Words, v.Words)))
                asVenue.Add(name);
            else
                own.Add(name);
        }

        foreach (var name in venuesHere ?? [])
        {
            if (Holds(words, name.Words))
                venue.Add(name);
        }

        return own.Title ?? venue.Title ?? asVenue.Title;
    }

    /// <summary>
    /// The title as shown of the one event whose name says more than the venues', or null when none does
    /// or events with different names do.
    /// </summary>
    /// <param name="events">Partake and FFXIV RP Event Calendar listings at the venues' address, in the order their titles rank.</param>
    public static string? EventTitle(IEnumerable<CachedListing> events, IReadOnlyList<CachedListing> venues)
    {
        var found = default(Found);
        foreach (var listing in events)
        {
            var words = NameWords(RpEventCalendar.WithoutRatingTag(listing.Title).Name);
            if (!venues.Any(v => SaysNoMore(words, NameWords(v.ShownTitle))))
                found.Add(new Name(listing.ShownTitle, words, []));
        }

        return found.Title;
    }

    /// <summary>Whether every word of an event's name is one of the venue's or generic, as "The Umbral Lounge" at "Umbral".</summary>
    private static bool SaysNoMore(string name, string venue)
    {
        var venueWords = venue.Split(' ');
        return name.Split(' ').All(w => venueWords.Contains(w, StringComparer.Ordinal) || IsGeneric(w));
    }

    private static bool IsGeneric(string word) =>
        Generic.Contains(word) || word.Length <= 2 && word.All(char.IsAsciiDigit);

    /// <param name="Title">The name as the listing shows it.</param>
    /// <param name="Words">The name whole, as <see cref="NameWords"/> gives it.</param>
    /// <param name="Openings">When an event is on; empty for a venue.</param>
    private sealed record Name(string Title, string Words, IReadOnlyList<ListingOpening> Openings)
    {
        public bool On(DateTimeOffset first, DateTimeOffset last) =>
            Openings.Any(o => o.End > first && o.End > last - Schedules.AdLifetime && o.Start <= last + Ahead);
    }

    /// <summary>The one name found, until another with different words is.</summary>
    private struct Found
    {
        private Name? name;
        private bool several;

        public readonly string? Title => several ? null : name?.Title;

        public void Add(Name found)
        {
            several |= name is not null && !string.Equals(name.Words, found.Words, StringComparison.Ordinal);
            name ??= found;
        }
    }

    /// <summary>The name's <see cref="Words"/>, without a leading "the".</summary>
    private static string NameWords(string name)
    {
        var words = Words(name);
        return words.StartsWith("the ", StringComparison.Ordinal) ? words[4..] : words;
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

    // Stryker disable once Equality : which side U+0250, a phonetic letter no name ends in, falls doesn't matter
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
