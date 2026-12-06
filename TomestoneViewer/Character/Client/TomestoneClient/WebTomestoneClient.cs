using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

using NetStone;
using NetStone.Model.Parseables.Search.Character;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TomestoneViewer.Character.Encounter;

namespace TomestoneViewer.Character.Client.TomestoneClient;

internal partial class WebTomestoneClient : ITomestoneClient
{
    private static readonly string TOMESTONE_URL = "https://tomestone.gg";

    private readonly LowLevelTomestoneClient client = new();
    private readonly SyncValue<LodestoneClient> lodestoneClient = new(() => LodestoneClient.GetClientAsync());

    internal WebTomestoneClient()
    {
        var ignore = this.lodestoneClient.Get();
    }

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

        return await (await this.client.GetDynamic(url, "characterPageContent", TomestoneClientError.CharacterActivityStreamDisabled))
            .FlatMapAsync<TomestoneEncounterData>(async encounterResponse =>
            {
                var progressGraph = await this.FetchProgressGraph(encounterResponse);
                return this.ParseEncounter(encounterResponse, progressGraph);
            });
    }

    public async Task<ClientResponse<TomestoneClientError, LodestoneId>> FetchLodestoneId(CharacterId characterId)
    {
        Service.PluginLog.Info($"WebTomestoneClient.FetchLodestoneId {characterId}");
        try
        {
            CharacterSearchEntry? character = null;
            var page = 1;
            while (character == null)
            {
                var response = await (await this.lodestoneClient.Get())
                    .SearchCharacter(new() { CharacterName = characterId.FullName, World = characterId.World }, page++);
                if (response == null)
                {
                    return new(TomestoneClientError.EmptyLodestoneResponse);
                }

                character = response.Results
                    .FirstOrDefault(entry => string.Equals(entry.Name, characterId.FullName, StringComparison.OrdinalIgnoreCase));

                if (!response.HasResults || (character == null && response.NumPages <= response.CurrentPage))
                {
                    return new(TomestoneClientError.CharacterDoesNotExist);
                }
            }

            var idStr = (string?)character.Id;
            if (idStr == null)
            {
                return new(TomestoneClientError.ServerResponseError);
            }

            return new(new LodestoneId(uint.Parse(idStr)));
        }
        catch (HttpRequestException ex)
        {
            Service.PluginLog.Error($"Exception while fetching lodestone id for character {characterId}", ex);
            return new(TomestoneClientError.LodestoneClientError);
        }
    }

    public async Task<ClientResponse<TomestoneClientError, LodestoneMatch>> FindCharacter(string fullName, string? dataCenter)
    {
        Service.PluginLog.Info($"WebTomestoneClient.FindCharacter {fullName} {dataCenter}");
        try
        {
            var matches = await this.SearchExactName(fullName, dataCenter);

            // data center travelers are not listed under the current data center
            if (matches.Count == 0 && dataCenter != null)
            {
                matches = await this.SearchExactName(fullName, null);
            }

            if (matches.Count == 0)
            {
                return new(TomestoneClientError.CharacterDoesNotExist);
            }

            if (matches.Count > 1)
            {
                return new(TomestoneClientError.CharacterAmbiguous);
            }

            // search entry doesn't expose world, character page does
            var character = await matches[0].GetCharacter();
            var world = character?.Server.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            var characterId = world == null ? null : CharacterId.FromFullName(fullName, world);
            if (characterId == null || !uint.TryParse(matches[0].Id, out var lodestoneId))
            {
                return new(TomestoneClientError.ServerResponseError);
            }

            return new(new LodestoneMatch(characterId, new LodestoneId(lodestoneId)));
        }
        catch (HttpRequestException ex)
        {
            Service.PluginLog.Error(ex, $"Exception while searching lodestone for character {fullName}");
            return new(TomestoneClientError.LodestoneClientError);
        }
    }

    private async Task<List<CharacterSearchEntry>> SearchExactName(string fullName, string? dataCenter)
    {
        var matches = new List<CharacterSearchEntry>();
        var page = 1;
        while (true)
        {
            var response = await (await this.lodestoneClient.Get())
                .SearchCharacter(new() { CharacterName = fullName, DataCenter = dataCenter ?? string.Empty }, page++);
            if (response == null || !response.HasResults)
            {
                return matches;
            }

            matches.AddRange(response.Results.Where(entry => string.Equals(entry.Name, fullName, StringComparison.OrdinalIgnoreCase)));
            if (response.NumPages <= response.CurrentPage)
            {
                return matches;
            }
        }
    }

    private async Task<dynamic?> FetchProgressGraph(dynamic? encounterResponse)
    {
        var url = encounterResponse?.props.characterPageContent.activities.progressionGraphUrl;
        if (url == null)
        {
            Service.PluginLog.Debug("url for graph is null, skipping");
            return null;
        }
        else
        {
            Service.PluginLog.Debug($"fetching progress graph from {url}");
            return (await (await this.client.GetDirect($"{TOMESTONE_URL}{url}"))
                .FlatMap<HttpResponseMessage>(response => response.IsSuccessStatusCode ? new(response) : new(TomestoneClientError.ServerResponseError))
                .MapAsync(async response => JsonConvert.DeserializeObject(await response.Content.ReadAsStringAsync())))
                .Fold(response => response, error => null);
        }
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

    private ClientResponse<TomestoneClientError, TomestoneEncounterData> ParseEncounter(dynamic? response, dynamic? progressGraph)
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
            return new(TomestoneEncounterData.EncounterInProgress(new ProgPoint(lockouts, this.ParseLastMechanic(progressGraph))));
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
