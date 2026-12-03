using Microsoft.Extensions.DependencyInjection;
using StoryBox.Services;
using StoryBox.ViewModels.Pages;

namespace StoryBox.ViewModels;

public sealed class PageFactory(IServiceProvider services) : IPageFactory
{
    public PageViewModel GetSection(PageKey key)
    {
        return key switch
        {
            PageKey.Home => ActivatorUtilities.CreateInstance<HomePageViewModel>(services),
            PageKey.Books => ActivatorUtilities.CreateInstance<BooksPageViewModel>(services),
            PageKey.Movies => ActivatorUtilities.CreateInstance<MoviesPageViewModel>(services),
            PageKey.Series => ActivatorUtilities.CreateInstance<SeriesPageViewModel>(services),
            PageKey.Library => ActivatorUtilities.CreateInstance<LibraryPageViewModel>(services),
            PageKey.Bookmarks => ActivatorUtilities.CreateInstance<BookmarksPageViewModel>(services),
            PageKey.History => ActivatorUtilities.CreateInstance<HistoryPageViewModel>(services),
            PageKey.Profile => ActivatorUtilities.CreateInstance<ProfilePageViewModel>(services),
            PageKey.Settings => ActivatorUtilities.CreateInstance<SettingsPageViewModel>(services),
            _ => CreateSearch(null)
        };
    }

    public PageViewModel CreateBookDetails(int bookId) =>
        ActivatorUtilities.CreateInstance<BookDetailsPageViewModel>(services, bookId);

    public PageViewModel CreateMovieDetails(int movieId) =>
        ActivatorUtilities.CreateInstance<MovieDetailsPageViewModel>(services, movieId);

    public PageViewModel CreateReader(int bookId, int? startPage) =>
        ActivatorUtilities.CreateInstance<ReaderPageViewModel>(services, [bookId, startPage!]);

    public PageViewModel CreatePlayer(int movieId, double? startSeconds) =>
        // ActivatorUtilities cannot match a null argument to a nullable value-type parameter,
        // so 0 is passed instead and the view model treats it as "no explicit start".
        ActivatorUtilities.CreateInstance<PlayerPageViewModel>(services, movieId, startSeconds ?? 0d);

    public PageViewModel CreateSearch(string? query) =>
        ActivatorUtilities.CreateInstance<SearchPageViewModel>(services, [query!]);
}
