namespace HttpRequestMonitoringSystem.Models;

public sealed class AggregationModeOption
{
    public required TimeAggregationMode Value { get; init; }

    public required string DisplayName { get; init; }
}
