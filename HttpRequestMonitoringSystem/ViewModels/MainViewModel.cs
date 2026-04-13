using System.Collections.ObjectModel;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Threading;
using HttpRequestMonitoringSystem.Models;
using HttpRequestMonitoringSystem.Services;
using OxyPlot;
using OxyPlot.Annotations;
using OxyPlot.Axes;
using OxyPlot.Series;

namespace HttpRequestMonitoringSystem.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private readonly HttpServer _httpServer;
    private readonly HttpClientService _httpClientService;
    private readonly LogService _logService;
    private readonly AnalyticsService _analyticsService;
    private readonly Dispatcher _dispatcher;
    private readonly List<LogEntry> _allLogs = [];

    private string _serverPort = "5000";
    private bool _isServerRunning;
    private string _clientUrl = "http://localhost:5000/status";
    private string _selectedHttpMethod = "GET";
    private string _requestBody = "{\r\n  \"message\": \"Привет из клиента\"\r\n}";
    private string _clientResponse = "Ответ появится здесь после отправки запроса.";
    private string _selectedMethodFilter = "Все";
    private string _selectedStatusFilter = "Все";
    private TimeAggregationMode _selectedAggregationMode = TimeAggregationMode.Minute;
    private AggregationModeOption _selectedAggregationModeOption = new() { Value = TimeAggregationMode.Minute, DisplayName = "По минутам" };
    private long _totalRequests;
    private long _getRequests;
    private long _postRequests;
    private double _averageProcessingTimeMs;
    private PlotModel _requestLoadPlotModel;
    private string _notificationMessage = "Готово к запуску сервера.";
    private bool _isDisposed;

    public MainViewModel(
        HttpServer httpServer,
        HttpClientService httpClientService,
        LogService logService,
        AnalyticsService analyticsService,
        Dispatcher dispatcher)
    {
        _httpServer = httpServer;
        _httpClientService = httpClientService;
        _logService = logService;
        _analyticsService = analyticsService;
        _dispatcher = dispatcher;

        AvailableHttpMethods = new ObservableCollection<string>(["GET", "POST"]);
        MethodFilterOptions = new ObservableCollection<string>(["Все", "GET", "POST"]);
        StatusFilterOptions = new ObservableCollection<string>(["Все"]);
        AggregationModeOptions = new ObservableCollection<AggregationModeOption>
        {
            new() { Value = TimeAggregationMode.Minute, DisplayName = "По минутам" },
            new() { Value = TimeAggregationMode.Hour, DisplayName = "По часам" }
        };
        _selectedAggregationModeOption = AggregationModeOptions[0];
        FilteredLogs = new ObservableCollection<LogEntry>();

        StartServerCommand = new AsyncRelayCommand(StartServerAsync, () => !IsServerRunning);
        StopServerCommand = new AsyncRelayCommand(StopServerAsync, () => IsServerRunning);
        SendRequestCommand = new AsyncRelayCommand(SendRequestAsync);
        SaveLogsCommand = new AsyncRelayCommand(SaveLogsAsync);
        ResetFiltersCommand = new RelayCommand(ResetFilters);

        _requestLoadPlotModel = CreatePlotModel(Array.Empty<RequestLoadPoint>());
        _logService.LogAdded += OnLogAdded;
        RefreshAnalytics();
    }

    public ObservableCollection<string> AvailableHttpMethods { get; }

    public ObservableCollection<string> MethodFilterOptions { get; }

    public ObservableCollection<string> StatusFilterOptions { get; }

    public ObservableCollection<AggregationModeOption> AggregationModeOptions { get; }

    public ObservableCollection<LogEntry> FilteredLogs { get; }

    public AsyncRelayCommand StartServerCommand { get; }

    public AsyncRelayCommand StopServerCommand { get; }

    public AsyncRelayCommand SendRequestCommand { get; }

    public AsyncRelayCommand SaveLogsCommand { get; }

    public RelayCommand ResetFiltersCommand { get; }

    public string ServerPort
    {
        get => _serverPort;
        set
        {
            if (SetProperty(ref _serverPort, value))
            {
                OnPropertyChanged(nameof(ServerUrlPreview));
            }
        }
    }

    public bool IsServerRunning
    {
        get => _isServerRunning;
        private set
        {
            if (SetProperty(ref _isServerRunning, value))
            {
                OnPropertyChanged(nameof(ServerStatusText));
                OnPropertyChanged(nameof(ServerStatusBrush));
                OnPropertyChanged(nameof(ServerUrlPreview));
                StartServerCommand.RaiseCanExecuteChanged();
                StopServerCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string ServerStatusText => IsServerRunning ? "Запущен" : "Остановлен";

    public Brush ServerStatusBrush => IsServerRunning ? Brushes.SeaGreen : Brushes.IndianRed;

    public string ServerUrlPreview
    {
        get
        {
            if (IsServerRunning && !string.IsNullOrWhiteSpace(_httpServer.BaseAddress))
            {
                return _httpServer.BaseAddress!;
            }

            return int.TryParse(ServerPort, out _)
                ? $"http://localhost:{ServerPort.Trim()}/"
                : "http://localhost:порт/";
        }
    }

    public string ClientUrl
    {
        get => _clientUrl;
        set => SetProperty(ref _clientUrl, value);
    }

    public string SelectedHttpMethod
    {
        get => _selectedHttpMethod;
        set
        {
            if (SetProperty(ref _selectedHttpMethod, value))
            {
                OnPropertyChanged(nameof(IsPostSelected));
            }
        }
    }

    public bool IsPostSelected => SelectedHttpMethod.Equals("POST", StringComparison.OrdinalIgnoreCase);

    public string RequestBody
    {
        get => _requestBody;
        set => SetProperty(ref _requestBody, value);
    }

    public string ClientResponse
    {
        get => _clientResponse;
        set => SetProperty(ref _clientResponse, value);
    }

    public string SelectedMethodFilter
    {
        get => _selectedMethodFilter;
        set
        {
            if (SetProperty(ref _selectedMethodFilter, value))
            {
                ApplyFilters();
            }
        }
    }

    public string SelectedStatusFilter
    {
        get => _selectedStatusFilter;
        set
        {
            if (SetProperty(ref _selectedStatusFilter, value))
            {
                ApplyFilters();
            }
        }
    }

    public TimeAggregationMode SelectedAggregationMode
    {
        get => _selectedAggregationMode;
        set
        {
            if (SetProperty(ref _selectedAggregationMode, value))
            {
                var option = AggregationModeOptions.FirstOrDefault(item => item.Value == value);
                if (option is not null && !ReferenceEquals(option, _selectedAggregationModeOption))
                {
                    _selectedAggregationModeOption = option;
                    OnPropertyChanged(nameof(SelectedAggregationModeOption));
                }

                RefreshChart();
            }
        }
    }

    public AggregationModeOption SelectedAggregationModeOption
    {
        get => _selectedAggregationModeOption;
        set
        {
            if (value is not null && SetProperty(ref _selectedAggregationModeOption, value))
            {
                SelectedAggregationMode = value.Value;
            }
        }
    }

    public long TotalRequests
    {
        get => _totalRequests;
        private set => SetProperty(ref _totalRequests, value);
    }

    public long GetRequests
    {
        get => _getRequests;
        private set => SetProperty(ref _getRequests, value);
    }

    public long PostRequests
    {
        get => _postRequests;
        private set => SetProperty(ref _postRequests, value);
    }

    public double AverageProcessingTimeMs
    {
        get => _averageProcessingTimeMs;
        private set => SetProperty(ref _averageProcessingTimeMs, value);
    }

    public PlotModel RequestLoadPlotModel
    {
        get => _requestLoadPlotModel;
        private set => SetProperty(ref _requestLoadPlotModel, value);
    }

    public string NotificationMessage
    {
        get => _notificationMessage;
        private set => SetProperty(ref _notificationMessage, value);
    }

    public async Task ShutdownAsync()
    {
        if (_isDisposed)
        {
            return;
        }

        if (IsServerRunning)
        {
            await StopServerAsync();
        }

        _logService.LogAdded -= OnLogAdded;
        _httpClientService.Dispose();
        _isDisposed = true;
    }

    private Task StartServerAsync()
    {
        try
        {
            _httpServer.Start(ServerPort);
            IsServerRunning = true;
            NotificationMessage = $"Сервер запущен по адресу {_httpServer.BaseAddress}";
        }
        catch (Exception ex)
        {
            NotificationMessage = $"Ошибка запуска сервера: {ex.Message}";
        }

        return Task.CompletedTask;
    }

    private async Task StopServerAsync()
    {
        try
        {
            await _httpServer.Stop();
            IsServerRunning = false;
            NotificationMessage = "Сервер остановлен.";
        }
        catch (Exception ex)
        {
            NotificationMessage = $"Ошибка остановки сервера: {ex.Message}";
        }
    }

    private async Task SendRequestAsync()
    {
        if (!Uri.TryCreate(ClientUrl, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            NotificationMessage = "Введите корректный HTTP или HTTPS URL.";
            return;
        }

        string? requestBody = null;

        if (IsPostSelected)
        {
            if (!TryNormalizeJson(RequestBody, out var normalizedBody, out var validationError))
            {
                NotificationMessage = $"Некорректный JSON: {validationError}";
                return;
            }

            RequestBody = normalizedBody;
            requestBody = normalizedBody;
        }

        var response = await _httpClientService.SendAsync(
            ClientUrl,
            SelectedHttpMethod,
            requestBody);

        var formattedBody = TryFormatJson(response.ResponseBody);
        ClientResponse = $"Статус: {response.StatusCode}{Environment.NewLine}{Environment.NewLine}{formattedBody}";
        NotificationMessage = response.IsSuccess
            ? "Запрос выполнен успешно."
            : "Запрос завершился ошибкой или статусом вне диапазона 2xx.";
    }

    private async Task SaveLogsAsync()
    {
        try
        {
            var exportPath = await _logService.SaveAllLogsToFileAsync();
            NotificationMessage = $"Логи сохранены в файл {exportPath}";
        }
        catch (Exception ex)
        {
            NotificationMessage = $"Не удалось сохранить логи: {ex.Message}";
        }
    }

    private void ResetFilters()
    {
        SelectedMethodFilter = "Все";
        SelectedStatusFilter = "Все";
    }

    private async void OnLogAdded(object? sender, LogEntry entry)
    {
        if (_isDisposed)
        {
            return;
        }

        await _dispatcher.InvokeAsync(() =>
        {
            _allLogs.Add(entry);
            UpdateStatusFilterOptions();
            ApplyFilters();
            RefreshAnalytics();
        });
    }

    private void ApplyFilters()
    {
        var filteredEntries = _allLogs
            .Where(entry => MatchesMethodFilter(entry) && MatchesStatusFilter(entry))
            .OrderByDescending(entry => entry.Timestamp)
            .ToList();

        FilteredLogs.Clear();

        foreach (var entry in filteredEntries)
        {
            FilteredLogs.Add(entry);
        }
    }

    private bool MatchesMethodFilter(LogEntry entry)
    {
        return SelectedMethodFilter == "Все" ||
               entry.Method.Equals(SelectedMethodFilter, StringComparison.OrdinalIgnoreCase);
    }

    private bool MatchesStatusFilter(LogEntry entry)
    {
        return SelectedStatusFilter == "Все" ||
               entry.StatusCode.Equals(SelectedStatusFilter, StringComparison.OrdinalIgnoreCase);
    }

    private void UpdateStatusFilterOptions()
    {
        var selectedStatus = SelectedStatusFilter;
        var statuses = _allLogs
            .Select(entry => entry.StatusCode)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(status => int.TryParse(status, out var value) ? value : int.MaxValue)
            .ThenBy(status => status, StringComparer.OrdinalIgnoreCase)
            .ToList();

        StatusFilterOptions.Clear();
        StatusFilterOptions.Add("Все");

        foreach (var status in statuses)
        {
            StatusFilterOptions.Add(status);
        }

        if (!StatusFilterOptions.Contains(selectedStatus))
        {
            _selectedStatusFilter = "Все";
            OnPropertyChanged(nameof(SelectedStatusFilter));
        }
    }

    private void RefreshAnalytics()
    {
        var summary = _analyticsService.BuildSummary(_allLogs);
        TotalRequests = summary.TotalRequests;
        GetRequests = summary.GetRequests;
        PostRequests = summary.PostRequests;
        AverageProcessingTimeMs = summary.AverageProcessingTimeMs;
        RefreshChart();
    }

    private void RefreshChart()
    {
        var loadPoints = _analyticsService.BuildLoadSeries(_allLogs, SelectedAggregationMode);
        RequestLoadPlotModel = CreatePlotModel(loadPoints);
    }

    private PlotModel CreatePlotModel(IReadOnlyList<RequestLoadPoint> loadPoints)
    {
        var plotModel = new PlotModel
        {
            Background = OxyColors.Transparent,
            PlotAreaBorderThickness = new OxyThickness(0),
            Padding = new OxyThickness(0),
            PlotMargins = new OxyThickness(48, 12, 12, 32)
        };

        if (loadPoints.Count == 0)
        {
            plotModel.PlotMargins = new OxyThickness(0);
            plotModel.Axes.Add(
                new LinearAxis
                {
                    Position = AxisPosition.Bottom,
                    Minimum = 0,
                    Maximum = 1,
                    IsAxisVisible = false
                });
            plotModel.Axes.Add(
                new LinearAxis
                {
                    Position = AxisPosition.Left,
                    Minimum = 0,
                    Maximum = 1,
                    IsAxisVisible = false
                });
            plotModel.Annotations.Add(
                new TextAnnotation
                {
                    Text = "Пока нет данных для графика.\nЗапустите сервер и выполните несколько запросов.",
                    TextPosition = new DataPoint(0.5, 0.5),
                    TextHorizontalAlignment = HorizontalAlignment.Center,
                    TextVerticalAlignment = VerticalAlignment.Middle,
                    TextColor = OxyColor.FromRgb(109, 122, 136),
                    FontSize = 14,
                    Stroke = OxyColors.Transparent
                });

            return plotModel;
        }

        plotModel.Axes.Add(
            new DateTimeAxis
            {
                Position = AxisPosition.Bottom,
                StringFormat = SelectedAggregationMode == TimeAggregationMode.Minute ? "HH:mm" : "dd.MM HH:00",
                IntervalLength = SelectedAggregationMode == TimeAggregationMode.Minute ? 70 : 90,
                MajorGridlineStyle = LineStyle.Solid,
                MajorGridlineColor = OxyColor.FromAColor(40, OxyColor.FromRgb(29, 111, 120)),
                TickStyle = TickStyle.None,
                AxislineStyle = LineStyle.Solid,
                AxislineColor = OxyColor.FromRgb(214, 222, 230),
                TextColor = OxyColor.FromRgb(72, 86, 99),
                FontSize = 11
            });

        plotModel.Axes.Add(
            new LinearAxis
            {
                Position = AxisPosition.Left,
                Minimum = 0,
                AbsoluteMinimum = 0,
                MajorStep = 1,
                MinorStep = 1,
                MinorGridlineStyle = LineStyle.None,
                MajorGridlineStyle = LineStyle.Solid,
                MajorGridlineColor = OxyColor.FromRgb(235, 240, 244),
                TickStyle = TickStyle.None,
                AxislineStyle = LineStyle.None,
                TextColor = OxyColor.FromRgb(72, 86, 99),
                FontSize = 11
            });

        var series = new LineSeries
        {
            MarkerType = MarkerType.Circle,
            StrokeThickness = 2,
            Color = OxyColor.FromRgb(29, 111, 120),
            MarkerFill = OxyColor.FromRgb(142, 70, 87),
            MarkerStroke = OxyColor.FromRgb(29, 111, 120),
            MarkerSize = 3
        };

        foreach (var point in loadPoints)
        {
            series.Points.Add(DateTimeAxis.CreateDataPoint(point.BucketStart, point.Count));
        }

        plotModel.Series.Add(series);
        return plotModel;
    }

    private static string TryFormatJson(string content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return string.Empty;
        }

        try
        {
            using var document = JsonDocument.Parse(content);
            return JsonSerializer.Serialize(document.RootElement, new JsonSerializerOptions { WriteIndented = true });
        }
        catch (JsonException)
        {
            return content;
        }
    }

    private static bool TryNormalizeJson(string content, out string normalizedJson, out string validationError)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            normalizedJson = string.Empty;
            validationError = string.Empty;
            return true;
        }

        try
        {
            using var document = JsonDocument.Parse(content);
            normalizedJson = JsonSerializer.Serialize(
                document.RootElement,
                new JsonSerializerOptions { WriteIndented = true });
            validationError = string.Empty;
            return true;
        }
        catch (JsonException ex)
        {
            normalizedJson = content;
            validationError = ex.Message;
            return false;
        }
    }
}
