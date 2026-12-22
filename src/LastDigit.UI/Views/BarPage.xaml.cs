using LastDigit.Presentation;
using Microsoft.Extensions.Logging;

namespace LastDigit.UI.Views;

public partial class BarPage : ContentPage
{
    private readonly BarViewModel _viewModel;
    private readonly ILogger<BarPage> _logger;
    private bool _started;

    private readonly TradeModeViewModel _trade;

    public BarPage(BarViewModel viewModel, TradeModeViewModel trade, ILogger<BarPage> logger)
    {
        _viewModel = viewModel;
        _trade = trade;
        _logger = logger;
        InitializeComponent();
        BindingContext = viewModel;
        TradeArea.BindingContext = trade;
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object? sender, EventArgs e)
    {
        if (_started)
            return;
        _started = true;
        try
        {
            await _viewModel.StartAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Starting the feed failed");
        }
    }

    private void OnShowDigitTimelinesClicked(object? sender, EventArgs e) => _viewModel.ShowDigitTimelinesCommand.Execute(null);

    private void OnShowFrequencyHistoryClicked(object? sender, EventArgs e) => _viewModel.ShowFrequencyHistoryCommand.Execute(null);

    private void OnShowJumpVolatilityClicked(object? sender, EventArgs e) => _viewModel.ShowJumpVolatilityCommand.Execute(null);

    private void OnShowStrategyClicked(object? sender, EventArgs e) => _viewModel.ShowStrategyCommand.Execute(null);

    private void OnToggleTradeModeClicked(object? sender, EventArgs e) => _trade.ToggleCommand.Execute(null);

    private void OnShowLogClicked(object? sender, EventArgs e) => _viewModel.ShowLogCommand.Execute(null);

    private void OnExitClicked(object? sender, EventArgs e) => Application.Current?.Quit();
}
