using System.Collections.Generic;
using System.Diagnostics.Metrics;
using System.Linq;

using TomestoneViewer.Character.Encounter;
using TomestoneViewer.Model;

namespace TomestoneViewer.Character;

public class CharDataManager(CharDataFactory charDataFactory)
{
    private readonly SearchCharacterId searchCharacterId = new();
    private readonly List<CharData> partyMembers = [];
    private readonly CharDataFactory charDataFactory = charDataFactory;

    private Location currentEncounter = Location.All()[0];
    private CharData? displayedChar;
    private CharacterSelectorError? characterSelectorError = CharacterSelectorError.NoCharacterSelected;

    public SearchCharacterId SearchCharacterId => this.searchCharacterId;

    public CharData? DisplayedChar => this.displayedChar;

    public IReadOnlyList<CharData> PartyMembers => this.partyMembers;

    public Location CurrentEncounter
    {
        get => this.currentEncounter;
        private set => this.currentEncounter = value;
    }

    public IRenderableError? CharacterError
    {
        get => (IRenderableError?)this.characterSelectorError ?? this.displayedChar?.GenericTomestoneError;
    }

    public void UpdatePartyMemebers(List<(CharacterId Id, JobId JobId)> partyMembers)
    {
        var newPartyList = partyMembers
            .Select(character =>
            {
                var charData = this.partyMembers.FirstOrDefault(x => x.CharId == character.Id) ?? this.charDataFactory.Create(character.Id);
                charData.JobId = character.JobId;
                return charData;
            })
            .ToList();

        var characterIds = newPartyList.Select(charData => charData.CharId).ToHashSet();
        foreach (var charData in this.partyMembers
            .Where(previousCharData => !characterIds.Contains(previousCharData.CharId)))
        {
            charData.Disable();
        }

        this.partyMembers.Clear();
        this.partyMembers.AddRange(newPartyList);
#if DEBUG
        if (this.partyMembers.Count <= 1)
        {
            var lizard = this.charDataFactory.Create(new CharacterId("Lizard", "Butterfly", "Sargatanas"));
            lizard.JobId = new JobId(38);
            this.partyMembers.Add(lizard);
            var ozma = this.charDataFactory.Create(new CharacterId("Ozma", "Asterwyn", "Zalera"));
            ozma.JobId = new JobId(25);
            this.partyMembers.Add(ozma);
            var rand1 = this.charDataFactory.Create(new CharacterId("Ai", "Kotoba", "Mateus"));
            rand1.JobId = new JobId(25);
            this.partyMembers.Add(rand1);
            var rand2 = this.charDataFactory.Create(new CharacterId("Zenon", "Zoa", "Midgardsormr"));
            rand2.JobId = new JobId(25);
            this.partyMembers.Add(rand2);
            var rand3 = this.charDataFactory.Create(new CharacterId("Sae", "Ra'nori", "Faerie"));
            rand3.JobId = new JobId(25);
            this.partyMembers.Add(rand3);
            var rand4 = this.charDataFactory.Create(new CharacterId("Yoyo", "Ginju", "Sargatanas"));
            rand4.JobId = new JobId(25);
            this.partyMembers.Add(rand4);
            var rand5 = this.charDataFactory.Create(new CharacterId("Elie", "Blue", "Sargatanas"));
            rand5.JobId = new JobId(25);
            this.partyMembers.Add(rand5);
        }
#endif
    }

    public void SetLocation(Location? location, TerritoryId? territoryId)
    {
        if (territoryId == null && location == null)
        {
            Service.PluginLog.Warning("Setting location, but none was provided");
            return;
        }

        location ??= Location.Find(territoryId!);

        if (location != null)
        {
            this.CurrentEncounter = location;
            Service.PluginLog.Info($"Set encounter {location.DisplayName}");
        }
        else
        {
            Service.PluginLog.Warning($"Can't set encounter to {territoryId}");
        }
    }

    public void SetCharacter(CharSelector selector)
    {
        Service.PluginLog.Debug($"CharDataManger.SetCharacter {selector}");
        var previousDisplayedChar = this.DisplayedChar;
        if (selector.Error != null)
        {
            this.characterSelectorError = selector.Error;
            this.displayedChar = null;
        }
        else if (selector.CharId != null)
        {
            // only explicitly selected characters go to history, party members would flood it
            Service.HistoryManager.AddHistoryEntry(selector.CharId);
            this.displayedChar = this.charDataFactory.Create(selector.CharId);
            this.displayedChar.FetchLogs();
            this.characterSelectorError = null;
            this.searchCharacterId.Copy(this.displayedChar.CharId);
        }

        previousDisplayedChar?.Disable();
    }

    public void FetchPartyLogs()
    {
        Service.PluginLog.Debug("CharDataManger.FetchPartyLogs");
        foreach (var charData in this.PartyMembers)
        {
            charData.FetchLogs(this.currentEncounter);
        }
    }
}
