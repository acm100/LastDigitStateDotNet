using LastDigit.Presentation;

namespace LastDigit.UI.Views;

public partial class FrequencyHistoryPage : ContentPage
{
    public FrequencyHistoryPage(FrequencyHistoryViewModel viewModel)
    {
        InitializeComponent();
        ViewModel = viewModel;
        BindingContext = viewModel;
    }

    /// <summary>Started by the window when it opens and disposed when it closes (see AppWindows).</summary>
    public FrequencyHistoryViewModel ViewModel { get; }
}
