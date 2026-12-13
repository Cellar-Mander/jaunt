using System.Collections.Concurrent;
using System.Net.Http;

namespace Jaunt.Core.Listings;

/// <summary>
/// Runs the lookups <see cref="Forwarders.Want"/> starts, off the game thread, and hands back what each
/// found for <see cref="Apply"/> to record on it.
/// </summary>
public sealed class ForwarderLookups : IDisposable
{
    private readonly HttpClient http;
    private readonly ConcurrentQueue<(string Code, Uri? Target)> found = new();
    private readonly CancellationTokenSource stopping = new();

    /// <param name="handler">One that doesn't follow redirects (<see cref="Forwarders.Handler"/>); owned from here on.</param>
    /// <param name="userAgent">Sent as the sources' requests send it.</param>
    public ForwarderLookups(HttpMessageHandler handler, string userAgent)
    {
        http = new HttpClient(handler);
        http.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
    }

    /// <summary>Starts looking a code up; the task completes once what it found is queued for <see cref="Apply"/>.</summary>
    public Task Start(string code) => Task.Run(async () =>
    {
        try
        {
            found.Enqueue((code, await Forwarders.LookUpAsync(http, code, Forwarders.Timeout, stopping.Token).ConfigureAwait(false)));
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            // Unloading
        }
    });

    /// <summary>Records what the lookups that ended found; whether any had, so the caller saves. Call on the cache's thread.</summary>
    public bool Apply(Forwarders forwards)
    {
        var any = false;
        while (found.TryDequeue(out var lookup))
        {
            forwards.Found(lookup.Code, lookup.Target);
            any = true;
        }

        return any;
    }

    public void Dispose()
    {
        stopping.Cancel();
        http.Dispose();
        stopping.Dispose();
    }
}
