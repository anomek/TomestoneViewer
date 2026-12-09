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
    private readonly PlayerTrackInterface playerTrackInterface;
    private readonly CancellationTokenSource cancellation = new();
    private readonly object fetchLock = new();

    internal unsafe PfListing(AgentLookingForGroup.Detailed* listing, CharDataFactory charDataFactory, MemberResolver memberResolver, PlayerTrackInterface playerTrackInterface)
    {
        this.charDataFactory = charDataFactory;
        this.memberResolver = memberResolver;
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

        foreach (var member in this.Members)
        {
            _ = this.ResolveAsync(member);
        }
    }

    public ulong ListingId { get; }

    public string DutyName { get; }

    public Location? Location { get; }

    public int TotalSlots { get; }

    public IReadOnlyList<(int Slot, PfMember Member)> Slots { get; }

    public IReadOnlyList<PfMember> Members { get; }

    public bool LogsRequested { get; private set; }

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
        this.LogsRequested = true;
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

    private async Task ResolveAsync(PfMember member)
    {
        try
        {
            (await this.memberResolver.Resolve(member.ContentId, this.cancellation.Token))
                .IfSuccessOrElse(
                    characterId =>
                    {
                        member.CharId = characterId;
                        member.Name = characterId.FullName;
                        member.Note = this.Note(member.ContentId, characterId);

                        if (this.LogsRequested)
                        {
                            this.FetchLogs(member);
                        }
                    },
                    error =>
                    {
                        Service.PluginLog.Info($"PF Radar: {member.ContentId:X} unresolved: {error.Message}");
                        member.ResolveError = error;
                    });
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Service.PluginLog.Error(ex, $"Failed to resolve PF member {member.Name}");
            member.ResolveError = PfRadarError.ResolveFailed;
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
}
