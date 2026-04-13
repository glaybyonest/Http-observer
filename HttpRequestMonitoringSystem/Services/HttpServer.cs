using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using HttpRequestMonitoringSystem.Models;

namespace HttpRequestMonitoringSystem.Services;

public sealed class HttpServer
{
    private readonly LogService _logService;
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly ConcurrentQueue<Message> _messages = new();
    private readonly ConcurrentQueue<DateTime> _requestTimestamps = new();
    private readonly object _activeTasksLock = new();
    private readonly HashSet<Task> _activeRequestTasks = [];

    private HttpListener? _listener;
    private CancellationTokenSource? _cancellationTokenSource;
    private Task? _listenTask;
    private DateTime _startedAtUtc;
    private string? _baseAddress;
    private long _totalRequests;
    private long _getRequests;
    private long _postRequests;
    private long _totalProcessingTimeMs;

    public HttpServer(LogService logService, JsonSerializerOptions jsonOptions)
    {
        _logService = logService;
        _jsonOptions = new JsonSerializerOptions(jsonOptions);
    }

    public bool IsRunning => _listener?.IsListening == true;

    public string? BaseAddress => _baseAddress;

    public void Start(string port)
    {
        if (!int.TryParse(port, out var parsedPort) || parsedPort is < 1 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), "Порт должен быть числом в диапазоне от 1 до 65535.");
        }

        if (IsRunning)
        {
            throw new InvalidOperationException("Сервер уже запущен.");
        }

        ResetState();

        var prefix = $"http://localhost:{parsedPort}/";
        var listener = new HttpListener();
        listener.Prefixes.Add(prefix);
        listener.Start();

        _listener = listener;
        _baseAddress = prefix;
        _startedAtUtc = DateTime.UtcNow;
        _cancellationTokenSource = new CancellationTokenSource();
        _listenTask = ListenLoop(_cancellationTokenSource.Token);
    }

    public async Task Stop()
    {
        if (_listener is null || _cancellationTokenSource is null)
        {
            return;
        }

        var listener = _listener;
        var cancellationTokenSource = _cancellationTokenSource;
        var listenTask = _listenTask;

        _listener = null;
        _cancellationTokenSource = null;
        _listenTask = null;
        _baseAddress = null;

        cancellationTokenSource.Cancel();

        try
        {
            if (listener.IsListening)
            {
                listener.Stop();
            }
        }
        catch (HttpListenerException)
        {
        }
        finally
        {
            listener.Close();
        }

        if (listenTask is not null)
        {
            try
            {
                await listenTask;
            }
            catch (OperationCanceledException)
            {
            }
            catch (HttpListenerException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
        }

        Task[] activeTasks;

        lock (_activeTasksLock)
        {
            activeTasks = _activeRequestTasks.ToArray();
        }

        if (activeTasks.Length > 0)
        {
            try
            {
                await Task.WhenAll(activeTasks);
            }
            catch
            {
            }
        }

        cancellationTokenSource.Dispose();
    }

    public async Task ListenLoop(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested && _listener is { IsListening: true } listener)
        {
            HttpListenerContext? context = null;

            try
            {
                context = await listener.GetContextAsync();
            }
            catch (HttpListenerException) when (cancellationToken.IsCancellationRequested || _listener?.IsListening != true)
            {
                break;
            }
            catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            if (context is null)
            {
                continue;
            }

            var requestTask = Task.Run(() => ProcessRequest(context, CancellationToken.None), CancellationToken.None);
            TrackRequestTask(requestTask);
        }
    }

    public async Task ProcessRequest(HttpListenerContext context, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var request = context.Request;
        var response = context.Response;
        var method = request.HttpMethod.ToUpperInvariant();
        var url = request.Url?.ToString() ?? (_baseAddress ?? "/");
        var requestBody = string.Empty;
        var responseBody = string.Empty;
        string? allowHeader = null;
        var statusCode = (int)HttpStatusCode.OK;

        IncrementCounters(method);
        _requestTimestamps.Enqueue(DateTime.Now);

        try
        {
            requestBody = await ReadRequestBodyAsync(request, cancellationToken);
            (statusCode, responseBody, allowHeader) = await HandleRequestAsync(method, request.Url?.AbsolutePath ?? "/", requestBody);
        }
        catch (JsonException)
        {
            statusCode = (int)HttpStatusCode.BadRequest;
            responseBody = Serialize(new { error = "Некорректный JSON в теле запроса." });
        }
        catch (Exception ex)
        {
            statusCode = (int)HttpStatusCode.InternalServerError;
            responseBody = Serialize(new { error = "Внутренняя ошибка сервера.", details = ex.Message });
        }

        stopwatch.Stop();
        Interlocked.Add(ref _totalProcessingTimeMs, stopwatch.ElapsedMilliseconds);

        try
        {
            await WriteResponseAsync(response, statusCode, responseBody, allowHeader, cancellationToken);
        }
        catch (HttpListenerException)
        {
        }
        catch (ObjectDisposedException)
        {
        }

        await AddLog(
            new LogEntry
            {
                Timestamp = DateTime.Now,
                Method = method,
                Url = url,
                StatusCode = statusCode.ToString(),
                ProcessingTimeMs = stopwatch.ElapsedMilliseconds,
                RequestBody = string.IsNullOrWhiteSpace(requestBody) ? null : requestBody,
                ResponseBody = responseBody,
                Direction = "incoming"
            },
            cancellationToken);
    }

    public Task AddLog(LogEntry entry, CancellationToken cancellationToken = default)
    {
        return _logService.AddLogAsync(entry, cancellationToken);
    }

    public IReadOnlyList<LogEntry> GetLogs()
    {
        return _logService.GetLogs();
    }

    public long GetGetRequestsCount()
    {
        return Interlocked.Read(ref _getRequests);
    }

    public long GetPostRequestsCount()
    {
        return Interlocked.Read(ref _postRequests);
    }

    public double GetAverageProcessingTime()
    {
        var totalRequests = Interlocked.Read(ref _totalRequests);
        return totalRequests == 0
            ? 0
            : Math.Round(Interlocked.Read(ref _totalProcessingTimeMs) / (double)totalRequests, 2);
    }

    public IReadOnlyDictionary<DateTime, int> GetRequestsPerMinute()
    {
        return _requestTimestamps
            .ToArray()
            .GroupBy(timestamp => new DateTime(timestamp.Year, timestamp.Month, timestamp.Day, timestamp.Hour, timestamp.Minute, 0, timestamp.Kind))
            .OrderBy(group => group.Key)
            .ToDictionary(group => group.Key, group => group.Count());
    }

    private void ResetState()
    {
        while (_messages.TryDequeue(out _))
        {
        }

        while (_requestTimestamps.TryDequeue(out _))
        {
        }

        Interlocked.Exchange(ref _totalRequests, 0);
        Interlocked.Exchange(ref _getRequests, 0);
        Interlocked.Exchange(ref _postRequests, 0);
        Interlocked.Exchange(ref _totalProcessingTimeMs, 0);

        lock (_activeTasksLock)
        {
            _activeRequestTasks.Clear();
        }
    }

    private void TrackRequestTask(Task requestTask)
    {
        lock (_activeTasksLock)
        {
            _activeRequestTasks.Add(requestTask);
        }

        _ = requestTask.ContinueWith(
            task =>
            {
                lock (_activeTasksLock)
                {
                    _activeRequestTasks.Remove(task);
                }
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private void IncrementCounters(string method)
    {
        Interlocked.Increment(ref _totalRequests);

        if (method.Equals("GET", StringComparison.OrdinalIgnoreCase))
        {
            Interlocked.Increment(ref _getRequests);
        }
        else if (method.Equals("POST", StringComparison.OrdinalIgnoreCase))
        {
            Interlocked.Increment(ref _postRequests);
        }
    }

    private Task<(int StatusCode, string ResponseBody, string? AllowHeader)> HandleRequestAsync(
        string method,
        string path,
        string requestBody)
    {
        var normalizedPath = NormalizePath(path);

        return (normalizedPath, method) switch
        {
            ("/", "GET") => Task.FromResult<(int, string, string?)>(
                ((int)HttpStatusCode.OK, Serialize(CreateRootResponse()), null)),
            ("/status", "GET") => Task.FromResult<(int, string, string?)>(
                ((int)HttpStatusCode.OK, Serialize(CreateStatusResponse()), null)),
            ("/messages", "GET") => Task.FromResult<(int, string, string?)>(
                ((int)HttpStatusCode.OK, Serialize(_messages.OrderBy(message => message.ReceivedAt).ToArray()), null)),
            ("/message", "POST") => HandleCreateMessageAsync(requestBody),
            ("/", _) => Task.FromResult<(int, string, string?)>(
                ((int)HttpStatusCode.MethodNotAllowed, Serialize(new { error = "Корневой endpoint поддерживает только GET." }), "GET")),
            ("/status", _) => Task.FromResult<(int, string, string?)>(
                ((int)HttpStatusCode.MethodNotAllowed, Serialize(new { error = "Endpoint /status поддерживает только GET." }), "GET")),
            ("/messages", _) => Task.FromResult<(int, string, string?)>(
                ((int)HttpStatusCode.MethodNotAllowed, Serialize(new { error = "Endpoint /messages поддерживает только GET." }), "GET")),
            ("/message", _) => Task.FromResult<(int, string, string?)>(
                ((int)HttpStatusCode.MethodNotAllowed, Serialize(new { error = "Endpoint /message поддерживает только POST." }), "POST")),
            _ => Task.FromResult<(int, string, string?)>(
                ((int)HttpStatusCode.NotFound, Serialize(new { error = "Endpoint не найден." }), null))
        };
    }

    private Task<(int StatusCode, string ResponseBody, string? AllowHeader)> HandleCreateMessageAsync(string requestBody)
    {
        if (string.IsNullOrWhiteSpace(requestBody))
        {
            return Task.FromResult<(int, string, string?)>(
                ((int)HttpStatusCode.BadRequest, Serialize(new { error = "Тело запроса не может быть пустым." }), null));
        }

        var createRequest = JsonSerializer.Deserialize<MessageCreateRequest>(requestBody, _jsonOptions);

        if (createRequest is null || string.IsNullOrWhiteSpace(createRequest.Message))
        {
            return Task.FromResult<(int, string, string?)>(
                ((int)HttpStatusCode.BadRequest, Serialize(new { error = "Поле message обязательно и не должно быть пустым." }), null));
        }

        var message = new Message
        {
            Id = Guid.NewGuid(),
            Text = createRequest.Message.Trim(),
            ReceivedAt = DateTime.Now
        };

        _messages.Enqueue(message);

        var response = new MessageCreateResponse
        {
            Id = message.Id,
            Text = message.Text,
            ReceivedAt = message.ReceivedAt
        };

        return Task.FromResult<(int, string, string?)>(
            ((int)HttpStatusCode.Created, Serialize(response), null));
    }

    private ServerStatusResponse CreateStatusResponse()
    {
        var uptime = IsRunning
            ? DateTime.UtcNow - _startedAtUtc
            : TimeSpan.Zero;

        return new ServerStatusResponse
        {
            TotalRequests = Interlocked.Read(ref _totalRequests),
            GetRequests = Interlocked.Read(ref _getRequests),
            PostRequests = Interlocked.Read(ref _postRequests),
            AverageProcessingTimeMs = GetAverageProcessingTime(),
            Uptime = uptime.ToString(@"dd\.hh\:mm\:ss")
        };
    }

    private object CreateRootResponse()
    {
        return new
        {
            name = "HttpRequestMonitoringSystem",
            description = "Локальный HTTP-сервер для мониторинга запросов и тестирования клиентских сценариев.",
            baseAddress = _baseAddress,
            endpoints = new object[]
            {
                new
                {
                    method = "GET",
                    path = "/",
                    purpose = "Возвращает краткую справку по API."
                },
                new
                {
                    method = "GET",
                    path = "/status",
                    purpose = "Показывает количество запросов, среднее время обработки и uptime сервера."
                },
                new
                {
                    method = "GET",
                    path = "/messages",
                    purpose = "Возвращает список принятых сообщений."
                },
                new
                {
                    method = "POST",
                    path = "/message",
                    purpose = "Принимает JSON вида { \"message\": \"text\" } и сохраняет сообщение."
                }
            }
        };
    }

    private string Serialize(object payload)
    {
        return JsonSerializer.Serialize(payload, _jsonOptions);
    }

    private static string NormalizePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return "/";
        }

        var normalizedPath = path.TrimEnd('/');
        return string.IsNullOrWhiteSpace(normalizedPath) ? "/" : normalizedPath;
    }

    private static async Task<string> ReadRequestBodyAsync(HttpListenerRequest request, CancellationToken cancellationToken)
    {
        if (!request.HasEntityBody)
        {
            return string.Empty;
        }

        using var reader = new StreamReader(request.InputStream, request.ContentEncoding ?? Encoding.UTF8);
        return await reader.ReadToEndAsync(cancellationToken);
    }

    private static async Task WriteResponseAsync(
        HttpListenerResponse response,
        int statusCode,
        string responseBody,
        string? allowHeader,
        CancellationToken cancellationToken)
    {
        var buffer = Encoding.UTF8.GetBytes(responseBody);

        response.StatusCode = statusCode;
        response.ContentType = "application/json; charset=utf-8";
        response.ContentEncoding = Encoding.UTF8;
        response.ContentLength64 = buffer.Length;

        if (!string.IsNullOrWhiteSpace(allowHeader))
        {
            response.Headers["Allow"] = allowHeader;
        }

        try
        {
            await response.OutputStream.WriteAsync(buffer, cancellationToken);
        }
        finally
        {
            response.OutputStream.Close();
            response.Close();
        }
    }
}
