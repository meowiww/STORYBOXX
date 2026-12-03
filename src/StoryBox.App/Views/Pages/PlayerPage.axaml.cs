using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using StoryBox.ViewModels;
using StoryBox.ViewModels.Pages;

namespace StoryBox.Views.Pages;

public partial class PlayerPage : UserControl
{
    private PlayerPageViewModel? _viewModel;
    private TopLevel? _topLevel;
    private WindowState _previousState = WindowState.Normal;

    public PlayerPage()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_viewModel is not null) _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel = DataContext as PlayerPageViewModel;
        if (_viewModel is not null) _viewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PlayerPageViewModel.PlaybackError) && _viewModel?.HasPlaybackError == true)
            Dispatcher.UIThread.Post(() => TopLevel.GetTopLevel(this)?.Focus());
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _topLevel = TopLevel.GetTopLevel(this);
        if (_topLevel is not null) _topLevel.KeyDown += OnTopLevelKeyDown;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_topLevel is not null)
        {
            _topLevel.KeyDown -= OnTopLevelKeyDown;
            if (_topLevel is Window window)
            {
                if (window.WindowState == WindowState.FullScreen)
                    window.WindowState = _previousState == WindowState.Minimized ? WindowState.Normal : _previousState;
                SetImmersive(window, false);
            }
        }
        _topLevel = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnTopLevelKeyDown(object? sender, KeyEventArgs e)
    {
        if (_viewModel is null) return;
        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox) return;

        switch (e.Key)
        {
            case Key.Space:
                _viewModel.TogglePlayCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Left:
                _viewModel.SkipBackwardCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Right:
                _viewModel.SkipForwardCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.M:
                _viewModel.ToggleMuteCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.F:
                ToggleFullscreen();
                e.Handled = true;
                break;
            case Key.Escape:
                ExitFullscreen();
                e.Handled = true;
                break;
        }
    }

    private void OnFullscreenClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ToggleFullscreen();

    private void ToggleFullscreen()
    {
        if (_topLevel is not Window window) return;
        if (window.WindowState == WindowState.FullScreen)
        {
            ExitFullscreen();
            return;
        }

        _previousState = window.WindowState;
        window.WindowState = WindowState.FullScreen;
        SetImmersive(window, true);
    }

    private void ExitFullscreen()
    {
        if (_topLevel is not Window { WindowState: WindowState.FullScreen } window) return;
        window.WindowState = _previousState == WindowState.Minimized ? WindowState.Normal : _previousState;
        SetImmersive(window, false);
    }

    /// <summary>
    /// Hides the application shell (sidebar, header and search) so fullscreen fills the display
    /// while the player keeps its own controls. Restoring the window brings the shell back.
    /// </summary>
    private static void SetImmersive(Window window, bool immersive)
    {
        if (window.DataContext is MainWindowViewModel host)
            host.IsImmersive = immersive;
    }
}
