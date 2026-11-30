using StoryBox.Models;
using StoryBox.Repositories;
using StoryBox.Services;

namespace StoryBox.ViewModels.Shared;

public sealed record LibrarySnapshot(
    HashSet<int> BookLibraryIds,
    HashSet<int> MovieLibraryIds,
    HashSet<int> BookFavoriteIds,
    HashSet<int> MovieFavoriteIds,
    IReadOnlyDictionary<int, string> BookStatuses,
    IReadOnlyDictionary<int, string> MovieStatuses)
{
    public static LibrarySnapshot Empty { get; } = new(
        [], [], [], [],
        new Dictionary<int, string>(),
        new Dictionary<int, string>());

    public string? BookStatus(int bookId) =>
        BookStatuses.TryGetValue(bookId, out var status) ? status : null;

    public string? MovieStatus(int movieId) =>
        MovieStatuses.TryGetValue(movieId, out var status) ? status : null;
}

public interface IUserStateService
{
    Task<LibrarySnapshot> LoadLibrarySnapshotAsync(CancellationToken ct = default);
}

public sealed class UserStateService(ILibraryRepository library) : IUserStateService
{
    public async Task<LibrarySnapshot> LoadLibrarySnapshotAsync(CancellationToken ct = default)
    {
        var bookLibrary = library.GetLibraryIdsAsync(ContentType.Book, ct);
        var movieLibrary = library.GetLibraryIdsAsync(ContentType.Movie, ct);
        var bookFavorites = library.GetFavoriteIdsAsync(ContentType.Book, ct);
        var movieFavorites = library.GetFavoriteIdsAsync(ContentType.Movie, ct);
        var items = library.GetAllAsync(ct);
        await Task.WhenAll(bookLibrary, movieLibrary, bookFavorites, movieFavorites, items);

        var statuses = await items;
        var bookStatuses = statuses
            .Where(i => i.ContentType == ContentType.Book)
            .GroupBy(i => i.ContentId)
            .ToDictionary(g => g.Key, g => g.First().Status);
        var movieStatuses = statuses
            .Where(i => i.ContentType != ContentType.Book)
            .GroupBy(i => i.ContentId)
            .ToDictionary(g => g.Key, g => g.First().Status);

        return new LibrarySnapshot(
            await bookLibrary, await movieLibrary,
            await bookFavorites, await movieFavorites,
            bookStatuses, movieStatuses);
    }
}

public interface ICardFactory
{
    BookCardViewModel CreateBook(Book book, LibrarySnapshot state, ReadingProgress? progress = null);
    MovieCardViewModel CreateMovie(Movie movie, LibrarySnapshot state, WatchingProgress? progress = null);
}

public sealed class CardFactory(
    INavigationService navigation,
    ILibraryRepository library,
    IToastService toast,
    IImageService images) : ICardFactory
{
    public BookCardViewModel CreateBook(Book book, LibrarySnapshot state, ReadingProgress? progress = null) =>
        new(book, navigation, library, toast, images,
            state.BookLibraryIds, state.BookFavoriteIds, state.BookStatus(book.Id), progress);

    public MovieCardViewModel CreateMovie(Movie movie, LibrarySnapshot state, WatchingProgress? progress = null) =>
        new(movie, navigation, library, toast, images,
            state.MovieLibraryIds, state.MovieFavoriteIds, state.MovieStatus(movie.Id), progress);
}
