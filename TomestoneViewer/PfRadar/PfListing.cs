using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Lumina.Excel.Sheets;
using TomestoneViewer.Character;
using TomestoneViewer.Character.Encounter;
using TomestoneViewer.External;

namespace TomestoneViewer.PfRadar;

internal class PfListing : IDisposable
{
    private readonly CharDataFactory charDataFactory;
    private readonly MemberResolver memberResolver;
    private readonly NameResolver nameResolver;
    private readonly PlayerTrackInterface playerTrackInterface;
    private readonly CancellationTokenSource cancellation = new();
    private readonly object fetchLock = new();

    private bool logsRequested;

    internal unsafe PfListing(AgentLookingForGroup.Detailed* listing, CharDataFactory charDataFactory, MemberResolver memberResolver, NameResolver nameResolver, PlayerTrackInterface playerTrackInterface)
    {
        this.charDataFactory = charDataFactory;
        this.memberResolver = memberResolver;
        this.nameResolver = nameResolver;
        this.playerTrackInterface = playerTrackInterface;
        this.ListingId = listing->ListingId;

        var duty = Service.DataManager.GetExcelSheet<ContentFinderCondition>().GetRowOrDefault(listing->DutyId);
        this.DutyName = duty?.Name.ToString() ?? string.Empty;
        this.Location = duty == null ? null : Location.Find(new TerritoryId(duty.Value.TerritoryType.RowId));

        this.TotalSlots = Math.Min((int)listing->TotalSlots, listing->MemberContentIds.Length);
        var slots = new List<(int Slot, PfMember Member)>();
        for (var i = 0; i < this.TotalSlots; i++)
        {
            var contentId = listing->MemberContentIds[i];
            if (contentId != 0)
            {
                slots.Add((i, new PfMember(contentId, new JobId(listing->Jobs[i]))));
            }
        }

        this.Slots = slots;
        this.Members = slots.Select(slot => slot.Member).ToList();

        var dataCenter = CurrentDataCenter();
        foreach (var member in this.Members)
        {
            _ = this.ResolveAsync(member, dataCenter);
        }
    }

    public ulong ListingId { get; }

    public string DutyName { get; }

    public Location? Location { get; }

    public int TotalSlots { get; }

    public IReadOnlyList<(int Slot, PfMember Member)> Slots { get; }

    public IReadOnlyList<PfMember> Members { get; }

    public void Dispose()
    {
        this.cancellation.Cancel();
        foreach (var member in this.Members)
        {
            member.CharData?.Disable();
        }
    }

    // members still being resolved get their logs fetched once resolved
    internal void CheckAll()
    {
        this.logsRequested = true;
        foreach (var member in this.Members)
        {
            this.FetchLogs(member);
        }
    }

    private void FetchLogs(PfMember member)
    {
        // called from UI and from finished resolves
        lock (this.fetchLock)
        {
            // only listing's duty is fetched to keep request count low
            if (this.Location == null || member.CharId == null || member.CharData != null || this.cancellation.IsCancellationRequested)
            {
                return;
            }

            var contentId = member.ContentId;
            member.CharData = this.charDataFactory.Create(
                member.CharId,
                this.memberResolver.LodestoneId(contentId),
                lodestoneId => this.memberResolver.PutLodestoneId(contentId, lodestoneId));
            member.CharData.JobId = member.JobId;
        }

        member.CharData.FetchLogs(this.Location);
    }

    private async Task<string?> ResolveName(PfMember member)
    {
        member.Name ??= this.memberResolver.CachedName(member.ContentId);
        if (member.Name != null)
        {
            return member.Name;
        }

        // plate may name the member while server request is pending
        var name = await this.nameResolver.Resolve(member.ContentId, () => member.Name, this.cancellation.Token);
        member.Name ??= name;
        return member.Name;
    }

    private async Task ResolveAsync(PfMember member, string? dataCenter)
    {
        try
        {
            (await this.memberResolver.Resolve(member.ContentId, this.ResolveName(member), dataCenter, this.cancellation.Token))
                .IfSuccessOrElse(
                    characterId =>
                    {
                        member.CharId = characterId;
                        member.Name ??= characterId.FullName;
                        member.Note = this.Note(member.ContentId, characterId);

                        if (this.logsRequested)
                        {
                            this.FetchLogs(member);
                        }
                    },
                    error => Service.PluginLog.Info($"PF Radar: {member.Name ?? member.ContentId.ToString("X")} unresolved: {error.Message}"));
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Service.PluginLog.Error(ex, $"Failed to resolve PF member {member.Name}");
        }
    }

    private string Note(ulong contentId, CharacterId characterId)
    {
        var note = Service.GameData.GetWorldId(characterId.World) is { } worldId
            ? this.playerTrackInterface.GetPlayerNotes(characterId.FullName, worldId)
            : string.Empty;
        var history = this.memberResolver.History(contentId);
        if (history.Count == 0)
        {
            return note;
        }

        var previously = $"Previously known as {string.Join(", ", history.Reverse())}";
        return note == string.Empty ? previously : $"{note}\n{previously}";
    }

    private static string? CurrentDataCenter()
    {
        return Service.ObjectTable.LocalPlayer?.CurrentWorld.ValueNullable?.DataCenter.ValueNullable?.Name.ToString();
    }
}
