namespace HttpRequestMonitoringSystem.Models;

public sealed class Message
{
    public Guid Id { get; init; }

    public string Text { get; init; } = string.Empty;

    public DateTime ReceivedAt { get; init; }
}
