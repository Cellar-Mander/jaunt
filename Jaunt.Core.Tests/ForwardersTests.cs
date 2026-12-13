using System.Net;
using System.Net.Http;
using Jaunt.Core.Listings;
using Jaunt.Core.Text;

namespace Jaunt.Core.Tests;

public class ForwardersTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 20, 0, 0, TimeSpan.Zero);
    private static readonly Uri Site = new("https://caelumacademy.com/");

    private readonly ListingCache cache = new() { Parser = TestGazetteer.Parser };

    private Forwarders Forwards => cache.Forwards;

    private CachedListing CalendarEvent(string id, params string[] links)
    {
        var listing = cache.Seen(ListingSource.RpEventCalendar, id, "Social", Now);
        listing.LinkTexts = links;
        listing.Location = "Empyreum Ward 5, Plot 22";
        listing.ListedOn = "Balmung";
        return listing;
    }

    private static Uri? Target(HttpStatusCode status, string? location) =>
        Forwarders.Target(status, location is null ? null : new Uri(location, UriKind.RelativeOrAbsolute));

    // Codes

    [Theory]
    [InlineData("https://xiv.fyi/gbL8", "gbL8")]
    [InlineData("http://xiv.fyi/gbL8", "gbL8")]
    [InlineData("https://www.xiv.fyi/k1yK/", "k1yK")]
    [InlineData("https://XIV.FYI/ZE2J", "ZE2J")]
    [InlineData("https://xiv.fyi/a-b_c", "a-b_c")]
    [InlineData("https://xiv.fyi/abcdefghijklmnopqrstuvwxyz012345", "abcdefghijklmnopqrstuvwxyz012345")]
    [InlineData("https://xiv.fyi/gbL8?ref=x", "gbL8")]
    public void AForwarderLinksCodeIsItsOnePathSegment(string link, string code)
    {
        Assert.Equal(code, Forwarders.CodeOf(new Uri(link)));
    }

    [Theory]
    [InlineData("https://xiv.fyi/")]
    [InlineData("https://xiv.fyi")]
    [InlineData("https://xiv.fyi/a/b")]
    [InlineData("https://xiv.fyi/ab%20c")]
    [InlineData("https://xiv.fyi/ab.c")]
    [InlineData("https://xiv.fyi/abcdefghijklmnopqrstuvwxyz0123456")]
    [InlineData("https://xiv.fyi4AQT")]
    [InlineData("https://example.com/gbL8")]
    [InlineData("https://notxiv.fyi/gbL8")]
    [InlineData("ftp://xiv.fyi/gbL8")]
    public void OtherLinksHaveNoCode(string link)
    {
        Assert.Null(Forwarders.CodeOf(new Uri(link)));
    }

    // Targets

    [Theory]
    [InlineData(HttpStatusCode.Found)]
    [InlineData(HttpStatusCode.MovedPermanently)]
    [InlineData(HttpStatusCode.SeeOther)]
    [InlineData(HttpStatusCode.TemporaryRedirect)]
    [InlineData(HttpStatusCode.PermanentRedirect)]
    public void ARedirectLeadsToItsLocation(HttpStatusCode status)
    {
        Assert.Equal(Site, Target(status, Site.OriginalString));
    }

    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.NotModified)]
    [InlineData(HttpStatusCode.MultipleChoices)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public void AnythingButARedirectLeadsNowhereWhateverItsLocation(HttpStatusCode status)
    {
        Assert.Null(Target(status, Site.OriginalString));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html,hi")]
    [InlineData("file:///C:/Windows/win.ini")]
    [InlineData("ftp://example.com/")]
    [InlineData("/elsewhere")]
    [InlineData("caelumacademy.com")]
    [InlineData("https://user:secret@example.com/")]
    [InlineData("https://xiv.fyi/k1yK")]
    [InlineData("https://www.xiv.fyi/")]
    [InlineData("https://ffxiv-rp.org/")]
    [InlineData("https://FFXIV-RP.org")]
    public void ALocationThatIsntAnotherWebsiteLeadsNowhere(string? location)
    {
        Assert.Null(Target(HttpStatusCode.Found, location));
    }

    [Theory]
    [InlineData("https://ffxiv-rp.org/events/123")]
    [InlineData("https://ffxiv-rp.org/?event=123")]
    [InlineData("http://vlvt-drms.carrd.co/")]
    public void PagesOnTheCalendarsSiteAndPlainHttpAreTargets(string location)
    {
        Assert.Equal(new Uri(location), Target(HttpStatusCode.Found, location));
    }

    [Fact]
    public void ATargetMayBeAtMost2048Long()
    {
        var prefix = "https://example.com/";
        var longest = prefix + new string('a', Forwarders.MaxTargetLength - prefix.Length);

        Assert.NotNull(Target(HttpStatusCode.Found, longest));
        Assert.Null(Target(HttpStatusCode.Found, longest + "a"));
    }

    // Due lookups and retries

    [Fact]
    public void EachNewCodeIsDueOnceAndRecordedAsTriedBeforeItIsLookedUp()
    {
        CalendarEvent("a", "https://xiv.fyi/gbL8");
        CalendarEvent("b", "https://xiv.fyi/gbL8", "https://xiv.fyi/k1yK");
        cache.TakeChanges();

        Assert.Equal(["gbL8", "k1yK"], Forwards.TakeDue(cache.Listings, Now));
        Assert.Equal(Now, Forwards.All["gbL8"].Tried);
        Assert.Null(Forwards.All["gbL8"].Target);
        Assert.Contains(cache.TakeChanges(), f => f.Path == ListingCache.ForwardsFile);
        Assert.Empty(Forwards.TakeDue(cache.Listings, Now));
        Assert.Empty(Forwards.TakeDue(cache.Listings, Now.AddMinutes(1)));
    }

    [Fact]
    public void OnlyCalendarEventsForwarderLinksAreLookedUp()
    {
        CalendarEvent("a", "https://example.com/", "not a link", "https://xiv.fyi/", " https://xiv.fyi/gbL8 ");
        var venue = cache.Seen(ListingSource.Partake, "p", "Gala", Now);
        venue.LinkTexts = ["https://xiv.fyi/k1yK"];

        Assert.Equal(["gbL8"], Forwards.TakeDue(cache.Listings, Now));
    }

    [Fact]
    public void ACodeThatLedNowhereIsTriedAgainOnlyADayLater()
    {
        CalendarEvent("a", "https://xiv.fyi/gbL8");
        Forwards.TakeDue(cache.Listings, Now);
        Forwards.Record([("gbL8", null)]);

        Assert.Empty(Forwards.TakeDue(cache.Listings, Now + Forwarders.RetryAfter - TimeSpan.FromSeconds(1)));
        Assert.Equal(["gbL8"], Forwards.TakeDue(cache.Listings, Now + Forwarders.RetryAfter));
        Assert.Empty(Forwards.TakeDue(cache.Listings, Now + Forwarders.RetryAfter + TimeSpan.FromHours(8)));
    }

    [Fact]
    public void ACodeTriedAfterNowIsTriedAgainAsTheClockMovedBack()
    {
        CalendarEvent("a", "https://xiv.fyi/gbL8");
        Forwards.TakeDue(cache.Listings, Now);

        Assert.Equal(["gbL8"], Forwards.TakeDue(cache.Listings, Now.AddSeconds(-1)));
    }

    [Fact]
    public void ACodeThatLedSomewhereIsNeverLookedUpAgain()
    {
        CalendarEvent("a", "https://xiv.fyi/gbL8");
        Forwards.TakeDue(cache.Listings, Now);
        Forwards.Record([("gbL8", Site)]);

        Assert.Empty(Forwards.TakeDue(cache.Listings, Now.AddDays(30)));
        Assert.Equal(Site, Forwards.All["gbL8"].Target);
    }

    [Fact]
    public void AFetchLooksUpAtMost50AndTheRestNextTime()
    {
        var codes = Enumerable.Range(0, 60).Select(i => $"c{i}").ToList();
        CalendarEvent("a", [.. codes.Select(c => $"https://xiv.fyi/{c}")]);

        Assert.Equal(codes.Take(Forwarders.MaxPerFetch), Forwards.TakeDue(cache.Listings, Now));
        Assert.Equal(codes.Skip(Forwarders.MaxPerFetch), Forwards.TakeDue(cache.Listings, Now.AddHours(8)));
    }

    [Fact]
    public void CodesNoEventLinksToAreDropped()
    {
        var listing = CalendarEvent("a", "https://xiv.fyi/gbL8", "https://xiv.fyi/k1yK");
        Forwards.TakeDue(cache.Listings, Now);
        Forwards.Record([("gbL8", Site)]);
        listing.LinkTexts = ["https://xiv.fyi/k1yK"];
        cache.TakeChanges();

        Forwards.TakeDue(cache.Listings, Now.AddHours(8));

        Assert.Equal(["k1yK"], Forwards.All.Keys);
        Assert.Contains(cache.TakeChanges(), f => f.Path == ListingCache.ForwardsFile);
    }

    [Fact]
    public void NothingDueAndNothingDroppedIsNoChange()
    {
        CalendarEvent("a", "https://xiv.fyi/gbL8");
        Forwards.TakeDue(cache.Listings, Now);
        cache.TakeChanges();
        var changes = (cache.Changes, Forwards.Changes);

        Forwards.TakeDue(cache.Listings, Now.AddHours(1));
        Forwards.Record([("gbL8", null)]);

        Assert.Equal(changes, (cache.Changes, Forwards.Changes));
        Assert.Empty(cache.TakeChanges());
    }

    [Fact]
    public void CodesTriedAreSavedWithoutRedrawingTheList()
    {
        CalendarEvent("a", "https://xiv.fyi/gbL8");
        cache.TakeChanges();
        var changes = (cache.Changes, Forwards.Changes);

        Forwards.TakeDue(cache.Listings, Now);
        Forwards.Record([("gbL8", null)]);

        Assert.Equal(changes, (cache.Changes, Forwards.Changes));
        Assert.Contains(cache.TakeChanges(), f => f.Path == ListingCache.ForwardsFile);
    }

    [Fact]
    public void DroppingACodeThatLedSomewhereRedrawsTheList()
    {
        var listing = CalendarEvent("a", "https://xiv.fyi/gbL8");
        Forwards.TakeDue(cache.Listings, Now);
        Forwards.Record([("gbL8", Site)]);
        var changes = Forwards.Changes;
        listing.LinkTexts = [];

        Forwards.TakeDue(cache.Listings, Now);

        Assert.True(Forwards.Changes > changes);
    }

    [Fact]
    public void ClearingCachedListingsDropsTheirCodes()
    {
        CalendarEvent("a", "https://xiv.fyi/gbL8");
        CalendarEvent("b", "https://xiv.fyi/k1yK").Favourite = true;
        Forwards.TakeDue(cache.Listings, Now);
        Forwards.Record([("gbL8", Site)]);
        cache.TakeChanges();

        cache.ClearUnmarked();

        Assert.Equal(["k1yK"], Forwards.All.Keys);
        Assert.Contains(cache.TakeChanges(), f => f.Path == ListingCache.ForwardsFile);
    }

    [Fact]
    public void ALookupOfACodeDroppedMeanwhileIsNotRecorded()
    {
        var listing = CalendarEvent("a", "https://xiv.fyi/gbL8");
        Forwards.TakeDue(cache.Listings, Now);
        listing.LinkTexts = [];
        Forwards.TakeDue(cache.Listings, Now);

        Forwards.Record([("gbL8", Site)]);

        Assert.Empty(Forwards.All);
    }

    [Fact]
    public void RecordingATargetCountsAsAChange()
    {
        CalendarEvent("a", "https://xiv.fyi/gbL8");
        Forwards.TakeDue(cache.Listings, Now);
        cache.TakeChanges();
        var changes = (cache.Changes, Forwards.Changes);

        Forwards.Record([("gbL8", Site)]);

        Assert.True(cache.Changes > changes.Item1 && Forwards.Changes > changes.Item2);
        Assert.Contains(cache.TakeChanges(), f => f.Path == ListingCache.ForwardsFile);
    }

    // Resolving and showing

    [Fact]
    public void ALinkLookedUpResolvesToItsTargetAndOthersToThemselves()
    {
        CalendarEvent("a", "https://xiv.fyi/gbL8", "https://xiv.fyi/k1yK");
        Forwards.TakeDue(cache.Listings, Now);
        Forwards.Record([("gbL8", Site), ("k1yK", null)]);

        Assert.Equal(Site, Forwards.Resolve(new Uri("https://www.xiv.fyi/gbL8/")));
        Assert.Equal(new Uri("https://xiv.fyi/k1yK"), Forwards.Resolve(new Uri("https://xiv.fyi/k1yK")));
        Assert.Equal(new Uri("https://xiv.fyi/GBL8"), Forwards.Resolve(new Uri("https://xiv.fyi/GBL8")));
        Assert.Equal(new Uri("https://example.com/gbL8"), Forwards.Resolve(new Uri("https://example.com/gbL8")));
    }

    [Fact]
    public void ACalendarEventShowsTheSiteItsForwarderLeadsTo()
    {
        var listing = CalendarEvent("a", "https://xiv.fyi/gbL8");
        Assert.Equal([new Uri("https://xiv.fyi/gbL8")], RpEventCalendar.Show(listing, TestGazetteer.Parser, Forwards).Links);

        Forwards.TakeDue(cache.Listings, Now);
        Forwards.Record([("gbL8", Site)]);

        Assert.Equal([Site], RpEventCalendar.Show(listing, TestGazetteer.Parser, Forwards).Links);
        Assert.Equal([new Uri("https://xiv.fyi/gbL8")], RpEventCalendar.Show(listing, TestGazetteer.Parser).Links);
    }

    [Fact]
    public void TwoForwardersToOneSiteShowItOnce()
    {
        var listing = CalendarEvent("a", "https://xiv.fyi/gbL8", "https://xiv.fyi/k1yK");
        Forwards.TakeDue(cache.Listings, Now);
        Forwards.Record([("gbL8", Site), ("k1yK", Site)]);

        Assert.Equal([Site], RpEventCalendar.Show(listing, TestGazetteer.Parser, Forwards).Links);
    }

    // Saving

    [Fact]
    public void LookupsSurviveARestart()
    {
        CalendarEvent("a", "https://xiv.fyi/gbL8", "https://xiv.fyi/k1yK");
        Forwards.TakeDue(cache.Listings, Now);
        Forwards.Record([("gbL8", Site)]);
        cache.ChangedAll();

        var loaded = Reload(cache);

        Assert.Equal(Site, loaded.Forwards.All["gbL8"].Target);
        Assert.Equal(new Forwarders.Forward(null, Now), loaded.Forwards.All["k1yK"]);
        Assert.Empty(loaded.Forwards.TakeDue(loaded.Listings, Now.AddHours(8)));
        Assert.Empty(loaded.TakeChanges());
    }

    [Fact]
    public void ASavedTargetThatIsntAWebsiteAndBadCodesAreNotLoaded()
    {
        var json = $$$"""
            {"version":1,"forwards":{
              "gbL8":{"target":"javascript:alert(1)","tried":"{{{Now:O}}}"},
              "k1yK":{"target":"https://caelumacademy.com/","tried":"{{{Now:O}}}"},
              "../x":{"target":"https://example.com/","tried":"{{{Now:O}}}"},
              "":{"target":"https://example.com/","tried":"{{{Now:O}}}"},
              "ZE2J":null}}
            """;

        var loaded = ListingCache.Load(path => path == ListingCache.ForwardsFile ? json : null, (_, e) => throw e);

        Assert.Equal(["gbL8", "k1yK"], loaded.Forwards.All.Keys.Order(StringComparer.Ordinal));
        Assert.Null(loaded.Forwards.All["gbL8"].Target);
        Assert.Equal(Site, loaded.Forwards.All["k1yK"].Target);
    }

    [Theory]
    [InlineData("{\"version\":1}")]
    [InlineData("null")]
    public void AForwardsFileWithoutForwardsLoadsNone(string json)
    {
        var loaded = ListingCache.Load(path => path == ListingCache.ForwardsFile ? json : null, (_, e) => throw e);

        Assert.Empty(loaded.Forwards.All);
    }

    [Fact]
    public void AtMost1000CodesAreKeptAndOnceFullOnlyKnownOnesAreRetried()
    {
        var known = Enumerable.Range(0, Forwarders.MaxKept + 1).Select(i => $"k{i}").ToList();
        var json = "{\"version\":1,\"forwards\":{"
            + string.Join(",", known.Select(c => $"\"{c}\":{{\"tried\":\"{Now.AddDays(-2):O}\"}}")) + "}}";
        var loaded = ListingCache.Load(path => path == ListingCache.ForwardsFile ? json : null, (_, e) => throw e);
        Assert.Equal(Forwarders.MaxKept, loaded.Forwards.All.Count);

        var listing = loaded.Seen(ListingSource.RpEventCalendar, "a", "Social", Now);
        listing.LinkTexts = ["https://xiv.fyi/new", .. known.Take(Forwarders.MaxKept).Select(c => $"https://xiv.fyi/{c}")];

        Assert.Equal(known.Take(Forwarders.MaxPerFetch), loaded.Forwards.TakeDue(loaded.Listings, Now));
        Assert.False(loaded.Forwards.All.ContainsKey("new"));
    }

    [Fact]
    public void RemovingExpiredListingsDropsCodesNoEventLinksToEvenWhenNoneExpired()
    {
        var listing = CalendarEvent("a", "https://xiv.fyi/gbL8");
        Forwards.TakeDue(cache.Listings, Now);
        listing.LinkTexts = ["https://xiv.fyi/k1yK"];

        Assert.Equal(0, cache.RemoveExpired(Now));

        Assert.Empty(Forwards.All);
    }

    private static ListingCache Reload(ListingCache saved)
    {
        var files = saved.TakeChanges().ToDictionary(f => f.Path, f => f.Json());
        return ListingCache.Load(path => files.GetValueOrDefault(path), (_, e) => throw e);
    }

    // Looking up

    [Fact]
    public async Task EachCodeIsOneGetToTheForwarderThatKeepsTheRedirectWithoutFollowingIt()
    {
        using var network = new FakeForwarder(_ => Redirect(Site));
        using var http = new HttpClient(network);

        var found = await Forwarders.LookUpAsync(http, ["gbL8", "k1yK"], Forwarders.Timeout, CancellationToken.None);

        Assert.Equal([("gbL8", Site), ("k1yK", Site)], found);
        Assert.Equal(["https://xiv.fyi/gbL8", "https://xiv.fyi/k1yK"], network.Requests.Order(StringComparer.Ordinal));
        Assert.All(network.Methods, m => Assert.Equal(HttpMethod.Get, m));
    }

    [Fact]
    public async Task ALookupThatFailsOrTimesOutFindsNothingAndTheOthersStillDo()
    {
        using var network = new FakeForwarder(code => code switch
        {
            "fail" => throw new HttpRequestException("no network"),
            "odd" => throw new InvalidOperationException("handler fault"),
            "slow" => null,
            "missing" => new HttpResponseMessage(HttpStatusCode.NotFound),
            "script" => Redirect(new Uri("javascript:alert(1)")),
            _ => Redirect(Site),
        });
        using var http = new HttpClient(network);

        var found = await Forwarders.LookUpAsync(http, ["fail", "odd", "slow", "missing", "script", "ok"], TimeSpan.FromMilliseconds(200), CancellationToken.None);

        Assert.Equal([("fail", null), ("odd", null), ("slow", null), ("missing", null), ("script", null), ("ok", Site)], found);
    }

    [Fact]
    public async Task AtMostFourLookupsRunAtOnce()
    {
        using var network = new FakeForwarder(_ => Redirect(Site), delay: TimeSpan.FromMilliseconds(30));
        using var http = new HttpClient(network);

        await Forwarders.LookUpAsync(http, [.. Enumerable.Range(0, 12).Select(i => $"c{i}")], Forwarders.Timeout, CancellationToken.None);

        Assert.Equal(12, network.Requests.Count);
        Assert.InRange(network.MostAtOnce, 2, Forwarders.MaxConcurrent);
    }

    [Fact]
    public async Task UnloadingStopsTheLookups()
    {
        using var network = new FakeForwarder(_ => null);
        using var http = new HttpClient(network);
        using var stopping = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Forwarders.LookUpAsync(http, ["gbL8"], Forwarders.Timeout, stopping.Token));
    }

    [Fact]
    public void TheHandlerNeverFollowsARedirectAndGivesUpQuickly()
    {
        using var handler = Forwarders.Handler();

        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseProxy);
        Assert.NotNull(handler.ConnectCallback);
        Assert.Equal(Forwarders.Timeout, handler.ConnectTimeout);
    }

    private static HttpResponseMessage Redirect(Uri to)
    {
        var response = new HttpResponseMessage(HttpStatusCode.Found);
        response.Headers.Location = to;
        return response;
    }

    /// <summary>xiv.fyi as a stand-in: answers each code as told, or never (null) until cancelled.</summary>
    private sealed class FakeForwarder(Func<string, HttpResponseMessage?> answer, TimeSpan delay = default) : HttpMessageHandler
    {
        private int atOnce;
        private int mostAtOnce;

        public List<string> Requests { get; } = [];

        public List<HttpMethod> Methods { get; } = [];

        public int MostAtOnce => Volatile.Read(ref mostAtOnce);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (Requests)
            {
                Requests.Add(request.RequestUri!.AbsoluteUri);
                Methods.Add(request.Method);
            }

            var now = Interlocked.Increment(ref atOnce);
            int most;
            while (now > (most = Volatile.Read(ref mostAtOnce)) && Interlocked.CompareExchange(ref mostAtOnce, now, most) != most)
            {
            }

            try
            {
                if (delay > TimeSpan.Zero)
                    await Task.Delay(delay, cancellationToken);
                if (answer(request.RequestUri!.AbsolutePath[1..]) is { } response)
                    return response;
                await Task.Delay(Timeout.Infinite, cancellationToken);
                throw new InvalidOperationException("unreachable");
            }
            finally
            {
                Interlocked.Decrement(ref atOnce);
            }
        }
    }
}
