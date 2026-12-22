using LastDigit.Presentation;

namespace LastDigit.UI.Views;

public partial class StrategyPage : ContentPage
{
    public StrategyPage(StrategyViewModel viewModel)
    {
        InitializeComponent();
        ViewModel = viewModel;
        BindingContext = viewModel;
    }

    /// <summary>Disposed by the window when it closes, which stops the Strategy (see AppWindows).</summary>
    public StrategyViewModel ViewModel { get; }
}
