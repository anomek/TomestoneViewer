using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TomestoneViewer.Character.Encounter;

namespace TomestoneViewer.Character.Client.TomestoneClient;

internal partial class WebTomestoneClient : ITomestoneClient
{
    private static readonly string TOMESTONE_URL = "https://tomestone.gg";

    private readonly LowLevelTomestoneClient client = new();

    public async Task<ClientResponse<TomestoneClientError, CharacterSummary>> FetchCharacterSummary(LodestoneId lodestoneId)
    {
        Service.PluginLog.Info($"WebTomestoneClient.FetchCharacterSummary {lodestoneId}");
        return (await this.client.GetDynamic($"{TOMESTONE_URL}/character/{lodestoneId}/dummy", "headerEncounters,mainCharacter", TomestoneClientError.CharacterTomestoneDisabled))
            .FlatMap(this.ParseCharacterSummary);
    }

    public async Task<ClientResponse<TomestoneClientError, TomestoneEncounterData>> FetchEncounter(LodestoneId lodestoneId, TomestoneLocation location)
    {
        Service.PluginLog.Info($"WebTomestoneClient.FetchEncounter {lodestoneId} {location.EncounterQueryParam}");
        var url = $"{TOMESTONE_URL}/character/{lodestoneId}/dummy/activity?"
            + $"expansion={location.ExpansionQueryParam}&category={location.Category.CategoryQueryParam}&zone={location.Category.ZoneQueryParam}"
            + $"&encounter={location.EncounterQueryParam}&sortType=firstKillTime";

        return (await this.client.GetDynamic(url, "characterPageContent", TomestoneClientError.CharacterActivityStreamDisabled))
            .FlatMap(this.ParseEncounter);
    }

    public async Task<ClientResponse<TomestoneClientError, string?>> FetchLastMechanic(LodestoneId lodestoneId, TomestoneLocation location)
    {
        Service.PluginLog.Info($"WebTomestoneClient.FetchLastMechanic {lodestoneId} {location.EncounterQueryParam}");
        var url = $"{TOMESTONE_URL}/character/progress-graph/{lodestoneId}/{location.LocationId}";
        return await (await this.client.GetDirect(url))
            .FlatMapAsync<string?>(async response =>
            {
                using (response)
                {
                    if (!response.IsSuccessStatusCode)
                    {
                        Service.PluginLog.Warning($"Progress graph {url} returned {(int)response.StatusCode}");
                        return new(TomestoneClientError.ProgressGraphUnavailable);
                    }

                    object? graph = JsonConvert.DeserializeObject(await response.Content.ReadAsStringAsync());
                    return new(this.ParseLastMechanic(graph));
                }
            });
    }

    public async Task<ClientResponse<TomestoneClientError, LodestoneId>> FetchLodestoneId(CharacterId characterId)
    {
        Service.PluginLog.Info($"WebTomestoneClient.FetchLodestoneId {characterId}");
        var url = $"{TOMESTONE_URL}/character-name/{Uri.EscapeDataString(characterId.World)}/{Uri.EscapeDataString(characterId.FullName)}";
        return (await this.client.GetDirect(url))
            .FlatMap(response =>
            {
                using (response)
                {
                    return this.ParseLodestoneIdResponse(characterId, response);
                }
            });
    }

    // tomestone resolves name and world itself and redirects to /character/{lodestoneId}/{slug}
    private ClientResponse<TomestoneClientError, LodestoneId> ParseLodestoneIdResponse(CharacterId characterId, HttpResponseMessage response)
    {
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return new(TomestoneClientError.CharacterDoesNotExist);
        }

        if (response.StatusCode != HttpStatusCode.Found)
        {
            Service.PluginLog.Error($"Failed to fetch lodestone id for {characterId}: unexpected status {response.StatusCode}");
            return new(TomestoneClientError.ServerResponseError);
        }

        var location = response.Headers.Location?.ToString();
        var match = location == null ? null : LocationRegex().Match(location);
        if (match == null || !match.Success || !uint.TryParse(match.Groups[1].Value, out var lodestoneId))
        {
            Service.PluginLog.Error($"Failed to fetch lodestone id for {characterId}: unexpected redirect to {location}");
            return new(TomestoneClientError.ServerResponseError);
        }

