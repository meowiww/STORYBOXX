using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using StoryBox.ViewModels;

namespace StoryBox.Views;

public partial class AuthWindow : Window
{
    public AuthWindow()
    {
        InitializeComponent();
        try
        {
            using var stream = AssetLoader.Open(new Uri("avares://STORYBOX/Assets/storybox-icon-256.png"));
            Icon = new WindowIcon(stream);
        }
        catch
        {
            // The executable icon still identifies the app if the embedded resource cannot load.
        }
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is AuthViewModel vm)
        {
            vm.Authenticated -= OnAuthenticated;
            vm.Authenticated += OnAuthenticated;
        }
    }

    private void OnAuthenticated(object? sender, EventArgs e) => Close(true);
}
