using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using TomestoneViewer.Character.Client;
using TomestoneViewer.Character.Client.FFLogsClient;
using TomestoneViewer.Character.Client.TomestoneClient;
using TomestoneViewer.Character.Encounter;
using TomestoneViewer.External;

namespace TomestoneViewer.Character;

internal class CharDataLoader
{
    private readonly CharacterId characterId;
    private readonly IReadOnlyDictionary<Location, EncounterData> encounterData;
    private readonly CancelableTomestoneClient tomestoneClient;
    private readonly CancelableFFLogsClient fflogsClient;
    private readonly PlayerTrackInterface playerTrackInterface;
    private readonly Action<LodestoneId>? onLodestoneId;

    private LodestoneId? lodestoneId;
    private TomestoneClientError? tomestoneLoadError;

    internal CharDataLoader(CharacterId characterId, ITomestoneClient tomestoneClient, IFFLogsClient fflogsClient, PlayerTrackInterface playerTrackInterface, LodestoneId? lodestoneId = null, Action<LodestoneId>? onLodestoneId = null)
    {
        this.characterId = characterId;
        this.encounterData = Location.All()
            .ToDictionary(location => location, _ => new EncounterData())
            .AsReadOnly();
        this.tomestoneClient = new CancelableTomestoneClient(tomestoneClient);
        this.fflogsClient = new CancelableFFLogsClient(fflogsClient);
        this.playerTrackInterface = playerTrackInterface;
        this.lodestoneId = lodestoneId;
        this.onLodestoneId = onLodestoneId;
    }

    internal string PlayerTrackComment { get; private set; } = string.Empty;

    internal CharacterId? MainCharacterId { get; private set; }

    internal LodestoneId? LodestoneId => this.lodestoneId;

    internal TomestoneClientError? GenericTomestoneError => this.tomestoneLoadError;

    internal IReadOnlyDictionary<Location, EncounterData> EncounterData => this.encounterData;

    internal void Cancel()
    {
        this.tomestoneClient.Cancel();
        this.fflogsClient.Cancel();
    }

    internal async Task Load(Location? selectedLocation)
    {
        // error from previous load would otherwise stick even if this load succeeds
        this.tomestoneLoadError = null;

        var worldId = Service.GameData.GetWorldId(this.characterId.World);
        if (worldId.HasValue)
        {
            this.PlayerTrackComment = this.playerTrackInterface.GetPlayerNotes(this.characterId.FullName, worldId.Value);
        }

        if (this.lodestoneId == null)
        {
            (await this.tomestoneClient.FetchLodestoneId(this.characterId))
                .IfSuccessOrElse(
                lodestoneId =>
                {
                    this.lodestoneId = lodestoneId;
                    this.onLodestoneId?.Invoke(lodestoneId);
                },
                error => this.tomestoneLoadError = error);
        }

        if (this.lodestoneId == null)
        {
            return;
        }

        var summary = (await this.tomestoneClient.FetchCharacterSummary(this.lodestoneId))
            .Fold(
            summaryResponse => summaryResponse,
            error =>
            {
                if (error.CanIgnore)
                {
                    return CharacterSummary.Empty();
                }
                else
                {
                    this.tomestoneLoadError = error;
                    return null;
                }
            });

        if (summary == null)
        {
            return;
        }

        this.MainCharacterId = summary.MainCharacter;

        await Task.WhenAll(
            (selectedLocation == null ? Location.All() : [selectedLocation])
            .Select(this.FetchForLocation(summary)));
    }

    private Func<Location, Task> FetchForLocation(CharacterSummary summary)
    {
        return async location =>
        {
            try
            {
                await this.FetchTomestoneForLocation(summary, location);
            }
            catch (Exception ex)
            {
                Service.PluginLog.Error(ex, $"Failed to fetch tomestone data for {this.characterId} on {location.DisplayName}");
                this.encounterData[location].Tomestone.Load(TomestoneClientError.InternalError);
            }

            try
            {
                await this.FetchFFLogsForLocation(location);
            }
            catch (Exception ex)
            {
                Service.PluginLog.Error(ex, $"Failed to fetch fflogs data for {this.characterId} on {location.DisplayName}");
                this.encounterData[location].FFLogs.Load(FFLogsClientError.InternalError);
            }

            try
            {
                await this.FetchLastMechanicForLocation(location);
            }
            catch (Exception ex)
            {
                Service.PluginLog.Error(ex, $"Failed to fetch last mechanic for {this.characterId} on {location.DisplayName}");
            }
        };
    }

    // prog is already displayed at this point, last mechanic is added once (if ever) the slow progress graph responds
    private async Task FetchLastMechanicForLocation(Location location)
    {
        if (this.lodestoneId == null
            || !Service.Configuration.ShowLastMechanic
            || this.encounterData[location].Tomestone.Data?.Progress == null)
        {
            return;
        }

        (await this.tomestoneClient.FetchLastMechanic(this.lodestoneId, location.Tomestone))
            .IfSuccessOrElse(
            lastMechanic =>
            {
                if (lastMechanic != null && this.encounterData[location].Tomestone.Data is { Progress: not null } data)
                {
                    this.encounterData[location].Tomestone.Load(data.WithLastSeenMechanic(lastMechanic));
                }
            },
            error => { });
    }

    private async Task FetchFFLogsForLocation(Location location)
    {
        if (this.lodestoneId != null &&
           (this.encounterData[location].Tomestone.Data is not { } data || data.Cleared))
        {
            var results = new List<ClientResponse<FFLogsClientError, FFLogsEncounterData>>();
            foreach (var zone in location.FFLogs.Zones)
            {
                results.Add(await this.fflogsClient.FetchEncounter(this.lodestoneId, zone, CancellationToken.None));
            }

            this.ApplyFFLogs(results, location, true);
        }

        return;
    }

    private async Task FetchTomestoneForLocation(CharacterSummary summary, Location location)
    {
        if (this.lodestoneId == null)
        {
            return;
        }

        if (summary.TryGet(location.Tomestone.LocationId, out var encounterProgress))
        {
            this.encounterData[location].Tomestone.Load(encounterProgress);
            if (!encounterProgress.Cleared)
            {
                await this.tomestoneClient
                    .FetchEncounter(this.lodestoneId, location.Tomestone)
                    .ContinueWith(t => this.ApplyTomestone(t.Result, location, false));
            }
        }
        else
        {
            await this.tomestoneClient
                .FetchEncounter(this.lodestoneId, location.Tomestone)
                .ContinueWith(t => this.ApplyTomestone(t.Result, location, true));
        }
    }

    private void ApplyTomestone(ClientResponse<TomestoneClientError, TomestoneEncounterData> encounterProgressResponse, Location location, bool applyErrors)
    {
        encounterProgressResponse.IfSuccessOrElse(
            encounterProgress => this.encounterData[location].Tomestone.Load(encounterProgress),
            error =>
            {
                if (applyErrors)
                {
                    this.encounterData[location].Tomestone.Load(error);
                }
            });
    }

    private void ApplyFFLogs(IReadOnlyList<ClientResponse<FFLogsClientError, FFLogsEncounterData>> encounterProgressResponse, Location location, bool applyErrors)
    {
        ClientResponse<FFLogsClientError, FFLogsEncounterData>.Collate(encounterProgressResponse)
            .IfSuccessOrElse(
            encounterProgress => this.encounterData[location].FFLogs.Load(FFLogsEncounterData.Compile(encounterProgress)),
            error =>
            {
                if (applyErrors)
                {
                    this.encounterData[location].FFLogs.Load(error);
                }
            });
    }
}
