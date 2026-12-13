using System.Collections.Concurrent;
using System.Net.Http;

namespace Jaunt.Core.Listings;

/// <summary>
/// Runs the lookups <see cref="Forwarders.Want"/> starts, off the game thread, and hands back what each
/// found for <see cref="Apply"/> to record on it.
/// </summary>
/// <remarks>
/// Recording a site reworks the whole list, which takes tens of milliseconds with a full cache, so what
/// lookups find is recorded together: once none has started for <see cref="Quiet"/>, or at most every
/// <see cref="MostHeld"/> while they go on.
/// </remarks>
public sealed class ForwarderLookups : IDisposable
{
    private readonly HttpClient http;
    private readonly ConcurrentQueue<(string Code, Uri? Target)> found = new();
    private readonly CancellationTokenSource stopping = new();
    // Only touched on the game thread
    private DateTimeOffset lastStart = DateTimeOffset.MinValue;
    private DateTimeOffset lastApply = DateTimeOffset.MinValue;

    /// <summary>How long no lookup must have started before what they found is recorded.</summary>
    public static readonly TimeSpan Quiet = TimeSpan.FromSeconds(2);

    /// <summary>The longest what lookups found is held while they go on starting.</summary>
    public static readonly TimeSpan MostHeld = TimeSpan.FromSeconds(5);

    /// <param name="handler">One that doesn't follow redirects (<see cref="Forwarders.Handler"/>); owned from here on.</param>
    /// <param name="userAgent">Sent as the sources' requests send it.</param>
    public ForwarderLookups(HttpMessageHandler handler, string userAgent)
    {
        http = new HttpClient(handler);
        http.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
    }

    /// <summary>
    /// Starts looking a code up at <paramref name="now"/>; the task completes once what it found is queued
    /// for <see cref="Apply"/>. Call on the game thread.
    /// </summary>
    public Task Start(string code, DateTimeOffset now)
    {
        lastStart = now;
        return Task.Run(() => LookUpAsync(code));
    }

    private async Task LookUpAsync(string code)
    {
        try
        {
            found.Enqueue((code, await Forwarders.LookUpAsync(http, code, Forwarders.Timeout, stopping.Token).ConfigureAwait(false)));
        }
        // Unloading: a lookup cancelled or cut off by the client's disposal finds nothing to record
        catch (Exception) when (stopping.IsCancellationRequested)
        {
        }
    }

    /// <summary>
    /// Records what the lookups that ended found, if none has started for <see cref="Quiet"/> or nothing
    /// was recorded for <see cref="MostHeld"/> (or the clock moved back); whether it recorded any, so the
    /// caller saves. No allocation when it records nothing. Call on the game thread.
    /// </summary>
    public bool Apply(Forwarders forwards, DateTimeOffset now)
    {
        if (found.IsEmpty)
            return false;
        var busy = now - lastStart < Quiet && now >= lastStart;
        var held = now - lastApply < MostHeld && now >= lastApply;
        if (busy && held)
            return false;

        lastApply = now;
        Record(forwards);
        return true;
    }

    /// <summary>Records what the lookups that ended found, held or not, as before unloading; whether there was any. Call on the game thread.</summary>
    public bool Flush(Forwarders forwards)
    {
        if (found.IsEmpty)
            return false;
        Record(forwards);
        return true;
    }

    // Only the game thread takes from the queue, so it holds at least the one IsEmpty saw
    private void Record(Forwarders forwards)
    {
        while (found.TryDequeue(out var lookup))
            forwards.Found(lookup.Code, lookup.Target);
    }

    public void Dispose()
    {
        stopping.Cancel();
        http.Dispose();
        // Stryker disable once Statement : a CancellationTokenSource with no timer holds nothing disposing frees
        stopping.Dispose();
    }
}
