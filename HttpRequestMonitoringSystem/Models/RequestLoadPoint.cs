namespace HttpRequestMonitoringSystem.Models;

public sealed class RequestLoadPoint
{
    public DateTime BucketStart { get; init; }

    public int Count { get; init; }
}
