using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace StoryBox.Models;

public class Movie
{
    public int Id { get; set; }

    [MaxLength(120)]
    public string? ExternalId { get; set; }

    [Required, MaxLength(240)]
    public string Title { get; set; } = string.Empty;

    [MaxLength(240)]
    public string? OriginalTitle { get; set; }

    [MaxLength(6000)]
    public string Description { get; set; } = string.Empty;

    [MaxLength(600)]
    public string? PosterPath { get; set; }

    public DateTime? ReleaseDate { get; set; }

    [MaxLength(160)]
    public string Director { get; set; } = string.Empty;

    [MaxLength(800)]
    public string Cast { get; set; } = string.Empty;

    [MaxLength(80)]
    public string Genre { get; set; } = string.Empty;

    /// <summary>Pipe-separated list of genres.</summary>
    [MaxLength(300)]
    public string Genres { get; set; } = string.Empty;

    public int RuntimeMinutes { get; set; }

    [MaxLength(60)]
    public string Language { get; set; } = "English";

    [MaxLength(80)]
    public string? Country { get; set; }

    public double Rating { get; set; }

    public int Popularity { get; set; }

    [MaxLength(500)]
    public string? SourceUrl { get; set; }

    /// <summary>Absolute path to a user-owned video file, or a relative path inside the data folder.</summary>
    [MaxLength(1000)]
    public string? VideoPath { get; set; }

    [MaxLength(300)]
    public string? VideoNote { get; set; }

    public bool IsDemo { get; set; }

    /// <summary>True for a TV series that plays in the STORYBOX cinema. Episodes are stored as child movies.</summary>
    public bool IsSeries { get; set; }

    /// <summary>Parent series id for episode rows. Null for top-level films and series entries.</summary>
    public int? SeriesId { get; set; }

    public int? SeasonNumber { get; set; }

    public int? EpisodeNumber { get; set; }

    public string? SeriesStatus { get; set; }

    public string? Network { get; set; }

    public string? SeriesNote { get; set; }

    /// <summary>Дата завершения сериала (null, если сериал ещё идёт).</summary>
    public DateTime? EndedDate { get; set; }

    /// <summary>Официальный сайт сериала.</summary>
    [MaxLength(500)]
    public string? OfficialSite { get; set; }

    public DateTime AddedAt { get; set; } = DateTime.UtcNow;

    [NotMapped]
    public IReadOnlyList<string> GenreList => GenreCatalog.Split(Genres);

    [NotMapped]
    public IReadOnlyList<string> CastList => string.IsNullOrWhiteSpace(Cast)
        ? []
        : Cast.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    [NotMapped]
    public bool HasVideo => !string.IsNullOrWhiteSpace(VideoPath);

    [NotMapped]
    public string YearText => ReleaseDate?.Year.ToString() ?? "Year unknown";

    [NotMapped]
    public string RatingText => Rating > 0 ? Rating.ToString("0.0") : "—";

    [NotMapped]
    public string RuntimeText
    {
        get
        {
            if (RuntimeMinutes <= 0) return "Runtime unknown";
            int h = RuntimeMinutes / 60;
            int m = RuntimeMinutes % 60;
            return h > 0 ? $"{h} h {m:00} min" : $"{m} min";
        }
    }

    [NotMapped]
    public string EndedDateText => EndedDate?.ToString("dd MMM yyyy") ?? string.Empty;

    [NotMapped]
    public bool HasEndedDate => EndedDate is not null;
}
