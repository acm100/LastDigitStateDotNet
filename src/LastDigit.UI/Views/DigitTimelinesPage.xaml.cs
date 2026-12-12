using LastDigit.Presentation;

namespace LastDigit.UI.Views;

public partial class DigitTimelinesPage : ContentPage
{
    public DigitTimelinesPage(BarViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
