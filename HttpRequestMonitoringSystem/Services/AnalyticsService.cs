using HttpRequestMonitoringSystem.Models;

namespace HttpRequestMonitoringSystem.Services;

public sealed class AnalyticsService
{
    public AnalyticsSummary BuildSummary(IEnumerable<LogEntry> logs)
    {
        var entries = logs.ToList();

        return new AnalyticsSummary
        {
            TotalRequests = entries.Count,
            GetRequests = entries.LongCount(entry => entry.Method.Equals("GET", StringComparison.OrdinalIgnoreCase)),
            PostRequests = entries.LongCount(entry => entry.Method.Equals("POST", StringComparison.OrdinalIgnoreCase)),
            AverageProcessingTimeMs = entries.Count == 0
                ? 0
                : Math.Round(entries.Average(entry => entry.ProcessingTimeMs), 2)
        };
    }

    public IReadOnlyList<RequestLoadPoint> BuildLoadSeries(IEnumerable<LogEntry> logs, TimeAggregationMode aggregationMode)
    {
        return logs
            .GroupBy(entry => TruncateTimestamp(entry.Timestamp, aggregationMode))
            .OrderBy(group => group.Key)
            .Select(group => new RequestLoadPoint
            {
                BucketStart = group.Key,
                Count = group.Count()
            })
            .ToList();
    }

    private static DateTime TruncateTimestamp(DateTime timestamp, TimeAggregationMode aggregationMode)
    {
        return aggregationMode switch
        {
            TimeAggregationMode.Minute => new DateTime(
                timestamp.Year,
                timestamp.Month,
                timestamp.Day,
                timestamp.Hour,
                timestamp.Minute,
                0,
                timestamp.Kind),
            TimeAggregationMode.Hour => new DateTime(
                timestamp.Year,
                timestamp.Month,
                timestamp.Day,
                timestamp.Hour,
                0,
                0,
                timestamp.Kind),
            _ => timestamp
        };
    }
}
