using System.Text.Json.Serialization;

namespace HttpRequestMonitoringSystem.Models;

public sealed class MessageCreateResponse
{
    [JsonPropertyName("id")]
    public Guid Id { get; init; }

    [JsonPropertyName("text")]
    public string Text { get; init; } = string.Empty;

    [JsonPropertyName("receivedAt")]
    public DateTime ReceivedAt { get; init; }
}
