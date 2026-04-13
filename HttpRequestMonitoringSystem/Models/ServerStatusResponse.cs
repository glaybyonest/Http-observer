using System.Text.Json.Serialization;

namespace HttpRequestMonitoringSystem.Models;

public sealed class ServerStatusResponse
{
    [JsonPropertyName("totalRequests")]
    public long TotalRequests { get; init; }

    [JsonPropertyName("getRequests")]
    public long GetRequests { get; init; }

    [JsonPropertyName("postRequests")]
    public long PostRequests { get; init; }

    [JsonPropertyName("averageProcessingTimeMs")]
    public double AverageProcessingTimeMs { get; init; }

    [JsonPropertyName("uptime")]
    public string Uptime { get; init; } = string.Empty;
}
