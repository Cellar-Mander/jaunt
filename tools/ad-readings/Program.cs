using System.Text.Json;
using Jaunt.Core.Browser;
using Jaunt.Core.Listings;
using Jaunt.Core.Tests;
using Jaunt.Core.Text;

// Reads each ad in the input JSONL ({"key", "text", "world", "seen"}) with the parsers the listing
// browser uses, and writes one JSONL line per ad: its title, addresses, opening times and tags, each
// as text, so compare.py can diff two builds' readings without knowing the types.
if (args.Length != 2)
{
    Console.Error.WriteLine("usage: AdReadings <ads.jsonl> <readings.jsonl>");
    return 2;
}

var parser = TestGazetteer.Parser;
using var output = new StreamWriter(args[1]);
var count = 0;
foreach (var line in File.ReadLines(args[0]))
{
    var ad = JsonSerializer.Deserialize<CapturedAd>(line, JsonOptions.Web)
        ?? throw new InvalidDataException($"not an ad: {line}");
    output.WriteLine(JsonSerializer.Serialize(Read(ad), JsonOptions.Web));
    count++;
}

Console.WriteLine($"read {count} ads");
return 0;

Reading Read(CapturedAd ad)
{
    var normalised = PartyFinderText.Normalise(ad.Text);
    var seen = ad.Seen;
    return new Reading(
        ad.Key,
        Guarded(() => ListingDetails.Title(normalised, parser, ad.World, DateOnly.FromDateTime(seen.UtcDateTime))),
        Guarded(() => string.Join('\n', parser.Parse(normalised, ad.World))),
        Guarded(() => string.Join('\n', Schedules.ParseAd(normalised, seen))),
        Guarded(() => ListingTags.Of(new CachedListing { Source = ListingSource.Xivpf, Id = ad.Key, Description = ad.Text, ListedOn = ad.World }).ToString()));
}

// A parser that throws on an ad reads as the exception's type, so a new or fixed crash shows as a difference
static string Guarded(Func<string> read)
{
    try
    {
        return read();
    }
    catch (Exception e)
    {
        return $"threw {e.GetType().Name}";
    }
}

public sealed record CapturedAd(string Key, string Text, string? World, DateTimeOffset Seen);

public sealed record Reading(string Key, string Title, string Addresses, string Times, string Tags);

internal static class JsonOptions
{
    public static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
}
