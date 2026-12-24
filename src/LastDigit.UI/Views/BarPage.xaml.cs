using LastDigit.Presentation;
using LastDigit.UI.Services;
using Microsoft.Extensions.Logging;

namespace LastDigit.UI.Views;

public partial class BarPage : ContentPage
{
    private readonly BarViewModel _viewModel;
    private readonly ILogger<BarPage> _logger;
    private bool _started;

    private readonly TradeModeViewModel _trade;
    private readonly IScreenDock _dock;
    private readonly PayoutTableExporter _payouts;
    private readonly string _exportPayoutsText;

    public BarPage(BarViewModel viewModel, TradeModeViewModel trade, IScreenDock dock, PayoutTableExporter payouts,
        ILogger<BarPage> logger)
    {
        _viewModel = viewModel;
        _trade = trade;
        _dock = dock;
        _payouts = payouts;
        _logger = logger;
        InitializeComponent();
        _exportPayoutsText = ExportPayoutsMenuItem.Text;   // "Export payout table (Demo)", as BarPage.xaml names it
        BindingContext = viewModel;
        TradeArea.BindingContext = trade;
        PayoutExportStatus.BindingContext = payouts;
        _payouts.PropertyChanged += (_, _) => Dispatcher.Dispatch(ShowPayoutExportState);
        Loaded += OnLoaded;
    }

    /// <summary>The menu item follows the exporter: enabled only in Trade Mode on Demo, its progress while running.</summary>
    private void ShowPayoutExportState()
    {
        ExportPayoutsMenuItem.IsEnabled = _payouts.CanExport;
        ExportAllPayoutsMenuItem.IsEnabled = _payouts.CanExport;
        ExportPayoutsMenuItem.Text = _payouts.IsExporting
            ? $"Exporting payout table… {_payouts.ProgressText}"
            : _exportPayoutsText;
    }

    /// <summary>Exports every Volatility index's payout table in one go (about 76 seconds each).</summary>
    private async void OnExportAllPayoutTablesClicked(object? sender, EventArgs e)
    {
        try
        {
            await _payouts.ExportAllAsync(PayoutTableExporter.VolatilityIndices(_viewModel.Symbols), PayoutTableExporter.DefaultFolder(),
                CancellationToken.None);   // it logs and shows its own progress and result
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exporting the payout tables failed");
        }
    }

    private async void OnExportPayoutTableClicked(object? sender, EventArgs e)
    {
        try
        {
            await _payouts.ExportAsync(_viewModel.SelectedSymbol.Code, PayoutTableExporter.DefaultFolder(),
                CancellationToken.None);   // it logs and shows its own progress and result
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exporting the payout table failed");
        }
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

    private void OnShowBacktestClicked(object? sender, EventArgs e) => _viewModel.ShowBacktestCommand.Execute(null);

    private void OnToggleTradeModeClicked(object? sender, EventArgs e) => _trade.ToggleCommand.Execute(null);

    private void OnShowLogClicked(object? sender, EventArgs e) => _viewModel.ShowLogCommand.Execute(null);

    /// <summary>Detaches the bar into a movable window, or docks it back at the top.</summary>
    private void OnToggleDockClicked(object? sender, EventArgs e)
    {
        try
        {
            _dock.SetDocked(!_dock.IsDocked);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Docking or detaching the bar failed");
        }
        DockMenuItem.Text = _dock.IsDocked ? "Detach from top" : "Dock to top";
    }

    private void OnExitClicked(object? sender, EventArgs e) => Application.Current?.Quit();
}
