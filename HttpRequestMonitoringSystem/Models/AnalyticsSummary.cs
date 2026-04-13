namespace HttpRequestMonitoringSystem.Models;

public sealed class AnalyticsSummary
{
    public long TotalRequests { get; init; }

    public long GetRequests { get; init; }

    public long PostRequests { get; init; }

    public double AverageProcessingTimeMs { get; init; }
}
