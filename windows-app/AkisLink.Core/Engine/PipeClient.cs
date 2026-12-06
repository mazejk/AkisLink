using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using AkisLink.Core.Models;

namespace AkisLink.Core.Engine;

public static class PipeClient
{
    public const string PipeName = "AkisLinkServicePipe";

    public static async Task<PipeReply?> SendAsync(PipeCommand command, string pipeName = PipeName, int timeoutMs = 800, CancellationToken ct = default)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            await client.ConnectAsync(timeoutMs, ct).ConfigureAwait(false);
            using var writer = new StreamWriter(client, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(client, Encoding.UTF8, leaveOpen: true);

            string payload = JsonSerializer.Serialize(command);
            await writer.WriteLineAsync(payload.AsMemory(), ct).ConfigureAwait(false);
            string? line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
            if (string.IsNullOrEmpty(line)) return null;
            return JsonSerializer.Deserialize<PipeReply>(line, SettingsStore.JsonOptions);
        }
        catch
        {
            return null;
        }
    }
}
