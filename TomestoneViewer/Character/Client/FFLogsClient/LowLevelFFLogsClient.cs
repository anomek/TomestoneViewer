using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Newtonsoft.Json;

namespace TomestoneViewer.Character.Client.FFLogsClient;

internal class LowLevelFFLogsClient
{
    private readonly HttpClient httpClient = new();
    private readonly SyncValue<string?> accessToken;

    internal LowLevelFFLogsClient()
    {
        this.accessToken = new(this.GetAuthToken);
        _ = this.accessToken.Get();
    }

    /// <summary>
    /// Gets credentials state: null while token is being fetched, otherwise true if token was acquired.
    /// </summary>
    internal bool? CredentialsValid => this.accessToken.TryPeek(out var token) ? token != null : null;

    internal async Task RefreshToken()
    {
        this.accessToken.Clear();
        await this.accessToken.Get();
    }

    internal async Task<ClientResponse<FFLogsClientError, dynamic?>> Call(Func<HttpRequestMessage> request, CancellationToken token)
    {
        int tries = 4;
        FFLogsClientError? lastError = null;
        while (tries > 0)
        {
            try
            {
                if (token.IsCancellationRequested)
                {
                    return new(FFLogsClientError.RequestCancelled);
                }

                var requestMessage = request.Invoke();
                var accessTokenToUse = await this.accessToken.Get();
                if (accessTokenToUse == null)
                {
                    Service.PluginLog.Warning("No access token, request wont be send");
                    return new(FFLogsClientError.Unauthorized);
                }

                requestMessage.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessTokenToUse);
                var response = await this.httpClient.SendAsync(requestMessage);

                var content = await response.Content.ReadAsStringAsync();
                if (response.StatusCode == HttpStatusCode.OK)
                {
                    Service.PluginLog.Info($"FFLogs gor response {content}");
                    return new(JsonConvert.DeserializeObject(content));
                }
                else if (response.StatusCode == HttpStatusCode.Unauthorized)
                {
                    await this.RefreshToken();
                    Service.PluginLog.Info("FFLogs call got unathorized response");
                    lastError = FFLogsClientError.Unauthorized;
                }
                else if (response.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    Service.PluginLog.Warning($"FFLogs call rate limited: {requestMessage.Method} {requestMessage.RequestUri}");
                    return new(FFLogsClientError.TooManyRequestsError);
                }
                else
                {
                    Service.PluginLog.Error($"FFLogs call failed: {requestMessage.Method} {requestMessage.RequestUri} {response.StatusCode} {content}");
                    return new(FFLogsClientError.ServerResponseError);
                }
            }
            catch (Exception ex)
            {
                Service.PluginLog.Error($"Error calling fflogs: {ex}");
                lastError = FFLogsClientError.InternalError;
            }

            tries--;
        }

        Service.PluginLog.Error($"retries exhauseted with error: {lastError}");
        return new(lastError ?? FFLogsClientError.InternalError);
    }

    private async Task<string?> GetAuthToken()
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "https://www.fflogs.com/oauth/token");
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.ASCII.GetBytes($"{Service.Configuration.FFLogsClientId}:{Service.Configuration.FFLogsClientSecret}")));
            request.Content = new FormUrlEncodedContent([new("grant_type", "client_credentials")]);
            var response = await this.httpClient.SendAsync(request);
            if (response.IsSuccessStatusCode)
            {
                var content = await response.Content.ReadAsStringAsync();
                var json = (dynamic?)JsonConvert.DeserializeObject(content);
                var token = json?.access_token;
                Service.PluginLog.Info($"Acq token {this.accessToken}");
                return token;
            }
            else
            {
                Service.PluginLog.Warning($"Failed to fetch access token: {response.StatusCode}");
                return null;
            }
        }
        catch (Exception ex)
        {
            Service.PluginLog.Error($"Error fetching access token: {ex}");
            return null;
        }
    }
}
