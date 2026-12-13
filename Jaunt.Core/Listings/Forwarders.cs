using System.Net;
using System.Net.Http;
using Jaunt.Core.Images;
using Jaunt.Core.Text;

namespace Jaunt.Core.Listings;

/// <summary>
/// Where the FFXIV RP Event Calendar's <c>xiv.fyi</c> forwarder links lead, by forwarder code, so a
/// calendar event shows, copies and matches on the organiser's own site. Each code is looked up with one
/// GET that doesn't follow the redirect, keeping the redirect's <c>Location</c>; only when the player turns
/// it on in Settings, and only after a calendar fetch. The rules are in <c>docs/design.md</c> under
/// "Forwarder links".
/// </summary>
/// <remarks>
/// A lookup is recorded as tried before it is sent (<see cref="TakeDue"/>), so a code that fails,
/// or whose lookup never finishes, is tried again no sooner than <see cref="RetryAfter"/>. Only codes a
/// cached calendar event links to are kept, so the store is no larger than the calendar. Not
/// thread-safe: use from the cache's thread; <see cref="LookUpAsync"/> touches no store.
/// </remarks>
public sealed class Forwarders
{
    /// <summary>The most codes one calendar fetch looks up; the rest wait for the next fetch.</summary>
    public const int MaxPerFetch = 50;

    /// <summary>The most lookups under way at once.</summary>
    public const int MaxConcurrent = 4;

    /// <summary>The longest a target address may be; a longer one counts as no target.</summary>
    public const int MaxTargetLength = 2048;

    /// <summary>The most codes kept, should the calendar ever list more.</summary>
    public const int MaxKept = 1000;

    private const int MaxCodeLength = 32;

    /// <summary>How long one lookup may take, connecting included.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    /// <summary>How long a code whose lookup failed waits before it is tried again.</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromDays(1);

    private static readonly Uri Base = new("https://xiv.fyi/");

    private readonly Dictionary<string, Forward> forwards = new(StringComparer.Ordinal);
    private readonly Action<bool> changed;

    /// <summary>One code's lookup: where it leads, or null while it has led nowhere, and when it was last tried.</summary>
    public sealed record Forward(Uri? Target, DateTimeOffset Tried);

    /// <param name="changed">
    /// Told after every change, so the cache saves: true when where a link leads changed too, so the list
    /// shows it, false when only when codes were tried did.
    /// </param>
    internal Forwarders(Action<bool> changed)
    {
        this.changed = changed;
    }

    /// <summary>
    /// Counts changes to where links lead, only ever up, so a reader can tell whether what it derived
    /// from them is current. Recording that codes were tried doesn't count.
    /// </summary>
    public int Changes { get; private set; }

    /// <summary>The codes kept and their lookups.</summary>
    public IReadOnlyDictionary<string, Forward> All => forwards;

    /// <summary>
    /// The forwarder code of a link on <c>xiv.fyi</c> (<see cref="RpEventCalendar.IsForwarder"/>):
    /// its one path segment of letters, digits, <c>-</c> or <c>_</c>, at most 32 long, case kept. Null
    /// for any other link, the forwarder's own page, or a path of more than one segment.
    /// </summary>
    public static string? CodeOf(Uri uri)
    {
        if (!WebLinks.IsWeb(uri) || !RpEventCalendar.IsForwarder(uri))
            return null;
        var code = uri.AbsolutePath.TrimEnd('/');
        return code.StartsWith('/') && IsCode(code[1..]) ? code[1..] : null;
    }

    private static bool IsCode(string code) =>
        code.Length is > 0 and <= MaxCodeLength && code.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>
    /// Where a lookup's response leads: its <c>Location</c> when the status is a redirect and the
    /// address is absolute, http or https, at most <see cref="MaxTargetLength"/> long, with no user name
    /// or password, and neither on <c>xiv.fyi</c> nor the calendar's own home page, where the forwarder
    /// sends codes it doesn't know. Null otherwise.
    /// </summary>
    public static Uri? Target(HttpStatusCode status, Uri? location)
    {
        if (status is not (HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect))
            return null;
        if (!WebLinks.IsWeb(location) || location!.OriginalString.Length > MaxTargetLength || location.UserInfo.Length > 0
            || location.Host.Length == 0 || RpEventCalendar.IsForwarder(location))
            return null;
        var home = location.Host.Equals(RpEventCalendar.SiteUrl.Host, StringComparison.OrdinalIgnoreCase)
            && location.AbsolutePath == "/" && location.Query.Length == 0;
        return home ? null : location;
    }

    /// <summary>Where a link leads: the target its code was looked up to, else the link itself.</summary>
    public Uri Resolve(Uri link) =>
        CodeOf(link) is { } code && forwards.TryGetValue(code, out var forward) && forward.Target is { } target ? target : link;

