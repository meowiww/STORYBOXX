namespace StoryBox.Models;

public sealed record BookmarkDisplay(Bookmark Bookmark, string ContentTitle, string? CoverPath, string Subtitle);
public sealed record NoteDisplay(Note Note, string BookTitle, string? CoverPath);
public sealed record ReviewDisplay(Review Review, string ContentTitle, string? CoverPath, string ContentSubtitle);
public sealed record ReadingActivity(Book Book, ReadingProgress Progress);
public sealed record WatchingActivity(Movie Movie, WatchingProgress Progress);
public sealed record ReadingHistoryDisplay(Book Book, ReadingHistory History);
public sealed record WatchingHistoryDisplay(Movie Movie, WatchingHistory History);
public sealed record LibraryBookDisplay(LibraryItem Item, Book Book);
public sealed record LibraryMovieDisplay(LibraryItem Item, Movie Movie);
public sealed record GlobalSearchResults(IReadOnlyList<Book> Books, IReadOnlyList<Movie> Movies, int TotalBooks, int TotalMovies);
public sealed record ProfileStatistics(
    int FinishedBooks,
    int WatchedMovies,
    int SeriesWatched,
    int Reviews,
    int Bookmarks,
    int Notes,
    int LibraryBooks,
    int LibraryMovies,
    IReadOnlyList<string> FavoriteGenres);
