using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Jaunt.Core.Text;

namespace Jaunt.Core.Listings;

/// <summary>
/// Reads the FFXIV RP Event Calendar's events for the next few weeks (<see cref="Url"/>), records
/// their raw fields in the listing cache, and derives what the list shows from those fields
/// (<see cref="Show"/>). The rules are in <c>docs/design.md</c> under "FFXIV RP Event Calendar".
/// </summary>
/// <remarks>
/// The response holds one row per occurrence, about 500 rows and 700 KB, which this groups into one
/// event per calendar ID in a single pass. A row that doesn't have the expected shape is skipped
/// rather than failing the rest. Each row's description and contacts hold Discord handles, so they
/// are never read; the short description, the organiser's own text, is read with any handles in it
/// removed. The cache keeps the name, server, location and rating as the calendar sent them,
/// so a change to how they are read applies to cached events without fetching again.
/// </remarks>
public static class RpEventCalendar
{
    public const string Url = "https://api.ffxiv-rp.org/api/Events/GetWeekTranslatableEvents";

    /// <summary>The calendar's site, credited beside its listings and in Settings.</summary>
    public static readonly Uri SiteUrl = new("https://ffxiv-rp.org/");

    /// <summary>The calendar's listings are under this licence, which needs crediting wherever they show.</summary>
    public static readonly Uri LicenceUrl = new("https://creativecommons.org/licenses/by-sa/4.0/");

    public const string LicenceName = "CC BY-SA 4.0";

    /// <summary>The tags organisers put before an event's name for its rating, and the rating each stands for.</summary>
    private static readonly (string Tag, string Rating)[] RatingTags = [("[T]", "Teen"), ("[M]", "Mature"), ("[AO]", "Adults Only")];

    /// <summary>One event as the calendar sends it, with only the fields Jaunt reads.</summary>
    /// <param name="Id">The calendar's ID for the event, shared by its occurrences.</param>
    /// <param name="Name">Its name as sent, rating tag included; null if missing.</param>
    /// <param name="Server">Its world as sent; null if missing.</param>
    /// <param name="Location">Its location as sent; null if missing.</param>
    /// <param name="Rating">Its rating as sent; null if missing.</param>
    /// <param name="LinkTexts">Its page link as sent, if any; checked only when shown.</param>
    /// <param name="Openings">Its occurrences in the response, earliest first.</param>
    /// <param name="OneOff">The calendar says it doesn't recur.</param>
    /// <param name="LastValidated">The day a moderator last checked it, or null if never.</param>
    /// <param name="About">Its short description, cleaned and without Discord handles when read; null if it has none.</param>
    public sealed record Event(
        string Id,
        string? Name,
        string? Server,
        string? Location,
        string? Rating,
        IReadOnlyList<string> LinkTexts,
        IReadOnlyList<ListingOpening> Openings,
        bool OneOff,
        DateOnly? LastValidated,
        ListingAbout? About = null);

    /// <summary>What the list shows for an event, derived from its cached raw fields.</summary>
    /// <param name="Address">The housing address read from the location, or null when it gives none.</param>
    /// <param name="Location">The location, trimmed, when it has no housing address (an open-world spot); otherwise null.</param>
    /// <param name="Rating">Its content rating ("Teen", "Mature", "Adults Only"), or null if it gives none.</param>
    /// <param name="Links">Its page, then the Discord invites its description links to, http or https only.</param>
    public sealed record Shown(string Title, HousingAddress? Address, string? Location, string? Rating, IReadOnlyList<Uri> Links)
    {
        /// <summary>The forwarder codes of its links not yet looked up to a site (<see cref="Forwarders.Want"/>).</summary>
        public IReadOnlyList<string> ForwarderCodes { get; init; } = [];
    }

    /// <summary>Reads the API's response.</summary>
    /// <exception cref="JsonException">The text is not a JSON array.</exception>
    public static IReadOnlyList<Event> Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
            // Stryker disable once String : the message is for the developer reading the log, not behaviour
            throw new JsonException("The FFXIV RP Event Calendar did not send a list of events");

