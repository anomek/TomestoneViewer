using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Dalamud.Game.Chat;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.Game.Network;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace TomestoneViewer.PfRadar;

// PF listing has no member worlds, plate response has; responses to own requests are swallowed so no window opens
internal class CharaCardResolver : IDisposable
{
    // log messages for hidden or unavailable plates
    private const uint PlateErrorFirst = 5855;
    private const uint PlateErrorLast = 5860;

    // gap after previous reply, same as PassportCheckerReborn uses
    private static readonly TimeSpan RequestSpacing = TimeSpan.FromMilliseconds(900);
    private static readonly TimeSpan ResponseTimeout = TimeSpan.FromSeconds(5);

    // late responses must be swallowed too, or a plate pops up out of nowhere
    private static readonly TimeSpan SuppressWindow = TimeSpan.FromSeconds(30);

    private readonly ContentIdCache cache;
    private readonly Hook<OpenCharaCardForPacketDelegate> openForPacketHook;
    private readonly ConcurrentDictionary<ulong, (TaskCompletionSource Response, DateTime Expiry)> pending = new();
    private readonly SemaphoreSlim queue = new(1, 1);

    private DateTime lastFinished = DateTime.MinValue;
    private ulong inFlight;

    internal unsafe CharaCardResolver(ContentIdCache cache)
    {
        this.cache = cache;
        this.openForPacketHook = Service.GameInteropProvider.HookFromAddress<OpenCharaCardForPacketDelegate>(
            (nint)AgentCharaCard.MemberFunctionPointers.OpenCharaCardForPacket,
            this.OnOpenForPacket);
        this.openForPacketHook.Enable();

        Service.ChatGui.LogMessage += this.OnLogMessage;
    }

    // ClientStructs delegate is internal
    private unsafe delegate void OpenCharaCardForPacketDelegate(AgentCharaCard* agent, CharaCardPacket* packet, bool a3);

    public void Dispose()
    {
        Service.ChatGui.LogMessage -= this.OnLogMessage;
        this.openForPacketHook.Dispose();
    }

    internal async Task Resolve(ulong contentId, CancellationToken token)
    {
        await this.queue.WaitAsync(token);
        try
        {
            var wait = this.lastFinished + RequestSpacing - DateTime.Now;
            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait, token);
            }

            this.RemoveExpired();
            var response = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            this.pending[contentId] = (response, DateTime.Now + SuppressWindow);
            this.inFlight = contentId;
            await Service.Framework.RunOnFrameworkThread(() => Request(contentId));

            // private or missing plate is reported by log message, timeout covers no reply at all
            await Task.WhenAny(response.Task, Task.Delay(ResponseTimeout, token));
        }
        finally
        {
            this.lastFinished = DateTime.Now;
            this.inFlight = 0;
            this.queue.Release();
        }
    }

    private static unsafe void Request(ulong contentId)
    {
        CharaCard.Instance()->RequestCharaCardForContentId(contentId);
    }

    private void RemoveExpired()
    {
        foreach (var expired in this.pending.Where(entry => entry.Value.Expiry < DateTime.Now).ToList())
        {
            this.pending.TryRemove(expired.Key, out _);
        }
    }

    // plate errors for own requests would beep and flash on screen while browsing listings
    private void OnLogMessage(ILogMessage message)
    {
        if (message.LogMessageId is < PlateErrorFirst or > PlateErrorLast || !this.pending.Values.Any(request => request.Expiry > DateTime.Now))
        {
            return;
        }

        Service.PluginLog.Info($"PF Radar: suppressed plate error {message.LogMessageId}");
        message.PreventOriginal();

        // no plate will arrive, don't hold the queue until timeout
        if (this.pending.TryGetValue(this.inFlight, out var request))
        {
            request.Response.TrySetResult();
        }
    }

    // name is sometimes preceded by icon glyphs
    private static string CleanName(string name)
    {
        return name[name.TakeWhile(c => !char.IsLetter(c)).Count()..].Trim();
    }

    private unsafe void OnOpenForPacket(AgentCharaCard* agent, CharaCardPacket* packet, bool a3)
    {
        try
        {
            if (packet != null && this.pending.TryRemove(packet->ContentId, out var request))
            {
                this.cache.Put(packet->ContentId, CleanName(packet->NameString), packet->WorldId);
                request.Response.TrySetResult();
                return;
            }
        }
        catch (Exception ex)
        {
            Service.PluginLog.Error(ex, "Failed to process adventurer plate");
        }

        this.openForPacketHook.Original(agent, packet, a3);
    }
}
