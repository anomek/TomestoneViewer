using System.Threading.Tasks;

using TomestoneViewer.Character.Encounter;

namespace TomestoneViewer.Character.Client.TomestoneClient;

public interface ITomestoneClient
{
    Task<ClientResponse<TomestoneClientError, LodestoneId>> FetchLodestoneId(CharacterId characterId);

    Task<ClientResponse<TomestoneClientError, CharacterSummary>> FetchCharacterSummary(LodestoneId lodestoneId);

    Task<ClientResponse<TomestoneClientError, TomestoneEncounterData>> FetchEncounter(LodestoneId lodestoneId, TomestoneLocation location);

    // separate from FetchEncounter, progress graph can be very slow for long prog histories
    Task<ClientResponse<TomestoneClientError, string?>> FetchLastMechanic(LodestoneId lodestoneId, TomestoneLocation location);
}
