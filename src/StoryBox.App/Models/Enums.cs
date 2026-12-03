namespace StoryBox.Models;

/// <summary>Discriminator used by user-data tables that reference either a book or a movie.</summary>
public enum ContentType
{
    Book = 0,
    Movie = 1,
    Series = 2
}

public static class LibraryStatuses
{
    public const string WantToRead = "Want to Read";
    public const string CurrentlyReading = "Currently Reading";
    public const string Finished = "Finished";
    public const string Paused = "Paused";
    public const string WantToWatch = "Want to Watch";
    public const string CurrentlyWatching = "Currently Watching";
    public const string Watched = "Watched";

    public static IReadOnlyList<string> ForBooks { get; } =
        [WantToRead, CurrentlyReading, Finished, Paused];

    public static IReadOnlyList<string> ForMovies { get; } =
        [WantToWatch, CurrentlyWatching, Watched];

    public static IReadOnlyList<string> For(ContentType type) =>
        type switch
        {
            ContentType.Book => ForBooks,
            ContentType.Series => ForMovies,
            _ => ForMovies
        };

    /// <summary>
    /// Standard options plus a legacy status already stored on the row. This keeps old
    /// "Paused" film entries editable without offering an extra choice for new entries.
    /// </summary>
    public static IReadOnlyList<string> ForDisplay(ContentType type, string? currentStatus)
    {
        var values = For(type).ToList();
        if (!string.IsNullOrWhiteSpace(currentStatus) &&
            !values.Contains(currentStatus, StringComparer.OrdinalIgnoreCase))
        {
            values.Add(currentStatus);
        }
        return values;
    }

    public static string Default(ContentType type) =>
        type == ContentType.Book ? WantToRead : WantToWatch;

    public static bool IsValid(ContentType type, string? status) =>
        status is not null &&
        (For(type).Contains(status, StringComparer.OrdinalIgnoreCase) ||
         string.Equals(status, Paused, StringComparison.OrdinalIgnoreCase));

    /// <summary>Maps a library status to "in progress" semantics used by the home page.</summary>
    public static bool IsInProgress(ContentType type, string? status) =>
        type == ContentType.Book
            ? string.Equals(status, CurrentlyReading, StringComparison.OrdinalIgnoreCase)
            : string.Equals(status, CurrentlyWatching, StringComparison.OrdinalIgnoreCase);

    /// <summary>Localized label for a stored status value.</summary>
    public static string Label(string? status) => status switch
    {
        WantToRead => Localization.LocalizationService.Instance.T("status.wantToRead"),
        CurrentlyReading => Localization.LocalizationService.Instance.T("status.currentlyReading"),
        Finished => Localization.LocalizationService.Instance.T("status.finished"),
        Paused => Localization.LocalizationService.Instance.T("status.paused"),
        WantToWatch => Localization.LocalizationService.Instance.T("status.wantToWatch"),
        CurrentlyWatching => Localization.LocalizationService.Instance.T("status.currentlyWatching"),
        Watched => Localization.LocalizationService.Instance.T("status.watched"),
        _ => status ?? string.Empty
    };
}

public static class GenreCatalog
{
    public static IReadOnlyList<string> Books { get; } =
    [
        "Fiction", "Fantasy", "Detective", "Romance", "Drama", "Adventure",
        "Science Fiction", "Mystery", "Classics", "History", "Science", "Biography"
    ];

    public static IReadOnlyList<string> Movies { get; } =
    [
        "Action", "Adventure", "Animation", "Comedy", "Crime", "Documentary",
        "Drama", "Fantasy", "Horror", "Mystery", "Romance", "Science Fiction", "Thriller"
    ];

    public static IReadOnlyList<string> For(ContentType type) =>
        type switch
        {
            ContentType.Book => Books,
            ContentType.Series => Movies,
            _ => Movies
        };

    public static string[] Split(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? []
            : value.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static string Join(IEnumerable<string> values) =>
        string.Join('|', values.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct(StringComparer.OrdinalIgnoreCase));
}
