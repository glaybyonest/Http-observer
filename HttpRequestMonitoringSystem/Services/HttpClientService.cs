using System.Diagnostics;
using System.Globalization;
using System.Net.Http;
using System.Text;
using HttpRequestMonitoringSystem.Models;

namespace HttpRequestMonitoringSystem.Services;

public sealed class HttpClientService : IDisposable
{
    private readonly HttpClient _httpClient = new();
    private readonly LogService _logService;

    public HttpClientService(LogService logService)
    {
        _logService = logService;
        _httpClient.Timeout = TimeSpan.FromSeconds(30);
    }

    public async Task<HttpClientResponse> SendAsync(
        string url,
        string method,
        string? requestBody,
        CancellationToken cancellationToken = default)
    {
        var normalizedMethod = method.Trim().ToUpperInvariant();
        using var request = new HttpRequestMessage(new HttpMethod(normalizedMethod), url);

        if (normalizedMethod == "POST")
        {
            request.Content = new StringContent(requestBody ?? string.Empty, Encoding.UTF8, "application/json");
        }

        var stopwatch = Stopwatch.StartNew();

        try
        {
            using var response = await _httpClient.SendAsync(request, cancellationToken);
            var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
            stopwatch.Stop();

            await _logService.AddLogAsync(
                new LogEntry
                {
                    Timestamp = DateTime.Now,
                    Method = normalizedMethod,
                    Url = url,
                    StatusCode = ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture),
                    ProcessingTimeMs = stopwatch.ElapsedMilliseconds,
                    RequestBody = normalizedMethod == "POST" ? requestBody : null,
                    ResponseBody = responseBody,
                    Direction = "outgoing"
                },
                cancellationToken);

            return new HttpClientResponse
            {
                IsSuccess = response.IsSuccessStatusCode,
                StatusCode = ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture),
                ResponseBody = responseBody
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            stopwatch.Stop();
            var errorMessage = ex is TaskCanceledException
                ? "Запрос был отменен или превысил таймаут."
                : ex.Message;

            await _logService.AddLogAsync(
                new LogEntry
                {
                    Timestamp = DateTime.Now,
                    Method = normalizedMethod,
                    Url = url,
                    StatusCode = "ERROR",
                    ProcessingTimeMs = stopwatch.ElapsedMilliseconds,
                    RequestBody = normalizedMethod == "POST" ? requestBody : null,
                    ResponseBody = errorMessage,
                    Direction = "outgoing"
                },
                cancellationToken);

            return new HttpClientResponse
            {
                IsSuccess = false,
                StatusCode = "ERROR",
                ResponseBody = errorMessage
            };
        }
    }

    public void Dispose()
    {
        _httpClient.Dispose();
    }
}
