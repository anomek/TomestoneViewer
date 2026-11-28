using System;
using System.Threading;
using System.Threading.Tasks;

using TomestoneViewer.Character.Client.TomestoneClient;
using TomestoneViewer.Character.Encounter;

namespace TomestoneViewer.Character.Client.FFLogsClient;

internal class CancelableFFLogsClient(IFFLogsClient client) : IFFLogsClient
{
    private readonly IFFLogsClient client = client;
    private readonly CancellationTokenSource tokenSource = new();
    private bool canceled;

    public void Cancel()
    {
        this.canceled = true;
        this.tokenSource.Cancel();
    }

    public async Task<ClientResponse<FFLogsClientError, FFLogsEncounterData>> FetchEncounter(LodestoneId characterId, FFLogsLocation.FFLogsZone location, CancellationToken cancellationToken)
    {
        if (this.canceled)
        {
            return new(FFLogsClientError.RequestCancelled);
        }
        else
        {
            return await this.GetSafe(() => this.client.FetchEncounter(characterId, location, this.tokenSource.Token));
        }
    }

    private async Task<ClientResponse<FFLogsClientError, T>> GetSafe<T>(Func<Task<ClientResponse<FFLogsClientError, T>>> call)
    {
        var response = await call.Invoke();

        // shared (SyncQuery) request might have been canceled by other loader, in that case retry it.
        // Delay gives SyncQuery time to drop finished task, otherwise we could spin on already completed one.
        while (response.HasError(error => error == FFLogsClientError.RequestCancelled) && !this.canceled)
        {
            await Task.Delay(50);
            response = await call.Invoke();
        }

        return response;
    }
}
