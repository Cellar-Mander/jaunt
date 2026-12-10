namespace Jaunt.Core.Listings;

/// <summary>
/// The players on the character's in-game blacklist, as hashes of their name and home world, to leave
/// out the ads and shouts they post. Kept in memory only, and holds no names. The rules are in
/// <c>docs/design.md</c> under "Blacklist". Use from one thread.
/// </summary>
public sealed class Blacklist
{
    /// <summary>
    /// The players blacklisted (<see cref="KeyOf"/>). The same object until the players change, so a
    /// reference check finds a change.
    /// </summary>
    public IReadOnlySet<string> Players { get; private set; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>
    /// A player's key: a hash of their name and home world, so a listing can be matched to its poster
    /// without keeping the name. Case and surrounding spaces don't count. Null when either is missing,
    /// as a name alone may be another player's on another world.
    /// </summary>
    public static string? KeyOf(string? name, string? homeWorld) =>
        string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(homeWorld)
            ? null
            : Shouts.IdOf(name.ToUpperInvariant(), homeWorld.ToUpperInvariant());

    /// <summary>Replaces the players blacklisted; one without a name or home world is left out.</summary>
    public void Set(IEnumerable<(string? Name, string? HomeWorld)> players)
    {
        var keys = players.Select(p => KeyOf(p.Name, p.HomeWorld)).OfType<string>().ToHashSet(StringComparer.Ordinal);
        if (!keys.SetEquals(Players))
            Players = keys;
    }
}
