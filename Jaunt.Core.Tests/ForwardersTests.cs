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

    // Wanting and pacing

    // Each lookup starts an interval after the last, so pacing never holds a test's lookup back
    private DateTimeOffset clock = Now;

    private void LookUp(string code, Uri? target)
    {
        Assert.True(Forwards.Want(code, clock));
        clock += Forwarders.Interval;
        Forwards.Found(code, target);
    }

    [Fact]
    public void AWantedCodeStartsOnceAndIsRecordedAsTriedBeforeItIsLookedUp()
    {
        CalendarEvent("a", "https://xiv.fyi/gbL8");
        cache.TakeChanges();

        Assert.True(Forwards.Want("gbL8", Now));

        Assert.Equal(new Forwarders.Forward(null, Now), Forwards.All["gbL8"]);
        Assert.Contains(cache.TakeChanges(), f => f.Path == ListingCache.ForwardsFile);
        Assert.False(Forwards.Want("gbL8", Now));
        Forwards.Found("gbL8", null);
        Assert.False(Forwards.Want("gbL8", Now.AddMinutes(1)));
    }

    [Fact]
    public void LookupsStartAtMostOneAnIntervalApart()
    {
        Assert.True(Forwards.Want("a", Now));
        Forwards.Found("a", null);

        Assert.False(Forwards.Want("b", Now));
        Assert.False(Forwards.Want("b", Now + Forwarders.Interval - TimeSpan.FromMilliseconds(1)));
        Assert.True(Forwards.Want("b", Now + Forwarders.Interval));
    }

    [Fact]
    public void AtMostTwoLookupsRunAtOnce()
    {
        Assert.True(Forwards.Want("a", Now));
        Assert.True(Forwards.Want("b", Now.AddSeconds(1)));
        Assert.False(Forwards.Want("c", Now.AddSeconds(2)));

        Forwards.Found("a", Site);

        Assert.True(Forwards.Want("c", Now.AddSeconds(2)));
    }

    [Fact]
    public void ALookupEndingTwiceFreesOnlyItsOwnPlace()
    {
        Assert.True(Forwards.Want("a", Now));
        Forwards.Found("a", null);
        Forwards.Found("a", null);

        Assert.True(Forwards.Want("b", Now.AddSeconds(1)));
        Assert.True(Forwards.Want("c", Now.AddSeconds(2)));
        Assert.False(Forwards.Want("d", Now.AddSeconds(3)));
    }

    [Fact]
    public void PacingStartsAgainWhenTheClockMovesBack()
    {
        Assert.True(Forwards.Want("a", Now));
        Forwards.Found("a", null);

        Assert.True(Forwards.Want("b", Now.AddHours(-1)));
    }

    [Fact]
    public void ACodeThatLedNowhereIsTriedAgainOnlyADayLater()
    {
        LookUp("gbL8", null);

        Assert.False(Forwards.Want("gbL8", Now + Forwarders.RetryAfter - TimeSpan.FromSeconds(1)));
        Assert.True(Forwards.Want("gbL8", Now + Forwarders.RetryAfter));
        Forwards.Found("gbL8", null);
        Assert.False(Forwards.Want("gbL8", Now + Forwarders.RetryAfter + TimeSpan.FromHours(8)));
    }

    [Fact]
    public void ACodeTriedAfterNowIsTriedAgainAsTheClockMovedBack()
    {
        LookUp("gbL8", null);

        Assert.True(Forwards.Want("gbL8", Now.AddDays(-1)));
    }

    [Fact]
    public void ACodeTriedJustNowIsntDueAgain()
    {
        var json = "{\"version\":1,\"forwards\":{\"gbL8\":{\"tried\":\"" + Now.ToString("O") + "\"}}}";
        var loaded = ListingCache.Load(path => path == ListingCache.ForwardsFile ? json : null, (_, e) => throw e);

        Assert.False(loaded.Forwards.Want("gbL8", Now));
    }

    [Fact]
    public void CodesLeadSomewhereOnlyWhenOneWasLookedUpToASite()
    {
        LookUp("k1yK", null);
        Assert.False(Forwards.LeadSomewhere([]));
        Assert.False(Forwards.LeadSomewhere(["unknown"]));
        Assert.False(Forwards.LeadSomewhere(["k1yK"]));

        LookUp("gbL8", Site);

        Assert.True(Forwards.LeadSomewhere(["unknown", "k1yK", "gbL8"]));
    }

    [Fact]
    public void ACodeThatLedSomewhereIsNeverLookedUpAgain()
    {
        LookUp("gbL8", Site);

        Assert.False(Forwards.Want("gbL8", Now.AddDays(30)));
        Assert.Equal(Site, Forwards.All["gbL8"].Target);
    }

    [Fact]
    public void TriedCodesAreSavedWithoutRedrawingTheList()
    {
        cache.TakeChanges();
        var changes = (cache.Changes, Forwards.Changes);

        LookUp("gbL8", null);

        Assert.Equal(changes, (cache.Changes, Forwards.Changes));
        Assert.Contains(cache.TakeChanges(), f => f.Path == ListingCache.ForwardsFile);
    }

    [Fact]
    public void FindingASiteRedrawsTheListAndIsSaved()
    {
        Assert.True(Forwards.Want("gbL8", Now));
        cache.TakeChanges();
        var changes = (cache.Changes, Forwards.Changes);

        Forwards.Found("gbL8", Site);

        Assert.True(cache.Changes > changes.Item1 && Forwards.Changes > changes.Item2);
        Assert.Contains(cache.TakeChanges(), f => f.Path == ListingCache.ForwardsFile);
    }

    [Fact]
    public void ALookupOfACodeDroppedMeanwhileIsNotRecorded()
    {
        CalendarEvent("a", "https://xiv.fyi/gbL8").LinkTexts = [];
        Assert.True(Forwards.Want("gbL8", Now));
        Forwards.Prune(cache.Listings);

        Forwards.Found("gbL8", Site);

        Assert.Empty(Forwards.All);
    }

    // Pruning

    [Fact]
    public void CodesNoCalendarEventLinksToAreDropped()
    {
        var listing = CalendarEvent("a", "https://xiv.fyi/gbL8", "https://xiv.fyi/k1yK");
        var partake = cache.Seen(ListingSource.Partake, "p", "Gala", Now);
        partake.LinkTexts = ["https://xiv.fyi/ZE2J"];
        LookUp("gbL8", Site);
        LookUp("k1yK", null);
        LookUp("ZE2J", Site);
        listing.LinkTexts = ["not a link", " https://xiv.fyi/k1yK "];
        cache.TakeChanges();
        var changes = Forwards.Changes;

        Forwards.Prune(cache.Listings);

        Assert.Equal(["k1yK"], Forwards.All.Keys);
        Assert.True(Forwards.Changes > changes);
        Assert.Contains(cache.TakeChanges(), f => f.Path == ListingCache.ForwardsFile);
    }

    [Fact]
    public void DroppingOnlyCodesThatLedNowhereDoesntRedrawTheList()
    {
        LookUp("gbL8", null);
        var changes = (cache.Changes, Forwards.Changes);
        cache.TakeChanges();

        Forwards.Prune(cache.Listings);

        Assert.Empty(Forwards.All);
        Assert.Equal(changes, (cache.Changes, Forwards.Changes));
        Assert.Contains(cache.TakeChanges(), f => f.Path == ListingCache.ForwardsFile);
    }

    [Fact]
    public void PruningWithNothingToDropIsNoChange()
    {
        CalendarEvent("a", "https://xiv.fyi/gbL8");
        LookUp("gbL8", Site);
        cache.TakeChanges();
        var changes = (cache.Changes, Forwards.Changes);

        Forwards.Prune(cache.Listings);

        Assert.Equal(changes, (cache.Changes, Forwards.Changes));
        Assert.Empty(cache.TakeChanges());
    }

    [Fact]
    public void ClearingCachedListingsDropsTheirCodes()
    {
        CalendarEvent("a", "https://xiv.fyi/gbL8");
        CalendarEvent("b", "https://xiv.fyi/k1yK").Favourite = true;
        LookUp("gbL8", Site);
        LookUp("k1yK", null);
        cache.TakeChanges();

        cache.ClearUnmarked();

        Assert.Equal(["k1yK"], Forwards.All.Keys);
        Assert.Contains(cache.TakeChanges(), f => f.Path == ListingCache.ForwardsFile);
    }

    [Fact]
    public void RemovingExpiredListingsDropsCodesNoEventLinksToEvenWhenNoneExpired()
    {
        CalendarEvent("a", "https://xiv.fyi/k1yK");
        LookUp("gbL8", null);

        Assert.Equal(0, cache.RemoveExpired(Now));

        Assert.Empty(Forwards.All);
    }

    // Resolving and showing

    [Fact]
    public void ALinkLookedUpResolvesToItsTargetAndOthersToThemselves()
    {
        LookUp("gbL8", Site);
        LookUp("k1yK", null);

        Assert.Equal(Site, Forwards.Resolve(new Uri("https://www.xiv.fyi/gbL8/")));
        Assert.Equal(new Uri("https://xiv.fyi/k1yK"), Forwards.Resolve(new Uri("https://xiv.fyi/k1yK")));
        Assert.Equal(new Uri("https://xiv.fyi/GBL8"), Forwards.Resolve(new Uri("https://xiv.fyi/GBL8")));
        Assert.Equal(new Uri("https://example.com/gbL8"), Forwards.Resolve(new Uri("https://example.com/gbL8")));
    }

    [Fact]
    public void ACalendarEventShowsTheSiteItsForwarderLeadsToAndWhichCodesAreLeft()
    {
        var listing = CalendarEvent("a", "https://xiv.fyi/gbL8", "https://xiv.fyi/k1yK", "https://example.com/");
        var before = RpEventCalendar.Show(listing, TestGazetteer.Parser, Forwards);
        Assert.Equal(["gbL8", "k1yK"], before.ForwarderCodes);

        LookUp("gbL8", Site);
        LookUp("k1yK", null);
        var after = RpEventCalendar.Show(listing, TestGazetteer.Parser, Forwards);

        Assert.Equal([Site, new Uri("https://xiv.fyi/k1yK"), new Uri("https://example.com/")], after.Links);
        Assert.Equal(["k1yK"], after.ForwarderCodes);
        Assert.Equal(new Uri("https://xiv.fyi/gbL8"), RpEventCalendar.Show(listing, TestGazetteer.Parser).Links[0]);
    }

    [Fact]
    public void TwoForwardersToOneSiteShowItOnce()
    {
        var listing = CalendarEvent("a", "https://xiv.fyi/gbL8", "https://xiv.fyi/k1yK", "https://xiv.fyi/k1yK/");
        Assert.Equal(["gbL8", "k1yK"], RpEventCalendar.Show(listing, TestGazetteer.Parser, Forwards).ForwarderCodes);
        LookUp("gbL8", Site);
        LookUp("k1yK", Site);

        var shown = RpEventCalendar.Show(listing, TestGazetteer.Parser, Forwards);

        Assert.Equal([Site], shown.Links);
        Assert.Empty(shown.ForwarderCodes);
    }

    // Saving

    [Fact]
    public void LookupsSurviveARestart()
    {
        CalendarEvent("a", "https://xiv.fyi/gbL8", "https://xiv.fyi/k1yK");
        LookUp("gbL8", Site);
        Assert.True(Forwards.Want("k1yK", Now.AddHours(1)));
        cache.ChangedAll();

        var loaded = Reload(cache);

        Assert.Equal(Site, loaded.Forwards.All["gbL8"].Target);
        Assert.Equal(new Forwarders.Forward(null, Now.AddHours(1)), loaded.Forwards.All["k1yK"]);
        Assert.False(loaded.Forwards.Want("k1yK", Now.AddHours(8)));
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

        Assert.False(loaded.Forwards.Want("new", Now));
        Assert.True(loaded.Forwards.Want("k0", Now));
        Assert.False(loaded.Forwards.All.ContainsKey("new"));
    }

    private static ListingCache Reload(ListingCache saved)
    {
        var files = saved.TakeChanges().ToDictionary(f => f.Path, f => f.Json());
        return ListingCache.Load(path => files.GetValueOrDefault(path), (_, e) => throw e);
    }

    // Looking up

    [Fact]
    public async Task ALookupIsOneGetToTheForwarderThatKeepsTheRedirectWithoutFollowingIt()
    {
        using var network = new FakeForwarder(_ => Redirect(Site));
        using var http = new HttpClient(network);

        var found = await Forwarders.LookUpAsync(http, "gbL8", Forwarders.Timeout, CancellationToken.None);

        Assert.Equal(Site, found);
        Assert.Equal(["https://xiv.fyi/gbL8"], network.Requests);
        Assert.Equal([HttpMethod.Get], network.Methods);
    }

    [Theory]
    [InlineData("fail")]
    [InlineData("odd")]
    [InlineData("slow")]
    [InlineData("missing")]
    [InlineData("script")]
    public async Task ALookupThatFailsOrTimesOutFindsNothing(string code)
    {
        using var network = new FakeForwarder(c => c switch
        {
            "fail" => throw new HttpRequestException("no network"),
            "odd" => throw new InvalidOperationException("handler fault"),
            "missing" => new HttpResponseMessage(HttpStatusCode.NotFound),
            "script" => Redirect(new Uri("javascript:alert(1)")),
            _ => null,
        });
        using var http = new HttpClient(network);

        Assert.Null(await Forwarders.LookUpAsync(http, code, TimeSpan.FromMilliseconds(200), CancellationToken.None));
    }

    [Fact]
    public async Task UnloadingStopsALookup()
    {
        using var network = new FakeForwarder(_ => null);
        using var http = new HttpClient(network);
        using var stopping = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Forwarders.LookUpAsync(http, "gbL8", Forwarders.Timeout, stopping.Token));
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

    [Fact]
    public async Task ALookupStartedOffTheGameThreadIsRecordedWhenApplied()
    {
        using var network = new FakeForwarder(_ => Redirect(Site));
        using var lookups = new ForwarderLookups(network, "Jaunt/test");
        Assert.False(lookups.Apply(Forwards, Now));
        Assert.True(Forwards.Want("gbL8", Now));

        await lookups.Start("gbL8", Now);

        Assert.Null(Forwards.All["gbL8"].Target);
        Assert.True(lookups.Apply(Forwards, Now));
        Assert.Equal(Site, Forwards.All["gbL8"].Target);
        Assert.False(lookups.Apply(Forwards, Now));
        Assert.Equal(["Jaunt/test"], network.UserAgents);
    }

    [Fact]
    public async Task WhatLookupsFindIsHeldWhileTheyGoOnAndRecordedTogether()
    {
        using var network = new FakeForwarder(c => Redirect(new Uri($"https://{c}.example/")));
        using var lookups = new ForwarderLookups(network, "Jaunt/test");
        await lookups.Start("a", Now);
        Assert.True(lookups.Apply(Forwards, Now));
        await lookups.Start("z", Now);
        Assert.False(lookups.Apply(Forwards, Now));

        Assert.True(Forwards.Want("b", Now.AddSeconds(1)));
        await lookups.Start("b", Now.AddSeconds(1));
        Assert.True(Forwards.Want("c", Now.AddSeconds(2)));
        await lookups.Start("c", Now.AddSeconds(2));

        Assert.False(lookups.Apply(Forwards, Now.AddSeconds(2) + ForwarderLookups.Quiet - TimeSpan.FromMilliseconds(1)));
        Assert.True(lookups.Apply(Forwards, Now.AddSeconds(2) + ForwarderLookups.Quiet));
        Assert.Equal(new Uri("https://b.example/"), Forwards.All["b"].Target);
        Assert.Equal(new Uri("https://c.example/"), Forwards.All["c"].Target);
    }

    [Fact]
    public async Task WhatLookupsFindIsRecordedAtLeastEveryFewSecondsWhileTheyGoOn()
    {
        using var network = new FakeForwarder(_ => Redirect(Site));
        using var lookups = new ForwarderLookups(network, "Jaunt/test");
        await lookups.Start("a", Now);
        Assert.True(lookups.Apply(Forwards, Now));
        await lookups.Start("b", Now.AddSeconds(1));

        await lookups.Start("c", Now + ForwarderLookups.MostHeld - TimeSpan.FromMilliseconds(1));
        Assert.False(lookups.Apply(Forwards, Now + ForwarderLookups.MostHeld - TimeSpan.FromMilliseconds(1)));
        await lookups.Start("d", Now + ForwarderLookups.MostHeld);
        Assert.True(lookups.Apply(Forwards, Now + ForwarderLookups.MostHeld));
    }

    [Fact]
    public async Task WhatLookupsFindIsRecordedAtOnceWhenTheClockMovesBack()
    {
        using var network = new FakeForwarder(_ => Redirect(Site));
        using var lookups = new ForwarderLookups(network, "Jaunt/test");
        await lookups.Start("a", Now);
        Assert.True(lookups.Apply(Forwards, Now));
        await lookups.Start("b", Now.AddSeconds(1));

        Assert.True(lookups.Apply(Forwards, Now.AddHours(-1)));
    }

    [Fact]
    public async Task FlushingRecordsWhatIsHeld()
    {
        using var network = new FakeForwarder(_ => Redirect(Site));
        using var lookups = new ForwarderLookups(network, "Jaunt/test");
        Assert.False(lookups.Flush(Forwards));
        await lookups.Start("a", Now);
        Assert.True(lookups.Apply(Forwards, Now));
        Assert.True(Forwards.Want("b", Now.AddSeconds(1)));
        await lookups.Start("b", Now.AddSeconds(1));
        Assert.False(lookups.Apply(Forwards, Now.AddSeconds(1)));

        Assert.True(lookups.Flush(Forwards));

        Assert.Equal(Site, Forwards.All["b"].Target);
        Assert.False(lookups.Flush(Forwards));
    }

    [Fact]
    public async Task ALookupCutOffByDisposingTheClientEndsQuietly()
    {
        using var network = new FakeForwarder(_ => null, disposedOnCancel: true);
        Task running;
        using (var lookups = new ForwarderLookups(network, "Jaunt/test"))
        {
            running = lookups.Start("gbL8", Now);
            await network.Started.Task;
        }

        await running;
        Assert.True(running.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task DisposingTheLookupsStopsThoseUnderWayQuietly()
    {
        using var network = new FakeForwarder(_ => null);
        Task running;
        using (var lookups = new ForwarderLookups(network, "Jaunt/test"))
        {
            running = lookups.Start("gbL8", Now);
            await network.Started.Task;
        }

        await running;
        Assert.True(running.IsCompletedSuccessfully);
        Assert.True(network.Disposed);
    }

    [Fact]
    public async Task ALookupStoppedByDisposingFindsNothingToApply()
    {
        using var network = new FakeForwarder(_ => null);
        var lookups = new ForwarderLookups(network, "Jaunt/test");
        var running = lookups.Start("gbL8", Now);
        await network.Started.Task;

        // Disposed by hand to call Apply after: the queue is all it touches, and disposing leaves it
#pragma warning disable IDISP016, IDISP017
        lookups.Dispose();
        await running;

        Assert.False(lookups.Apply(Forwards, Now + ForwarderLookups.MostHeld));
#pragma warning restore IDISP016, IDISP017
    }

    private static HttpResponseMessage Redirect(Uri to)
    {
        var response = new HttpResponseMessage(HttpStatusCode.Found);
        response.Headers.Location = to;
        return response;
    }

    /// <summary>xiv.fyi as a stand-in: answers each code as told, or never (null) until cancelled.</summary>
    /// <param name="disposedOnCancel">A lookup left waiting throws as a disposed client does, not as a cancelled one.</param>
    private sealed class FakeForwarder(Func<string, HttpResponseMessage?> answer, TimeSpan delay = default, bool disposedOnCancel = false) : HttpMessageHandler
    {
        private int atOnce;
        private int mostAtOnce;

        public List<string> Requests { get; } = [];

        public List<HttpMethod> Methods { get; } = [];

        public List<string> UserAgents { get; } = [];

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool Disposed { get; private set; }

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }

        public int MostAtOnce => Volatile.Read(ref mostAtOnce);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (Requests)
            {
                Requests.Add(request.RequestUri!.AbsoluteUri);
                Methods.Add(request.Method);
                UserAgents.Add(request.Headers.UserAgent.ToString());
            }

            Started.TrySetResult();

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
                try
                {
                    await Task.Delay(Timeout.Infinite, cancellationToken);
                }
                catch (OperationCanceledException) when (disposedOnCancel)
                {
                    throw new ObjectDisposedException(nameof(HttpClient));
                }

                throw new InvalidOperationException("unreachable");
            }
            finally
            {
                Interlocked.Decrement(ref atOnce);
            }
        }
    }
}