    /// <summary>
    /// The codes cached calendar events link to that are due a lookup, at most <see cref="MaxPerFetch"/>,
    /// each recorded as tried now: those never tried, and those that led nowhere and were last tried at
    /// least <see cref="RetryAfter"/> ago (or after now, the clock having moved back). Codes no event
    /// links to any more are dropped.
    /// </summary>
    public IReadOnlyList<string> TakeDue(IEnumerable<CachedListing> listings, DateTimeOffset now)
    {
        var linked = Linked(listings);
        var dropped = Drop(linked);

        var due = new List<string>();
        foreach (var code in linked)
        {
            if (due.Count == MaxPerFetch)
                break;
            // Once full, a new code waits for room; known ones are still retried
            if (forwards.Count >= MaxKept && !forwards.ContainsKey(code))
                continue;
            if (forwards.TryGetValue(code, out var forward)
                && (forward.Target is not null || now - forward.Tried < RetryAfter && forward.Tried <= now))
                continue;
            forwards[code] = new Forward(forward?.Target, now);
            due.Add(code);
        }

        if (dropped.Any || due.Count > 0)
            Changed(dropped.Shown);
        return due;
    }

    /// <summary>Drops the codes no cached calendar event links to any more, as after listings are cleared or expire.</summary>
    internal void Prune(IEnumerable<CachedListing> listings)
    {
        if (Drop(Linked(listings)) is { Any: true } dropped)
            Changed(dropped.Shown);
    }

    // Whether any code was dropped, and whether one that led somewhere was
    private (bool Any, bool Shown) Drop(List<string> linked)
    {
        var kept = new HashSet<string>(linked, StringComparer.Ordinal);
        var dropped = forwards.Where(pair => !kept.Contains(pair.Key)).ToList();
        foreach (var (code, _) in dropped)
            forwards.Remove(code);
        return (dropped.Count > 0, dropped.Exists(pair => pair.Value.Target is not null));
    }

    /// <summary>Records what lookups found; a code with no target stays as tried, and one dropped meanwhile isn't added back.</summary>
    public void Record(IEnumerable<(string Code, Uri? Target)> found)
    {
        var any = false;
        foreach (var (code, target) in found)
        {
            if (target is null || !forwards.TryGetValue(code, out var forward))
                continue;
            forwards[code] = forward with { Target = target };
            any = true;
        }

        if (any)
            Changed(true);
    }

    /// <summary>
    /// Looks each code up with a GET to <c>https://xiv.fyi/&lt;code&gt;</c> that reads only the response's
    /// headers, <see cref="MaxConcurrent"/> at a time, each given <paramref name="timeout"/>. A lookup that
    /// fails, times out or gives no <see cref="Target"/> finds none.
    /// </summary>
    /// <param name="http">A client that doesn't follow redirects (<see cref="Handler"/>).</param>
    public static async Task<IReadOnlyList<(string Code, Uri? Target)>> LookUpAsync(
        HttpClient http, IReadOnlyList<string> codes, TimeSpan timeout, CancellationToken token)
    {
        var found = new (string, Uri?)[codes.Count];
        var options = new ParallelOptions { MaxDegreeOfParallelism = MaxConcurrent, CancellationToken = token };
        await Parallel.ForEachAsync(Enumerable.Range(0, codes.Count), options, async (i, cancel) =>
        {
            found[i] = (codes[i], await LookUpAsync(http, codes[i], timeout, cancel).ConfigureAwait(false));
        }).ConfigureAwait(false);
        return found;
    }

    private static async Task<Uri?> LookUpAsync(HttpClient http, string code, TimeSpan timeout, CancellationToken token)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(timeout);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(Base, code));
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
            return Target(response.StatusCode, response.Headers.Location);
        }
        // Any failure of one lookup, the network's or the handler's, finds nothing; only unloading stops the others
        // Stryker disable once Block : with the block removed the method returns default, which is null too
        catch (Exception) when (!token.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>A handler that connects only to public addresses (<see cref="PublicNetwork"/>) and never follows a redirect.</summary>
    public static SocketsHttpHandler Handler()
    {
        var handler = PublicNetwork.Handler();
        handler.AllowAutoRedirect = false;
        handler.ConnectTimeout = Timeout;
        return handler;
    }

    /// <summary>Puts back a saved lookup; one with a target that no longer passes <see cref="Target"/> is kept as tried.</summary>
    internal void Load(string code, Uri? target, DateTimeOffset tried)
    {
        if (forwards.Count >= MaxKept || !IsCode(code))
            return;
        forwards[code] = new Forward(Target(HttpStatusCode.Found, target), tried);
    }

    // In the order the cache holds the events, so which codes wait for the next fetch is the same each time
    private static List<string> Linked(IEnumerable<CachedListing> listings)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var codes = new List<string>();
        foreach (var listing in listings)
        {
            if (listing.Source != ListingSource.RpEventCalendar)
                continue;
            foreach (var text in listing.LinkTexts)
            {
                if (Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri) && CodeOf(uri) is { } code && seen.Add(code))
                    codes.Add(code);
            }
        }

        return codes;
    }

    private void Changed(bool shown)
    {
        if (shown)
            Changes++;
        changed(shown);
    }
}
