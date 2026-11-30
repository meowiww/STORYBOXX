using CommunityToolkit.Mvvm.ComponentModel;
using StoryBox.Data;

namespace StoryBox.ViewModels.Pages;

public abstract partial class PageViewModel(IAppLogger logger) : ObservableObject, ILocaleAware
{
    protected IAppLogger Logger { get; } = logger;

    public abstract string Title { get; }

    public void NotifyLocaleChanged()
    {
        OnPropertyChanged(nameof(Title));
        OnLocaleChanged();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _errorMessage;

    [ObservableProperty] private bool _isBusy;

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public virtual Task OnNavigatedToAsync() => Task.CompletedTask;

    public virtual Task OnNavigatedFromAsync() => Task.CompletedTask;

    protected virtual void OnLocaleChanged() { }

    protected void ClearError() => ErrorMessage = null;

    protected async Task<bool> RunAsync(Func<Task> action, string fallbackMessage)
    {
        try
        {
            ClearError();
            await action();
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception ex)
        {
            Logger.Log($"{GetType().Name}: {ex}");
            ErrorMessage = $"{fallbackMessage} {ex.Message}";
            return false;
        }
    }
}
