using System;
using System.Collections.Generic;
using Dalamud.Plugin.Services;
using Dalamud.Utility;
using FFXIVClientStructs.FFXIV.Client.UI.Arrays;
using FFXIVClientStructs.FFXIV.Client.UI.Info;
using Jaunt.Core.Listings;

namespace Jaunt.Listings;

/// <summary>
/// The logged-in character's in-game blacklist, read again only when it changes and at most once a
/// second, so it is cheap to ask every frame. Only reads the game's copy. Use on the game thread.
/// </summary>
/// <remarks>
/// Matches by name and home world, as the game identifies a blacklisted player by account ID, which
/// Dalamud's plugin rules forbid collecting; so the entries' IDs are never read.
/// </remarks>
internal sealed class GameBlacklist(IPlayerState player, IPluginLog log)
{
    private const long CheckMilliseconds = 1000;

    private readonly Blacklist blacklist = new();
    private ulong character;
    private int read;
    private long nextCheck;

    /// <summary>
    /// The players blacklisted (<see cref="Blacklist.Players"/>), none until the game has loaded the
    /// character's blacklist.
    /// </summary>
    public unsafe IReadOnlySet<string> Get()
    {
        // Logged out, nothing is listed or recorded
        if (!player.IsLoaded)
            return blacklist.Players;

        if (player.ContentId != character)
        {
            character = player.ContentId;
            read = 0;
            nextCheck = 0;
            blacklist.Set([]);
        }

        if (Environment.TickCount64 < nextCheck)
            return blacklist.Players;
        nextCheck = Environment.TickCount64 + CheckMilliseconds;

        var info = InfoModule.Instance();
        var proxy = info == null ? null : (InfoProxyBlacklist*)info->GetInfoProxyById(InfoProxyId.Blacklist);
        var shown = BlackListStringArray.Instance();
        // The game answers 0, not NotBlocked, until the blacklist is loaded; what was read before stands till then
        if (proxy == null || shown == null || proxy->GetBlockResultType(0, character) == 0)
            return blacklist.Players;

        // The entries hold no home world, so names and worlds come from the rows the game fills for its Blacklist window
        var names = shown->PlayerNames;
        var worlds = shown->Homeworlds;
        var count = Math.Clamp(proxy->BlockedCharactersCount, 0, names.Length);
        var hash = new HashCode();
        hash.Add(count);
        for (var i = 0; i < count; i++)
        {
            hash.AddBytes(names[i].AsSpan());
            hash.AddBytes(worlds[i].AsSpan());
        }

        var now = hash.ToHashCode();
        if (now == read)
            return blacklist.Players;
        read = now;

        var players = new List<(string?, string?)>(count);
        for (var i = 0; i < count; i++)
            players.Add((names[i].ExtractText(), worlds[i].ExtractText()));
        blacklist.Set(players);
        log.Debug($"Read the blacklist: {count} entries, {blacklist.Players.Count} with a name and home world");
        return blacklist.Players;
    }
}
