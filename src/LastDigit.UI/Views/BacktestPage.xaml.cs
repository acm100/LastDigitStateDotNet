using LastDigit.Presentation;

namespace LastDigit.UI.Views;

public partial class BacktestPage : ContentPage
{
    public BacktestPage(BacktestViewModel viewModel)
    {
        InitializeComponent();
        ViewModel = viewModel;
        BindingContext = viewModel;
    }

    /// <summary>Disposed by the window when it closes, which cancels a run (see AppWindows).</summary>
    public BacktestViewModel ViewModel { get; }
}
