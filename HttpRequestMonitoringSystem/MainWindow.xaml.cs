using System.ComponentModel;
using System.Text.Json;
using System.Windows;
using HttpRequestMonitoringSystem.Services;
using HttpRequestMonitoringSystem.ViewModels;

namespace HttpRequestMonitoringSystem;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private bool _isClosing;

    public MainWindow()
    {
        InitializeComponent();

        var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };

        var logService = new LogService(jsonOptions);
        var analyticsService = new AnalyticsService();
        var httpServer = new HttpServer(logService, jsonOptions);
        var httpClientService = new HttpClientService(logService);

        _viewModel = new MainViewModel(httpServer, httpClientService, logService, analyticsService, Dispatcher);
        DataContext = _viewModel;
        Closing += OnWindowClosingAsync;
    }

    private async void OnWindowClosingAsync(object? sender, CancelEventArgs e)
    {
        if (_isClosing)
        {
            return;
        }

        e.Cancel = true;
        _isClosing = true;
        await _viewModel.ShutdownAsync();
        Close();
    }
}
