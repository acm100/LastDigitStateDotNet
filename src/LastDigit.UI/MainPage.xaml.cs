namespace LastDigit.UI;

public partial class MainPage : ContentPage
{
    public MainPage()
    {
        InitializeComponent();

        // Step 1 probe: LASTDIGIT_PROBE=1 opens the second window without a click, so it can be verified headlessly.
        if (Environment.GetEnvironmentVariable("LASTDIGIT_PROBE") == "1")
            Loaded += (_, _) => OnOpenSecondWindow(this, EventArgs.Empty);
    }

    private void OnOpenSecondWindow(object? sender, EventArgs e)
    {
        var page = new ContentPage
        {
            Content = new Label { Text = "Second window works.", Margin = 20 },
        };
        Application.Current?.OpenWindow(new Window(page) { Title = "Log (probe)", Width = 400, Height = 200 });
    }
}
