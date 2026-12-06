using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Newtonsoft.Json;
using TomestoneViewer.Character;
using TomestoneViewer.Character.Client.TomestoneClient;

namespace TomestoneViewer.PfRadar;

internal class ContentIdCache
{
    private readonly string path;
    private readonly object saveLock = new();

    private ConcurrentDictionary<ulong, Entry> cache = new();
    private bool dirty;

    internal ContentIdCache(string path)
    {
        this.path = path;
        this.Load();
    }

    // content id survives renames and world transfers, so it's the identity and older names are kept as history
    internal record Entry(string Name, ushort WorldId, IReadOnlyList<NameWorld>? History = null, uint? LodestoneId = null, bool Guessed = false);

    internal record NameWorld(string Name, ushort WorldId);

    // guessed entries come from Lodestone name search, first exact sighting replaces them as a correction, not a rename
    internal void Put(ulong contentId, string name, ushort worldId, bool guessed = false)
    {
        if (contentId == 0 || CharacterId.FromFullName(name, string.Empty) == null || Service.GameData.GetWorldName(worldId) == null)
        {
            return;
        }

        if (!this.cache.TryGetValue(contentId, out var previous) || (previous.Guessed && !guessed))
        {
            this.cache[contentId] = new Entry(name, worldId, Guessed: guessed);
            this.dirty = true;
        }
        else if (previous.Name != name || previous.WorldId != worldId)
        {
            Service.PluginLog.Info($"PF Radar: {contentId:X} renamed {previous.Name}@{previous.WorldId} -> {name}@{worldId}");
            var history = (previous.History ?? []).Append(new NameWorld(previous.Name, previous.WorldId)).ToList();
            this.cache[contentId] = previous with { Name = name, WorldId = worldId, History = history };
            this.dirty = true;
        }
    }

    internal CharacterId? Get(ulong contentId)
    {
        return this.cache.TryGetValue(contentId, out var entry) ? ToCharacterId(entry.Name, entry.WorldId) : null;
    }

    // lodestone id never changes, so it stays valid across renames
    internal void PutLodestoneId(ulong contentId, LodestoneId lodestoneId)
    {
        if (this.cache.TryGetValue(contentId, out var entry) && entry.LodestoneId != lodestoneId.Id)
        {
            this.cache[contentId] = entry with { LodestoneId = lodestoneId.Id };
            this.dirty = true;
        }
    }

    internal LodestoneId? GetLodestoneId(ulong contentId)
    {
        return this.cache.TryGetValue(contentId, out var entry) && entry.LodestoneId is { } id ? new LodestoneId(id) : null;
    }

    internal IReadOnlyList<CharacterId> History(ulong contentId)
    {
        if (!this.cache.TryGetValue(contentId, out var entry) || entry.History == null)
        {
            return [];
        }

        return entry.History
            .Select(previous => ToCharacterId(previous.Name, previous.WorldId))
            .OfType<CharacterId>()
            .ToList();
    }

    internal void SaveIfDirty()
    {
        if (!this.dirty)
        {
            return;
        }

        this.dirty = false;
        lock (this.saveLock)
        {
            try
            {
                var tempPath = this.path + ".tmp";
                File.WriteAllText(tempPath, JsonConvert.SerializeObject(new Dictionary<ulong, Entry>(this.cache)));
                File.Move(tempPath, this.path, true);
            }
            catch (Exception ex)
            {
                Service.PluginLog.Error(ex, "Failed to save content id cache");
            }
        }
    }

    private void Load()
    {
        try
        {
            if (File.Exists(this.path))
            {
                var loaded = JsonConvert.DeserializeObject<Dictionary<ulong, Entry>>(File.ReadAllText(this.path));
                this.cache = new(loaded ?? []);
            }
        }
        catch (Exception ex)
        {
            Service.PluginLog.Error(ex, "Failed to read content id cache");
        }
    }

    private static CharacterId? ToCharacterId(string name, ushort worldId)
    {
        var world = Service.GameData.GetWorldName(worldId);
        return world == null ? null : CharacterId.FromFullName(name, world);
    }
}
