namespace StoryBox.Models;

public sealed class BookFilter
{
    public string? Query { get; set; }
    public List<string> Genres { get; } = [];
    public int? YearFrom { get; set; }
    public int? YearTo { get; set; }
    public string? Language { get; set; }
    public double? MinRating { get; set; }
    public string? Author { get; set; }
    public string? ReadingStatus { get; set; }
    public string Sort { get; set; } = BookSort.Popularity;

    public bool HasActiveFilters =>
        Genres.Count > 0 || YearFrom.HasValue || YearTo.HasValue ||
        !string.IsNullOrWhiteSpace(Language) || MinRating.HasValue ||
        !string.IsNullOrWhiteSpace(Author) || !string.IsNullOrWhiteSpace(ReadingStatus);

    public void Reset()
    {
        Query = null;
        Genres.Clear();
        YearFrom = null;
        YearTo = null;
        Language = null;
        MinRating = null;
        Author = null;
        ReadingStatus = null;
        Sort = BookSort.Popularity;
    }
}

public static class BookSort
{
    public const string Popularity = "Popularity";
    public const string Rating = "Rating";
    public const string TitleAsc = "Title A–Z";
    public const string TitleDesc = "Title Z–A";
    public const string Newest = "Newest";
    public const string Oldest = "Oldest";

    public static IReadOnlyList<string> All { get; } = [Popularity, Rating, TitleAsc, TitleDesc, Newest, Oldest];
}

public sealed class MovieFilter
{
    public string? Query { get; set; }
    public List<string> Genres { get; } = [];
    public int? YearFrom { get; set; }
    public int? YearTo { get; set; }
    public string? Language { get; set; }
    public double? MinRating { get; set; }
    public int? MinRuntime { get; set; }
    public int? MaxRuntime { get; set; }
    public string? WatchingStatus { get; set; }
    public string Sort { get; set; } = MovieSort.Popularity;

    public bool HasActiveFilters =>
        Genres.Count > 0 || YearFrom.HasValue || YearTo.HasValue ||
        !string.IsNullOrWhiteSpace(Language) || MinRating.HasValue ||
        MinRuntime.HasValue || MaxRuntime.HasValue || !string.IsNullOrWhiteSpace(WatchingStatus);

    /// <summary>Null means the plain film catalogue; true means the TV series catalogue.</summary>
    public bool? ContentIsSeries { get; set; }

    /// <summary>Restricts the query to the episodes of a single series.</summary>
    public int? SeriesId { get; set; }

    public void Reset()
    {
        Query = null;
        Genres.Clear();
        YearFrom = null;
        YearTo = null;
        Language = null;
        MinRating = null;
        MinRuntime = null;
        MaxRuntime = null;
        WatchingStatus = null;
        ContentIsSeries = null;
        SeriesId = null;
        Sort = MovieSort.Popularity;
    }
}

public static class MovieSort
{
    public const string Popularity = "Popularity";
    public const string Rating = "Rating";
    public const string ReleaseDate = "Release Date";
    public const string TitleAsc = "Title A–Z";
    public const string TitleDesc = "Title Z–A";

    public static IReadOnlyList<string> All { get; } = [Popularity, Rating, ReleaseDate, TitleAsc, TitleDesc];
}
