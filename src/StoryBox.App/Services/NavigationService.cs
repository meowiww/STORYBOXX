using StoryBox.ViewModels;

namespace StoryBox.Services;

public interface INavigationService
{
    Task NavigateAsync(PageKey key);
    Task OpenBookAsync(int bookId, int? startPage = null);
    Task OpenMovieAsync(int movieId);
    Task OpenReaderAsync(int bookId, int? startPage = null);
    Task OpenPlayerAsync(int movieId, double? startSeconds = null);
    Task OpenSearchAsync(string? query = null);
    Task GoBackAsync();
}
