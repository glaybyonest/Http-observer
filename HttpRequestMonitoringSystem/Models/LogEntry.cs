namespace HttpRequestMonitoringSystem.Models;

public sealed class LogEntry
{
    public DateTime Timestamp { get; init; }

    public string Method { get; init; } = string.Empty;

    public string Url { get; init; } = string.Empty;

    public string StatusCode { get; init; } = string.Empty;

    public long ProcessingTimeMs { get; init; }

    public string? RequestBody { get; init; }

    public string? ResponseBody { get; init; }

    public string Direction { get; init; } = string.Empty;
}
