using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace StoryBox.Views;

public partial class SplashWindow : Window
{
    public SplashWindow()
    {
        InitializeComponent();
    }

    public void ShowStatus(string message)
    {
        StatusText.Text = message;
    }

    public void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.IsVisible = true;
        LoadingBar.IsVisible = false;
        StatusText.Text = "STORYBOX could not start.";
        CloseButton.IsVisible = true;
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}
