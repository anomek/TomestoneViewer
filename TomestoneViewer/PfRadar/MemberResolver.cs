using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using TomestoneViewer.Character;
using TomestoneViewer.Character.Client;
using TomestoneViewer.Character.Client.TomestoneClient;

namespace TomestoneViewer.PfRadar;

// cache is free, plate costs a server request so it's only asked for unknown members
internal class MemberResolver(ContentIdCache cache, CharaCardResolver charaCardResolver)
{
    private readonly ContentIdCache cache = cache;
    private readonly CharaCardResolver charaCardResolver = charaCardResolver;

    internal IReadOnlyList<CharacterId> History(ulong contentId)
    {
        return this.cache.History(contentId);
    }

    internal LodestoneId? LodestoneId(ulong contentId)
    {
        return this.cache.GetLodestoneId(contentId);
    }

    internal void PutLodestoneId(ulong contentId, LodestoneId lodestoneId)
    {
        this.cache.PutLodestoneId(contentId, lodestoneId);
    }

    internal async Task<ClientResponse<PfRadarError, CharacterId>> Resolve(ulong contentId, CancellationToken token)
    {
        var cached = this.cache.Get(contentId);
        if (cached != null)
        {
            Service.PluginLog.Info($"PF Radar: {cached} resolved from cache");
            return new(cached);
        }

        await this.charaCardResolver.Resolve(contentId, token);
        cached = this.cache.Get(contentId);
        if (cached != null)
        {
            Service.PluginLog.Info($"PF Radar: {cached} resolved from adventurer plate");
            return new(cached);
        }

        return new(PfRadarError.PlateUnavailable);
    }
}
