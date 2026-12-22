using LastDigit.Presentation;
using Microsoft.Extensions.Logging;

namespace LastDigit.UI.Views;

public partial class LoginPage : ContentPage
{
    private readonly ILogger<LoginPage> _logger;
    private bool _started;

    public LoginPage(LoginViewModel viewModel, ILogger<LoginPage> logger)
    {
        _logger = logger;
        InitializeComponent();
        ViewModel = viewModel;
        BindingContext = viewModel;
        Loaded += OnLoaded;
    }

    /// <summary>Disposed by the window when it closes (see AppWindows).</summary>
    public LoginViewModel ViewModel { get; }

    private async void OnLoaded(object? sender, EventArgs e)
    {
        if (_started)
            return;
        _started = true;
        try
        {
            await ViewModel.StartAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Opening the login window failed");
        }
    }
}