        // Occurrences of one event repeat its other fields, so the first row read is kept for those
        var rows = new Dictionary<string, (RowData Row, List<ListingOpening> Openings)>(StringComparer.Ordinal);
        foreach (var element in document.RootElement.EnumerateArray())
        {
            if (Read(element) is not var (row, opening))
                continue;

            var id = row.UId!.Trim();
            if (!rows.TryGetValue(id, out var entry))
            {
                entry = (row, []);
                rows.Add(id, entry);
            }

            if (!entry.Openings.Contains(opening))
                entry.Openings.Add(opening);
        }

        var events = new List<Event>(rows.Count);
        foreach (var (id, (row, openings)) in rows)
            events.Add(ToEvent(id, row, openings));
        return events;
    }

    private static Event ToEvent(string id, RowData row, List<ListingOpening> openings) =>
        new(
            id,
            row.EventName,
            row.Server,
            row.Location,
            row.Rating,
            row.EventUrl is { } url ? [url] : [],
            [.. openings.OrderBy(o => o.Start)],
            row.IsRecurring == false,
            LastValidated(row.LastValidated),
            ListingAbout.Clean(row.ShortDescription, scrubHandles: true));

    /// <summary>
    /// Records that the calendar listed these events now, keeping the name as the listing's title,
    /// the server as the world it is listed on, and the location, rating and link, all as sent.
    /// </summary>
    /// <param name="gazetteer">
    /// The worlds there are; an event on any other server, or on none, is left out, as no region lists
    /// it. Null keeps every event.
    /// </param>
    public static void Record(ListingCache cache, IEnumerable<Event> events, DateTimeOffset now, Gazetteer? gazetteer = null)
    {
        foreach (var calendarEvent in events)
        {
            if (gazetteer is not null && !gazetteer.Knows(calendarEvent.Server))
                continue;

            var listing = cache.Seen(ListingSource.RpEventCalendar, calendarEvent.Id, calendarEvent.Name ?? "", now, calendarEvent.OneOff);
            listing.ListedOn = calendarEvent.Server;
            listing.Location = calendarEvent.Location;
            listing.Rating = calendarEvent.Rating;
            listing.LinkTexts = calendarEvent.LinkTexts;
            listing.Openings = calendarEvent.Openings;
            listing.LastValidated = calendarEvent.LastValidated;
            listing.About = calendarEvent.About;
        }
    }

    /// <summary>What the list shows for a cached calendar event, derived from its raw fields.</summary>
    /// <param name="parser">Reads the housing address from the location.</param>
    /// <param name="forwards">Where forwarder links lead; a link looked up shows as where it leads. Null shows them as sent.</param>
    public static Shown Show(CachedListing listing, AddressParser parser, Forwarders? forwards = null)
    {
        var (name, taggedRating) = WithoutRatingTag(listing.Title);
        var location = listing.Location?.Trim() ?? "";
        var world = string.IsNullOrWhiteSpace(listing.ListedOn) ? null : listing.ListedOn.Trim();
        var address = Address(location, world, parser);
        var links = FfxivVenues.Links([.. listing.LinkTexts, .. listing.About?.Invites ?? []]);
        var shown = forwards is null ? links : [.. links.Select(forwards.Resolve).Distinct()];
        // A link still shown as sent is one not looked up to a site; most events have none left, which share one empty list
        string[] codes = [.. shown.Select(Forwarders.CodeOf).OfType<string>().Distinct()];
        return new Shown(
            FfxivVenues.Title(name),
            address,
            address is null && location.Length > 0 ? location : null,
            string.IsNullOrWhiteSpace(listing.Rating) ? taggedRating : listing.Rating.Trim(),
            shown)
        {
            ForwarderCodes = codes.Length == 0 ? [] : codes,
        };
    }

    /// <summary>
    /// What the list shows for an event <see cref="Show"/> fails on: its fields as sent, read by no parser,
    /// so its title with its rating tag, its rating as sent, its location as text and no links.
    /// </summary>
    internal static Shown AsSent(CachedListing listing)
    {
        var location = listing.Location?.Trim();
        return new Shown(FfxivVenues.Title(listing.Title), null, string.IsNullOrEmpty(location) ? null : location,
            string.IsNullOrWhiteSpace(listing.Rating) ? null : listing.Rating.Trim(), []);
    }

    /// <summary>
    /// Whether a link is on <c>xiv.fyi</c>, the calendar's link forwarder, which organisers' page links
    /// are often shortened to. It forwards to a page another listing of the same venue usually gives directly.
    /// </summary>
    public static bool IsForwarder(Uri uri)
    {
        var host = uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host;
        return host.Equals("xiv.fyi", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The title shown for an event's name as sent: without its rating tag, first line only, cut to 60 characters.</summary>
    public static string Title(string name) => FfxivVenues.Title(WithoutRatingTag(name).Name);

    /// <summary>
    /// The event's name without the rating tag organisers put before it ("[M] Coco's Oasis"), and the
    /// rating the tag stands for. The tag is metadata, not part of the name.
    /// </summary>
    internal static (string Name, string? Rating) WithoutRatingTag(string name)
    {
        var text = name.Trim();
        foreach (var (tag, rating) in RatingTags)
        {
            if (text.StartsWith(tag, StringComparison.OrdinalIgnoreCase))
                return (text[tag.Length..], rating);
        }

        return (text, null);
    }

    private static (RowData Row, ListingOpening Opening)? Read(JsonElement element)
    {
        RowData? row;
        try
        {
            row = element.Deserialize<RowData>();
        }
        catch (JsonException)
        {
            return null;
        }

        if (row is null || string.IsNullOrWhiteSpace(row.UId)
            || row.Start is not { } start || row.End is not { } end || end <= start)
            return null;

        return (row, new ListingOpening(start, end));
    }

    /// <summary>
    /// The first housing address in the location. A location that names no world is on the event's
    /// server, which the calendar gives as data, so that world counts as written.
    /// </summary>
    internal static HousingAddress? Address(string location, string? server, AddressParser parser)
    {
        if (location.Length == 0)
            return null;

        var address = parser.Parse(location, server) is [var first, ..] ? first : null;
        return address is { WorldFrom: WorldSource.Listing, World: not null } ? address with { WorldFrom = WorldSource.Text } : address;
    }

    /// <summary>The day part of the calendar's validation time ("2026-08-30T00:00:00"), or null if missing or unreadable.</summary>
    internal static DateOnly? LastValidated(string? written) =>
        DateTime.TryParse(written, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
            ? DateOnly.FromDateTime(time)
            : null;

    // The API's shape, only the fields Jaunt reads. Others, such as the description and contacts,
    // which hold Discord handles, are ignored; the short description is the organiser's text without them.
    private sealed class RowData
    {
        [JsonPropertyName("uId")]
        public string? UId { get; set; }

        [JsonPropertyName("eventName")]
        public string? EventName { get; set; }

        [JsonPropertyName("server")]
        public string? Server { get; set; }

        [JsonPropertyName("location")]
        public string? Location { get; set; }

        [JsonPropertyName("eventURL")]
        public string? EventUrl { get; set; }

        [JsonPropertyName("shortDescription")]
        public string? ShortDescription { get; set; }

        [JsonPropertyName("startTimeUTC")]
        public DateTimeOffset? Start { get; set; }

        [JsonPropertyName("endTimeUTC")]
        public DateTimeOffset? End { get; set; }

        [JsonPropertyName("isRecurring")]
        public bool? IsRecurring { get; set; }

        [JsonPropertyName("lastValidated")]
        public string? LastValidated { get; set; }

        [JsonPropertyName("esrbRating")]
        public string? Rating { get; set; }
    }
}
