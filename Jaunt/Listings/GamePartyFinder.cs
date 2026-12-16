using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Jaunt.Core.Text;

namespace Jaunt.Listings;

/// <summary>Opens an ad in the game's Party Finder, which shows every data centre in the region the character is in, and no other. Use on the game thread.</summary>
internal sealed class GamePartyFinder(IPlayerState player, Gazetteer gazetteer)
{
    /// <summary>The region the character is in, not their home one after Data Centre Travel, or null while none is logged in.</summary>
    public TravelRegion? CurrentRegion =>
        player.IsLoaded && player.CurrentWorld.IsValid ? gazetteer.TravelRegion(player.CurrentWorld.Value.Name.ExtractText()) : null;

    /// <summary>
    /// Asks the game to open the listing's details in its Party Finder, from which the player can join
    /// or message the host; false if the game wouldn't. The game itself says if the listing is gone.
    /// </summary>
    public unsafe bool Open(ulong listingId)
    {
        var agent = AgentLookingForGroup.Instance();
        return agent != null && agent->OpenListing(listingId);
    }
}
