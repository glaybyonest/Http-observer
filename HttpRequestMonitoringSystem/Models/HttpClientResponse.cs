namespace HttpRequestMonitoringSystem.Models;

public sealed class HttpClientResponse
{
    public bool IsSuccess { get; init; }

    public string StatusCode { get; init; } = string.Empty;

    public string ResponseBody { get; init; } = string.Empty;
}
