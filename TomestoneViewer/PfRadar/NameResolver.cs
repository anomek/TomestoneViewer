using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace TomestoneViewer.PfRadar;

// game sends a name request only while none is in flight, the flag is cleared by any reply or after 5s;
// replies, including empty ones for names server won't reveal, all go through SetNameForContentId
internal unsafe class NameResolver : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ReplyTimeout = TimeSpan.FromSeconds(5);

    private readonly ConcurrentDictionary<ulong, Request> pending = new();
    private readonly Hook<SetNameForContentIdDelegate> setNameHook;

    internal NameResolver()
    {
        this.setNameHook = Service.GameInteropProvider.HookFromAddress<SetNameForContentIdDelegate>(
            (nint)NameCache.MemberFunctionPointers.SetNameForContentId,
            this.OnSetName);
        this.setNameHook.Enable();
    }

    // ClientStructs delegate is internal
    private delegate void SetNameForContentIdDelegate(NameCache* nameCache, ulong contentId, byte* name);

    public void Dispose()
    {
        this.setNameHook.Dispose();
    }

    internal Task<string?> Resolve(ulong contentId, Func<string?> knownName, CancellationToken token)
    {
        var request = new Request(new(TaskCreationOptions.RunContinuationsAsynchronously), knownName, DateTime.Now + Timeout);
        token.Register(() =>
        {
            this.pending.TryRemove(contentId, out _);
            request.Response.TrySetCanceled();
        });
        this.pending[contentId] = request;
        return request.Response.Task;
    }

    // framework thread only
    internal void Tick()
    {
        if (this.pending.IsEmpty)
        {
            return;
        }

        foreach (var (contentId, request) in this.pending)
        {
            if (request.KnownName() is { } known)
            {
                this.Complete(contentId, known, "known");
            }
            else if (request.Deadline < DateTime.Now)
            {
                this.Complete(contentId, null, "deadline");
            }
            else if (request.RequestedAt + ReplyTimeout < DateTime.Now)
            {
                this.Complete(contentId, null, "timeout");
            }
        }

        var nameCache = NameCache.Instance();
        if (nameCache->IsRequestingName)
        {
            return;
        }

        var next = this.pending.FirstOrDefault(entry => entry.Value.RequestedAt == null);
        if (next.Value == null)
        {
            return;
        }

        next.Value.RequestedAt = DateTime.Now;
        var name = nameCache->GetNameByContentId(next.Key).ToString();
        if (!string.IsNullOrEmpty(name))
        {
            this.Complete(next.Key, name, "cache");
        }
        else if (!nameCache->IsRequestingName)
        {
            // empty entry is cached, game won't ask server again
            this.Complete(next.Key, null, "cached empty reply");
        }
        else
        {
            Service.PluginLog.Info($"PF Radar: requested name of {next.Key:X}");
        }
    }

    private void OnSetName(NameCache* nameCache, ulong contentId, byte* name)
    {
        this.setNameHook.Original(nameCache, contentId, name);
        try
        {
            if (this.pending.ContainsKey(contentId))
            {
                var value = Marshal.PtrToStringUTF8((nint)name);
                this.Complete(contentId, string.IsNullOrEmpty(value) ? null : value, "server");
            }
        }
        catch (Exception ex)
        {
            Service.PluginLog.Error(ex, "Failed to process name reply");
        }
    }

    private void Complete(ulong contentId, string? name, string source)
    {
        if (this.pending.TryRemove(contentId, out var request))
        {
            Service.PluginLog.Info($"PF Radar: name of {contentId:X} from {source}: {name ?? "none"}");
            request.Response.TrySetResult(name);
        }
    }

    private class Request(TaskCompletionSource<string?> response, Func<string?> knownName, DateTime deadline)
    {
        public TaskCompletionSource<string?> Response { get; } = response;

        public Func<string?> KnownName { get; } = knownName;

        public DateTime Deadline { get; } = deadline;

        public DateTime? RequestedAt { get; set; }
    }
}
