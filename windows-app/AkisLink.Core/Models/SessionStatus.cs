using System.Text.Json.Serialization;

namespace AkisLink.Core.Models;

public sealed class SessionStatus
{
    [JsonPropertyName("phase")]
    public string Phase { get; set; } = "STOPPED";

    [JsonPropertyName("code")]
    public string Code { get; set; } = "";

    [JsonPropertyName("timestamp")]
    public string Timestamp { get; set; } = DateTime.UtcNow.ToString("o");

    [JsonPropertyName("enginePid")]
    public int EnginePid { get; set; }

    [JsonPropertyName("workerPid")]
    public int WorkerPid { get; set; }

    [JsonPropertyName("apiPort")]
    public int ApiPort { get; set; }

    [JsonPropertyName("apiSecret")]
    public string ApiSecret { get; set; } = "";

    [JsonPropertyName("startedUtc")]
    public string StartedUtc { get; set; } = "";

    [JsonPropertyName("appliedFingerprint")]
    public string AppliedFingerprint { get; set; } = "";
}

public sealed class TelemetrySnapshot
{
    public bool Available { get; set; }
    public long DownloadTotal { get; set; }
    public long UploadTotal { get; set; }
    public int ActiveConnections { get; set; }
}

public sealed class WifiInterfaceStatus
{
    public Guid InterfaceGuid { get; set; }
    public string Description { get; set; } = "";
    public string AdapterName { get; set; } = "";
    public bool IsConnected { get; set; }
    public bool IsConnecting { get; set; }
    public string Ssid { get; set; } = "";
}

public sealed class AvailableWifiNetwork
{
    public string Ssid { get; init; } = "";
    public string ProfileName { get; init; } = "";
    public bool HasProfile { get; init; }
    public bool IsConnected { get; init; }
    public uint SignalQuality { get; init; }
    public Guid InterfaceGuid { get; init; }
    public string AdapterName { get; init; } = "";
}

public sealed class PipeCommand
{
    [JsonPropertyName("action")]
    public string Action { get; set; } = "";

    [JsonPropertyName("settings")]
    public AppSettings? Settings { get; set; }
}

public sealed class PipeReply
{
    [JsonPropertyName("ok")]
    public bool Ok { get; set; }

    [JsonPropertyName("error")]
    public string Error { get; set; } = "";

    [JsonPropertyName("status")]
    public SessionStatus? Status { get; set; }
}
