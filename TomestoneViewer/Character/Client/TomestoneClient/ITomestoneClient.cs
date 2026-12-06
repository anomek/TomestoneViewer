using System.Threading.Tasks;

using TomestoneViewer.Character.Encounter;

namespace TomestoneViewer.Character.Client.TomestoneClient;

public interface ITomestoneClient
{
    Task<ClientResponse<TomestoneClientError, LodestoneId>> FetchLodestoneId(CharacterId characterId);

    // finds character by exact name when world is unknown, dataCenter null searches all worlds
    Task<ClientResponse<TomestoneClientError, LodestoneMatch>> FindCharacter(string fullName, string? dataCenter);

    Task<ClientResponse<TomestoneClientError, CharacterSummary>> FetchCharacterSummary(LodestoneId lodestoneId);

    Task<ClientResponse<TomestoneClientError, TomestoneEncounterData>> FetchEncounter(LodestoneId lodestoneId, TomestoneLocation location);
}
