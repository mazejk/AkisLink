using System.Net.Http.Headers;
using System.Text.Json;
using AkisLink.Core.Models;

namespace AkisLink.Core.Engine;

public static class TelemetryClient
{
    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        UseProxy = false,
        ConnectTimeout = TimeSpan.FromMilliseconds(400),
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30)
    })
    {
        Timeout = TimeSpan.FromMilliseconds(600)
    };

    public static async Task<TelemetrySnapshot> FetchAsync(int port, string secret, CancellationToken ct = default)
    {
        if (port < 1 || port > 65535) return new TelemetrySnapshot { Available = false };
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(600);
            var token = timeoutCts.Token;

            using var req = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{port}/connections");
            if (!string.IsNullOrEmpty(secret))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secret);
            }
            using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return new TelemetrySnapshot { Available = false };
            await using var stream = await resp.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: token).ConfigureAwait(false);
            long dl = doc.RootElement.TryGetProperty("downloadTotal", out var dlEl) ? dlEl.GetInt64() : 0;
            long ul = doc.RootElement.TryGetProperty("uploadTotal", out var ulEl) ? ulEl.GetInt64() : 0;
            int count = doc.RootElement.TryGetProperty("connections", out var cEl) && cEl.ValueKind == JsonValueKind.Array
                ? cEl.GetArrayLength()
                : 0;
            return new TelemetrySnapshot
            {
                Available = true,
                DownloadTotal = dl,
                UploadTotal = ul,
                ActiveConnections = count
            };
        }
        catch
        {
            return new TelemetrySnapshot { Available = false };
        }
    }
}
