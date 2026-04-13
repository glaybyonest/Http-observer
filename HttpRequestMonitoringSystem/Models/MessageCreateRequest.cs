using System.Text.Json.Serialization;

namespace HttpRequestMonitoringSystem.Models;

public sealed class MessageCreateRequest
{
    [JsonPropertyName("message")]
    public string Message { get; init; } = string.Empty;
}
