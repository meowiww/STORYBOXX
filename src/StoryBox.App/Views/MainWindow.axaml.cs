using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Microsoft.Extensions.DependencyInjection;
using StoryBox.Services;
using StoryBox.ViewModels;

namespace StoryBox.Views;

public partial class MainWindow : Window
{
    public MainWindow()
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

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        try
        {
            App.Services.GetRequiredService<IDialogService>().Attach(this);
        }
        catch
        {
            // Dialogs fall back to no-op pickers if storage is not available.
        }
        GlobalSearchBox.Focus();
        GlobalSearchBox.CaretIndex = GlobalSearchBox.Text?.Length ?? 0;
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        (DataContext as MainWindowViewModel)?.Shutdown();
        base.OnClosing(e);
    }

    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        if (e.Key == Key.Enter)
        {
            if (vm.SubmitSearchCommand.CanExecute(null)) vm.SubmitSearchCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            vm.CloseSearchPanel();
            e.Handled = true;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key is Key.K or Key.F)
            {
                GlobalSearchBox.Focus();
                GlobalSearchBox.SelectAll();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Escape && vm.IsSearchPanelOpen)
            {
                vm.CloseSearchPanel();
                e.Handled = true;
                return;
            }
        }
        base.OnKeyDown(e);
    }
}