        return new(new LodestoneId(lodestoneId));
    }

    private ClientResponse<TomestoneClientError, CharacterSummary> ParseCharacterSummary(dynamic? response)
    {
        if (response == null)
        {
            Service.PluginLog.Error($"Failed to parse character summary: response is null");
            return new(TomestoneClientError.ServerResponseError);
        }

        var headerEncounters = response.props.headerEncounters;
        if (headerEncounters == null)
        {
            return new(TomestoneClientError.CharacterTomestoneDisabled);
        }

        var ultimates = (headerEncounters?.latestExpansion?.ultimate as JArray) ?? new JArray();

        // hardcoding [2] as current tier (we should make it more explicit somewhere
        var savageTiers = headerEncounters?.latestExpansion?.savage as JArray;
        var savages = ((savageTiers != null && savageTiers.Count > 2 ? savageTiers[2]?["encounters"] : null) as JArray) ?? new JArray();

        // mutating ultimates, very dirty
        ultimates.Merge(savages);

        Dictionary<TomestoneLocationId, TomestoneEncounterData> summary = [];

        foreach (dynamic encounter in ultimates)
        {
            var id = new TomestoneLocationId((int)encounter.id);
            if (encounter.achievement != null)
            {
                summary[id] = TomestoneEncounterData.EncounterCleared(new EncounterClear(
                    ParseDateTime(encounter.achievement.completedAt),
                    encounter.achievement.completionWeek.ToString()));
            }
            else if (encounter.activity != null)
            {
                summary[id] = TomestoneEncounterData.EncounterCleared(new EncounterClear(null, null));
            }
        }

        var allUltimateProgressionTargets = headerEncounters?.allUltimateProgressionTargets;
        if (allUltimateProgressionTargets != null)
        {
            Service.PluginLog.Info($"targets: {allUltimateProgressionTargets}");
            foreach (var ultimateContainer in allUltimateProgressionTargets)
            {
                dynamic? ultimate = null;
                foreach (var child in ultimateContainer.Children())
                {
                    ultimate = child;
                }

                if (ultimate == null)
                {
                    continue;
                }

                Service.PluginLog.Info($"ultimate: {ultimate}");
                var id = new TomestoneLocationId((int)ultimate.encounter.id);
                if (!summary.ContainsKey(id))
                {
                    Service.PluginLog.Info($"prog point: {ultimate.percent.ToString()}");

                    summary[id] = TomestoneEncounterData.EncounterInProgress(new ProgPoint(
                        [new ProgPoint.Lockout(
                        ProgPoint.Percent.From(ultimate.percent.ToString()),
                        null,
                        JobId.Empty)],
                        null));
                }
            }
        }

        var mainCharacter = response.props.mainCharacter;
        CharacterId? mainCharacterId = null;
        if (mainCharacter != null)
        {
            Service.PluginLog.Info($"Found main character {mainCharacter}");
            mainCharacterId = CharacterId.FromFullName(mainCharacter.name.ToString(), mainCharacter.serverName.ToString());
            Service.PluginLog.Info($"Found main character {mainCharacterId}");
        }

        return new(new CharacterSummary(summary, mainCharacterId));
    }

    private ClientResponse<TomestoneClientError, TomestoneEncounterData> ParseEncounter(dynamic? response)
    {
        if (response == null)
        {
            Service.PluginLog.Error($"Failed to parse encounter: response is null");
            return new(TomestoneClientError.ServerResponseError);
        }

        var activities = response.props.characterPageContent.activities.activities;
        if (activities == null)
        {
            return new(TomestoneClientError.CharacterActivityStreamDisabled);
        }

        var paginator = activities.activities?.paginator;
        if (paginator == null)
        {
            return new(TomestoneEncounterData.EncounterNotStarted());
        }

        var data = paginator.data;
        if (data == null)
        {
            Service.PluginLog.Error($"Failed to parse encounter: data is null");
            return new(TomestoneClientError.ServerResponseError);
        }

        List<ProgPoint.Lockout> lockouts = [];
        foreach (var activity in data)
        {
            if (activity.activity.killsCount > 0)
            {
                return new(TomestoneEncounterData.EncounterCleared(new EncounterClear(
                    ParseDateTime(activity.activity.endTime),
                    null)));
            }
            else
            {
                var dateTime = ParseDateTime(activity.activity.endTime);
                var lockout = new ProgPoint.Lockout(
                    ProgPoint.Percent.From(activity.activity.bestPercent.ToString()),
                    dateTime == null ? null : DateOnly.FromDateTime(dateTime),
                    new JobId((uint)activity.activity.displayCharacterJobOrSpec.id));
                if (lockouts.Count == 0 || !lockouts[^1].Equals(lockout))
                {
                    lockouts.Add(lockout);
                }
            }

            if (lockouts.Count >= 5)
            {
                break;
            }
        }

        if (lockouts.Count > 0)
        {
            return new(TomestoneEncounterData.EncounterInProgress(new ProgPoint(lockouts, null)));
        }
        else
        {
            return new(TomestoneEncounterData.EncounterNotStarted());
        }
    }

    private string? ParseLastMechanic(dynamic? progressGraph)
    {
        var graph = progressGraph?.data.graph;
        if (graph == null)
        {
            return null;
        }

        var best = 0;
        string? lastMechanic = null;
        foreach (var point in graph)
        {
            if (point.duration > best && point.mechanic != null)
            {
                best = point.duration;
                var suffix = point.mechanic.number > 1
                    ? $" #{point.mechanic.number}"
                    : string.Empty;
                lastMechanic = $"{point.mechanic.name}{suffix}";
            }
        }

        if (lastMechanic != null)
        {
            Service.PluginLog.Debug($"Found last mechanic: {lastMechanic}");
        }

        return lastMechanic;
    }

    private static DateTime? ParseDateTime(object value)
    {
        var stringValue = value?.ToString();
        if (stringValue == null)
        {
            return null;
        }

        try
        {
            // FIXME: figure out if this is local datetime or what
            return DateTime.ParseExact(stringValue, ["yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm:ss.fff"], CultureInfo.InvariantCulture);
        }
        catch (FormatException ex)
        {
            Service.PluginLog.Error($"Failed to parse {stringValue}: {ex.Message}");
            return null;
        }
    }

    [GeneratedRegex("https://tomestone.gg/character/([0-9]+)/")]
    private static partial Regex LocationRegex();
}
