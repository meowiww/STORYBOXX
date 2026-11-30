using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace StoryBox.Models;

public class Book
{
    public int Id { get; set; }

    [MaxLength(120)]
    public string? ExternalId { get; set; }

    [Required, MaxLength(240)]
    public string Title { get; set; } = string.Empty;

    [Required, MaxLength(160)]
    public string Author { get; set; } = string.Empty;

    [MaxLength(6000)]
    public string Description { get; set; } = string.Empty;

    /// <summary>Relative path inside the STORYBOX data folder, or an absolute path for legacy data.</summary>
    [MaxLength(600)]
    public string? CoverPath { get; set; }

    public int? PublicationYear { get; set; }

    [MaxLength(80)]
    public string Genre { get; set; } = string.Empty;

    /// <summary>Pipe-separated list of genres.</summary>
    [MaxLength(300)]
    public string Genres { get; set; } = string.Empty;

    [MaxLength(60)]
    public string Language { get; set; } = "English";

    [MaxLength(24)]
    public string? ISBN { get; set; }

    public int? PageCount { get; set; }

    /// <summary>Catalog score on a 0–5 scale. Demo entries are clearly labelled in the UI.</summary>
    public double Rating { get; set; }

    public int Popularity { get; set; }

    [MaxLength(500)]
    public string? SourceUrl { get; set; }

    /// <summary>Relative path to the readable TXT/EPUB file, if one is available.</summary>
    [MaxLength(600)]
    public string? TextPath { get; set; }

    [MaxLength(10)]
    public string TextFormat { get; set; } = "TXT";

    public bool IsDemo { get; set; }

    public DateTime AddedAt { get; set; } = DateTime.UtcNow;

    [NotMapped]
    public IReadOnlyList<string> GenreList => GenreCatalog.Split(Genres);

    [NotMapped]
    public bool HasText => !string.IsNullOrWhiteSpace(TextPath);

    [NotMapped]
    public string YearText => PublicationYear?.ToString() ?? "Year unknown";

    [NotMapped]
    public string RatingText => Rating > 0 ? Rating.ToString("0.0") : "—";
}
