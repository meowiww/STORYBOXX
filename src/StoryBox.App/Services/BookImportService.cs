using System.Text;
using System.Text.RegularExpressions;
using StoryBox.Data;
using StoryBox.Models;
using StoryBox.Repositories;
using VersOne.Epub;

namespace StoryBox.Services;

public sealed record BookImportResult(Book Book, bool Created, string Message);

public interface IBookImportService
{
    Task<BookImportResult> ImportAsync(string sourcePath, CancellationToken ct = default);
}

/// <summary>
/// Imports user-owned TXT and EPUB files. Files are validated, copied into the STORYBOX data folder
/// under a generated safe name and registered once. No file is executed or interpreted as markup.
/// </summary>
public sealed class BookImportService(
    AppPaths paths,
    IBookRepository books,
    ICoverArtService coverArt,
    IBookContentService contentService,
    IAppLogger logger) : IBookImportService
{
    private const long MaxFileBytes = 80L * 1024 * 1024;

    private static readonly Regex GutenbergStart = new(
        @"\*\*\*\s*START OF (THE|THIS) PROJECT GUTENBERG EBOOK.*?\*\*\*",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex GutenbergEnd = new(
        @"\*\*\*\s*END OF (THE|THIS) PROJECT GUTENBERG EBOOK.*",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public async Task<BookImportResult> ImportAsync(string sourcePath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
            throw new BookImportException("No file was selected.");

        string fullSource;
        try { fullSource = Path.GetFullPath(sourcePath); }
        catch { throw new BookImportException("The selected path is not valid."); }

        if (!File.Exists(fullSource))
            throw new BookImportException("The selected file no longer exists.");

        var info = new FileInfo(fullSource);
        if (info.Length == 0)
            throw new BookImportException("The selected file is empty.");
        if (info.Length > MaxFileBytes)
            throw new BookImportException("The selected file is larger than the 80 MB import limit.");

        string extension = Path.GetExtension(fullSource).ToLowerInvariant();
        if (extension is not (".txt" or ".epub"))
            throw new BookImportException("Only TXT and EPUB files can be imported as books.");

        var book = extension == ".epub"
            ? await ReadEpubMetadataAsync(fullSource, ct)
            : await ReadTextMetadataAsync(fullSource, ct);

        book.Title = Clamp(book.Title, 240);
        book.Author = Clamp(book.Author, 160);
        if (string.IsNullOrWhiteSpace(book.Title))
            book.Title = AppPaths.SafeFileName(Path.GetFileNameWithoutExtension(fullSource), "Untitled book");
        if (string.IsNullOrWhiteSpace(book.Author))
            book.Author = "Unknown author";

        var duplicate = await books.FindDuplicateAsync(book.Title, book.Author, ct);
        if (duplicate is not null)
            return new BookImportResult(duplicate, false, $"“{duplicate.Title}” is already in the catalogue.");

        ct.ThrowIfCancellationRequested();
        string storedFile = CopyIntoLibrary(fullSource, extension, book.Title);
        book.TextPath = paths.ToStoredPath(storedFile);
        book.TextFormat = extension == ".epub" ? "EPUB" : "TXT";

        try
        {
            // Validate the copied file can actually be parsed before it enters the catalogue.
            await contentService.LoadAsync(book, ct);
        }
        catch (Exception ex) when (ex is BookContentException or IOException)
        {
            SafeDelete(storedFile);
            throw new BookImportException(ex is BookContentException
                ? ex.Message
                : "The copied file could not be read. Check disk permissions and try again.");
        }

        book.CoverPath = await SaveCoverAsync(book, ct) ?? coverArt.EnsureBookCover(book);
        book.AddedAt = DateTime.UtcNow;
        book.IsDemo = false;
        var saved = await books.AddAsync(book, ct);
        logger.Log($"Imported book '{saved.Title}' from {extension} ({info.Length} bytes).");

        return new BookImportResult(saved, true, $"“{saved.Title}” was imported successfully.");
    }

    private async Task<Book> ReadEpubMetadataAsync(string path, CancellationToken ct)
    {
        EpubBook epub;
        try
        {
            epub = await Task.Run(() => EpubReader.ReadBookAsync(path), ct);
        }
        catch (Exception ex)
        {
            logger.Log($"EPUB import validation failed: {ex.Message}");
            throw new BookImportException("This EPUB file could not be opened. It may be damaged or DRM-protected.");
        }

        if (epub is null)
            throw new BookImportException("This EPUB file could not be opened.");
        if (epub.ReadingOrder.Count == 0 || epub.ReadingOrder.All(f => string.IsNullOrWhiteSpace(f.Content)))
            throw new BookImportException("This EPUB file does not contain readable chapters.");

        string description = (epub.Description ?? string.Empty).Trim();
        if (description.Length > 6000) description = description[..6000];

        var metadata = epub.Schema?.Package?.Metadata;
        var (genre, genres) = DeriveGenres(metadata?.Subjects?.Select(s => s.Subject));
        string language = MapLanguage(metadata?.Languages?.FirstOrDefault()?.Language);
        int? publicationYear = ParseYear(metadata?.Dates?.FirstOrDefault()?.Date);

        var book = new Book
        {
            Title = (epub.Title ?? string.Empty).Trim(),
            Author = (epub.Author ?? string.Empty).Trim(),
            Description = description,
            Genre = genre,
            Genres = genres,
            Language = language,
            PublicationYear = publicationYear,
            PageCount = null,
            Rating = 0,
            Popularity = 0,
            IsDemo = false
        };

        if (epub.CoverImage is { Length: > 0 } cover)
        {
            string? saved = coverArt.SaveExternalCover(cover, $"epub-{book.Title}");
            if (saved is not null) book.CoverPath = saved;
        }

        return book;
    }

    private async Task<Book> ReadTextMetadataAsync(string path, CancellationToken ct)
    {
        string text;
        await using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true))
        using (var reader = new StreamReader(stream, Encoding.UTF8, true))
        {
            var buffer = new char[200_000];
            int read = await reader.ReadAsync(buffer, ct);
            text = new string(buffer, 0, read);
        }

        int control = text.Count(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t'));
        if (text.Length > 200 && control > text.Length / 50)
            throw new BookImportException("This file does not look like a plain-text book.");

        string title = AppPaths.SafeFileName(Path.GetFileNameWithoutExtension(path), "Untitled book");
        string author = string.Empty;
        string description = string.Empty;

        foreach (var rawLine in text.Replace("\r\n", "\n").Split('\n').Take(80))
        {
            string line = rawLine.Trim();
            if (line.StartsWith("Title:", StringComparison.OrdinalIgnoreCase) && title.Length > 0)
                title = line[6..].Trim();
            else if (line.StartsWith("Author:", StringComparison.OrdinalIgnoreCase))
                author = line[7..].Trim();
            else if (description.Length == 0 && line.Length > 80 && !line.StartsWith("***", StringComparison.Ordinal))
                description = line;
        }

        if (description.Length == 0)
        {
            string body = GutenbergEnd.Replace(GutenbergStart.Replace(text, " "), " ");
            var paragraph = Regex.Split(body, @"\n\s*\n")
                .Select(p => Regex.Replace(p, @"\s+", " ").Trim())
                .FirstOrDefault(p => p.Length > 80 && !p.StartsWith("Title:", StringComparison.OrdinalIgnoreCase));
            description = paragraph ?? string.Empty;
        }

        if (description.Length > 500) description = description[..500].TrimEnd() + "…";

        int estimatedPages = Math.Max(1, (int)(new FileInfo(path).Length / 1900));
        return new Book
        {
            Title = title.Trim(),
            Author = author.Trim(),
            Description = description,
            Genre = "General",
            Genres = string.Empty,
            Language = "Unknown",
            PageCount = estimatedPages,
            Rating = 0,
            Popularity = 0,
            IsDemo = false
        };
    }

    private static readonly (string Keyword, string Genre)[] GenreHints =
    [
        ("science fiction", "Science Fiction"),
        ("fantasy", "Fantasy"),
        ("detective", "Detective"),
        ("mystery", "Mystery"),
        ("romance", "Romance"),
        ("love stories", "Romance"),
        ("drama", "Drama"),
        ("adventure", "Adventure"),
        ("sea stories", "Adventure"),
        ("history", "History"),
        ("biography", "Biography"),
        ("classic", "Classics"),
        ("fiction", "Fiction")
    ];

    private static (string Genre, string Genres) DeriveGenres(IEnumerable<string?>? subjects)
    {
        var found = new List<string>();
        foreach (string subject in subjects?.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.ToLowerInvariant()) ?? [])
        {
            foreach (var (keyword, genre) in GenreHints)
            {
                if (subject.Contains(keyword, StringComparison.Ordinal) &&
                    !found.Contains(genre, StringComparer.OrdinalIgnoreCase))
                {
                    found.Add(genre);
                }
            }
        }

        if (found.Count == 0) return (string.Empty, string.Empty);
        return (found[0], GenreCatalog.Join(found.Take(4)));
    }

    private static string MapLanguage(string? code)
    {
        string normalized = (code ?? string.Empty).Trim().ToLowerInvariant();
        if (normalized.Length == 0) return "Unknown";
        if (normalized.StartsWith("en", StringComparison.Ordinal)) return "English";
        if (normalized.StartsWith("ru", StringComparison.Ordinal)) return "Russian";
        if (normalized.StartsWith("fr", StringComparison.Ordinal)) return "French";
        if (normalized.StartsWith("de", StringComparison.Ordinal)) return "German";
        if (normalized.StartsWith("es", StringComparison.Ordinal)) return "Spanish";
        if (normalized.StartsWith("it", StringComparison.Ordinal)) return "Italian";
        return code!.Trim();
    }

    private static int? ParseYear(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var match = Regex.Match(value, @"\b(1[0-9]{3}|20[0-9]{2})\b");
        return match.Success && int.TryParse(match.Value, out int year) ? year : null;
    }

    private string CopyIntoLibrary(string source, string extension, string title)
    {
        Directory.CreateDirectory(paths.Books);
        string stem = AppPaths.SafeFileName(title, "book");
        if (stem.Length > 60) stem = stem[..60].Trim();
        string target = Path.Combine(paths.Books, $"{stem}-{Guid.NewGuid():N}"[..Math.Min(96, stem.Length + 9)] + extension);
        File.Copy(source, target, overwrite: false);
        return target;
    }

    private async Task<string?> SaveCoverAsync(Book book, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(book.CoverPath)) return book.CoverPath;

        if (book.TextFormat == "EPUB")
        {
            try
            {
                var epub = await Task.Run(() => EpubReader.ReadBookAsync(paths.ResolveReadableFile(book.TextPath)!), ct);
                if (epub?.CoverImage is { Length: > 0 } bytes)
                    return coverArt.SaveExternalCover(bytes, $"epub-{book.Title}");
            }
            catch (Exception ex)
            {
                logger.Log($"EPUB cover extraction failed: {ex.Message}");
            }
        }

        return null;
    }

    private void SafeDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) { logger.Log($"Could not delete rejected import: {ex.Message}"); }
    }

    private static string Clamp(string? value, int max)
    {
        string text = (value ?? string.Empty).Trim();
        return text.Length <= max ? text : text[..max].Trim();
    }
}

public sealed class BookImportException(string message) : Exception(message);
