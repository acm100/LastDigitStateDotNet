using LastDigit.Presentation;

namespace LastDigit.UI.Views;

public partial class JumpVolatilityPage : ContentPage
{
    public JumpVolatilityPage(JumpVolatilityViewModel viewModel)
    {
        InitializeComponent();
        ViewModel = viewModel;
        BindingContext = viewModel;
    }

    /// <summary>Started by the window when it opens and disposed when it closes (see AppWindows).</summary>
    public JumpVolatilityViewModel ViewModel { get; }
}
