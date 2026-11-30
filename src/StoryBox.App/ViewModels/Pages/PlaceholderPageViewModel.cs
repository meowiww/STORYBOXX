using CommunityToolkit.Mvvm.Input;
using StoryBox.Data;
using StoryBox.Services;

namespace StoryBox.ViewModels.Pages;

public sealed partial class PlaceholderPageViewModel(
    string title,
    string message,
    INavigationService navigation,
    IAppLogger logger) : PageViewModel(logger)
{
    public override string Title { get; } = title;
    public string Message { get; } = message;

    [RelayCommand]
    private Task BackAsync() => navigation.GoBackAsync();

    [RelayCommand]
    private Task HomeAsync() => navigation.NavigateAsync(PageKey.Home);
}
