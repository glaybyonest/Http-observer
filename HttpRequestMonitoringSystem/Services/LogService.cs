using System.IO;
using System.Text;
using System.Text.Json;
using HttpRequestMonitoringSystem.Models;

namespace HttpRequestMonitoringSystem.Services;

public sealed class LogService
{
    private readonly object _logsLock = new();
    private readonly SemaphoreSlim _fileLock = new(1, 1);
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly List<LogEntry> _logs = [];
    private readonly Encoding _fileEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    private readonly string _sessionLogFilePath;
    private readonly string _storageDirectory;

    public LogService(JsonSerializerOptions jsonOptions)
    {
        _jsonOptions = new JsonSerializerOptions(jsonOptions);
        _storageDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "HttpRequestMonitoringSystem",
            "Logs");
        _sessionLogFilePath = Path.Combine(_storageDirectory, "current-session.log");

        Directory.CreateDirectory(_storageDirectory);
        File.WriteAllText(_sessionLogFilePath, string.Empty, _fileEncoding);
    }

    public event EventHandler<LogEntry>? LogAdded;

    public string LogFilePath => _sessionLogFilePath;

    public async Task AddLogAsync(LogEntry entry, CancellationToken cancellationToken = default)
    {
        lock (_logsLock)
        {
            _logs.Add(entry);
        }

        await AppendEntryAsync(entry, cancellationToken);
        LogAdded?.Invoke(this, entry);
    }

    public IReadOnlyList<LogEntry> GetLogs()
    {
        lock (_logsLock)
        {
            return _logs.ToList().AsReadOnly();
        }
    }

    public async Task<string> SaveAllLogsToFileAsync(CancellationToken cancellationToken = default)
    {
        var snapshot = GetLogs();
        var builder = new StringBuilder();
        var exportFilePath = Path.Combine(
            _storageDirectory,
            $"request-log-{DateTime.Now:yyyyMMdd-HHmmssfff}.txt");

        foreach (var entry in snapshot)
        {
            builder.Append(FormatEntry(entry));
        }

        await _fileLock.WaitAsync(cancellationToken);

        try
        {
            await File.WriteAllTextAsync(exportFilePath, builder.ToString(), _fileEncoding, cancellationToken);
        }
        finally
        {
            _fileLock.Release();
        }

        return exportFilePath;
    }

    private async Task AppendEntryAsync(LogEntry entry, CancellationToken cancellationToken)
    {
        await _fileLock.WaitAsync(cancellationToken);

        try
        {
            await File.AppendAllTextAsync(_sessionLogFilePath, FormatEntry(entry), _fileEncoding, cancellationToken);
        }
        finally
        {
            _fileLock.Release();
        }
    }

    private string FormatEntry(LogEntry entry)
    {
        return JsonSerializer.Serialize(entry, _jsonOptions) +
               Environment.NewLine +
               new string('-', 80) +
               Environment.NewLine;
    }
}
