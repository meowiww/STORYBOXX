using System.ComponentModel.DataAnnotations;

namespace StoryBox.Models;

/// <summary>Marker for rows that belong to a single local account.</summary>
public interface IOwnedEntity
{
    int OwnerId { get; set; }
}

public class LibraryItem : IOwnedEntity
{
    public int Id { get; set; }
    public int OwnerId { get; set; }
    public ContentType ContentType { get; set; }
    public int ContentId { get; set; }

    [Required, MaxLength(40)]
    public string Status { get; set; } = LibraryStatuses.WantToRead;

    public DateTime DateAdded { get; set; } = DateTime.UtcNow;
}

public class FavoriteItem : IOwnedEntity
{
    public int Id { get; set; }
    public int OwnerId { get; set; }
    public ContentType ContentType { get; set; }
    public int ContentId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class ReadingProgress : IOwnedEntity
{
    public int Id { get; set; }
    public int OwnerId { get; set; }
    public int BookId { get; set; }
    public Book? Book { get; set; }
    public int CurrentPage { get; set; } = 1;
    public int TotalPages { get; set; }
    public double ProgressPercent { get; set; }
    public DateTime LastOpened { get; set; } = DateTime.UtcNow;
}

public class WatchingProgress : IOwnedEntity
{
    public int Id { get; set; }
    public int OwnerId { get; set; }
    public int MovieId { get; set; }
    public Movie? Movie { get; set; }
    public double PositionSeconds { get; set; }
    public double ProgressPercent { get; set; }
    public DateTime LastWatched { get; set; } = DateTime.UtcNow;
}

public class Bookmark : IOwnedEntity
{
    public int Id { get; set; }
    public int OwnerId { get; set; }
    public ContentType ContentType { get; set; }
    public int ContentId { get; set; }

    /// <summary>Page number for books, playback position in seconds for movies.</summary>
    public double Position { get; set; }

    [MaxLength(120)]
    public string Title { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class Note : IOwnedEntity
{
    public int Id { get; set; }
    public int OwnerId { get; set; }
    public int BookId { get; set; }
    public Book? Book { get; set; }
    public int PagePosition { get; set; } = 1;

    [Required, MaxLength(4000)]
    public string Text { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public class Review : IOwnedEntity
{
    public int Id { get; set; }
    public int OwnerId { get; set; }
    public ContentType ContentType { get; set; }
    public int ContentId { get; set; }

    /// <summary>1–5 stars, entered by the local user. No seeded or fabricated reviews exist.</summary>
    public int Rating { get; set; }

    [MaxLength(2000)]
    public string Text { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public class ReadingHistory : IOwnedEntity
{
    public int Id { get; set; }
    public int OwnerId { get; set; }
    public int BookId { get; set; }
    public Book? Book { get; set; }
    public int LastPage { get; set; } = 1;
    public int TotalPages { get; set; }
    public double ProgressPercent { get; set; }
    public DateTime LastOpened { get; set; } = DateTime.UtcNow;
}

public class WatchingHistory : IOwnedEntity
{
    public int Id { get; set; }
    public int OwnerId { get; set; }
    public int MovieId { get; set; }
    public Movie? Movie { get; set; }
    public double LastPosition { get; set; }
    public double ProgressPercent { get; set; }
    public DateTime LastWatched { get; set; } = DateTime.UtcNow;
}

public class UserProfile : IOwnedEntity
{
    public int Id { get; set; }
    public int OwnerId { get; set; }
    public string Name { get; set; } = "Reader";

    [MaxLength(600)]
    public string? AvatarPath { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class UserSettings : IOwnedEntity
{
    public int Id { get; set; }
    public int OwnerId { get; set; }
    public string Theme { get; set; } = "Dark";
    public double UiScale { get; set; } = 1.0;
    public double BaseFontSize { get; set; } = 14;
    public string ReaderFontFamily { get; set; } = "Lora";
    public double ReaderFontSize { get; set; } = 19;
    public double ReaderLineHeight { get; set; } = 1.75;
    public double ReaderTextWidth { get; set; } = 720;
    public string ReaderTheme { get; set; } = "Light";
    public int DefaultVolume { get; set; } = 80;
    public bool AutoResume { get; set; } = true;
    public bool AutoPlayNext { get; set; } = true;
    public string? StorageFolder { get; set; }

    /// <summary>Legacy developer key storage. No longer shown in the user interface.</summary>
    public string? TmdbApiKeyProtected { get; set; }

    public string Language { get; set; } = "Russian";
    public DateTime LastUpdated { get; set; } = DateTime.UtcNow;
}
