using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;

namespace StoryBox.Services;

public enum ToastKind
{
    Info,
    Success,
    Error
}

public interface IToastService
{
    void Show(string message, ToastKind kind = ToastKind.Info);
    void Hide();
}

public sealed partial class ToastService : ObservableObject, IToastService
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(4) };

    [ObservableProperty] private string _message = string.Empty;
    [ObservableProperty] private bool _isVisible;
    [ObservableProperty] private string _kind = "Info";

    public ToastService()
    {
        _timer.Tick += (_, _) =>
        {
            _timer.Stop();
            IsVisible = false;
        };
    }

    public void Show(string message, ToastKind kind = ToastKind.Info)
    {
        void ShowCore()
        {
            Message = message;
            Kind = kind.ToString();
            IsVisible = true;
            _timer.Stop();
            _timer.Start();
        }

        if (Dispatcher.UIThread.CheckAccess()) ShowCore();
        else Dispatcher.UIThread.Post(ShowCore);
    }

    public void Hide()
    {
        _timer.Stop();
        IsVisible = false;
    }
}
