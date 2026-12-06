using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using TomestoneViewer.Character;
using TomestoneViewer.Character.Client;
using TomestoneViewer.Character.Client.TomestoneClient;

namespace TomestoneViewer.PfRadar;

// cache is exact and free; plate is exact but queued, Lodestone is a guess, so both run at once and plate wins
internal class MemberResolver(ContentIdCache cache, CharaCardResolver charaCardResolver, ITomestoneClient tomestoneClient)
{
    private readonly ContentIdCache cache = cache;
    private readonly CharaCardResolver charaCardResolver = charaCardResolver;
    private readonly ITomestoneClient tomestoneClient = tomestoneClient;

    internal IReadOnlyList<CharacterId> History(ulong contentId)
    {
        return this.cache.History(contentId);
    }

    internal string? CachedName(ulong contentId)
    {
        return this.cache.Get(contentId)?.FullName;
    }

    internal LodestoneId? LodestoneId(ulong contentId)
    {
        return this.cache.GetLodestoneId(contentId);
    }

    internal void PutLodestoneId(ulong contentId, LodestoneId lodestoneId)
    {
        this.cache.PutLodestoneId(contentId, lodestoneId);
    }

    internal async Task<ClientResponse<PfRadarError, CharacterId>> Resolve(ulong contentId, Task<string?> fullName, string? dataCenter, CancellationToken token)
    {
        var cached = this.cache.Get(contentId);
        if (cached != null)
        {
            Service.PluginLog.Info($"PF Radar: {cached} resolved from cache");
            return new(cached);
        }

        var lodestone = this.ResolveFromLodestone(contentId, fullName, dataCenter);
        await this.charaCardResolver.Resolve(contentId, token);
        cached = this.cache.Get(contentId);
        if (cached != null)
        {
            Service.PluginLog.Info($"PF Radar: {cached} resolved from adventurer plate");
            _ = this.KeepLodestoneId(contentId, cached, lodestone);
            return new(cached);
        }

        var response = await lodestone;
        token.ThrowIfCancellationRequested();
        response.OnSuccess(match =>
        {
            if (Service.GameData.GetWorldId(match.CharacterId.World) is { } worldId)
            {
                this.cache.Put(contentId, match.CharacterId.FullName, (ushort)worldId, guessed: true);
                this.cache.PutLodestoneId(contentId, match.LodestoneId);
            }
        });
        return response.Map(match => match.CharacterId);
    }

    private async Task<ClientResponse<PfRadarError, LodestoneMatch>> ResolveFromLodestone(ulong contentId, Task<string?> fullName, string? dataCenter)
    {
        // Lodestone needs the name, which may still be on its way from server
        var name = await fullName;
        if (name == null)
        {
            Service.PluginLog.Info($"PF Radar: {contentId:X} has no name for Lodestone");
            return new(PfRadarError.NameUnknown);
        }

        var response = await this.tomestoneClient.FindCharacter(name, dataCenter);
        Service.PluginLog.Info($"PF Radar: {name} from Lodestone: {response.Fold(match => $"{match.CharacterId} ({match.LodestoneId})", error => error.Message)}");
        return response.Fold(match => new ClientResponse<PfRadarError, LodestoneMatch>(match), error => new(PfRadarError.From(error)));
    }

    // Lodestone guess is only trusted when plate confirms it's the same character
    private async Task KeepLodestoneId(ulong contentId, CharacterId plate, Task<ClientResponse<PfRadarError, LodestoneMatch>> lodestone)
    {
        (await lodestone).OnSuccess(match =>
        {
            if (string.Equals(match.CharacterId.ToString(), plate.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                this.cache.PutLodestoneId(contentId, match.LodestoneId);
            }
        });
    }
}
