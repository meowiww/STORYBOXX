using System.Net;
using System.Text.Json;
using StoryBox.Data;
using StoryBox.Localization;
using StoryBox.Models;
using StoryBox.Repositories;
using StoryBox.Services;

namespace StoryBox.Services;

/// <summary>
/// Результат поиска книг из Project Gutenberg (Gutendex API, без ключа).
/// </summary>
public sealed record GutendexBookResult(
    int Id,
    string Title,
    string? Author,
    int? CopyrightYear,
    string? CoverUrl,
    IReadOnlyList<string> Subjects,
    string? SourceUrl,
    string? DownloadUrl);

public sealed record GutendexImportResult(Book Book, bool Created, string Message);

public interface IGutendexService
{
    Task<IReadOnlyList<GutendexBookResult>> SearchAsync(string query, CancellationToken ct = default);
    Task<GutendexImportResult> ImportAsync(GutendexBookResult result, CancellationToken ct = default);
}

/// <summary>
/// Gutendex (Project Gutenberg) — бесплатный каталог книг в общественном достоянии без API-ключа.
/// </summary>
public sealed class GutendexService(
    HttpClient http,
    IBookRepository books,
    ICoverArtService coverArt,
    IAppLogger logger) : IGutendexService
{
    private const string SearchBase = "https://gutendex.com/books";

    public async Task<IReadOnlyList<GutendexBookResult>> SearchAsync(string query, CancellationToken ct = default)
    {
        var term = (query ?? string.Empty).Trim();
        if (term.Length < 2) return [];
        if (term.Length > 160) term = term[..160];

        var url = $"{SearchBase}?search={Uri.EscapeDataString(term)}";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("STORYBOX/1.0 (desktop library app)");

        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
        {
            logger.Log($"Gutendex responded with {(int)response.StatusCode} for '{term}'.");
            return [];
        }

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: ct);

        if (!document.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
            return [];

        var list = new List<GutendexBookResult>();
        foreach (var item in results.EnumerateArray())
        {
            if (!item.TryGetProperty("id", out var idEl) || !idEl.TryGetInt32(out int id)) continue;
            string title = GetString(item, "title");
            if (string.IsNullOrWhiteSpace(title)) continue;

            string? author = null;
            if (item.TryGetProperty("authors", out var authors) && authors.ValueKind == JsonValueKind.Array)
            {
                foreach (var a in authors.EnumerateArray())
                {
                    if (a.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String)
                    {
                        author = nameEl.GetString();
                        break;
                    }
                }
            }

            int? copyright = null;
            if (item.TryGetProperty("copyright", out var crEl) && crEl.ValueKind == JsonValueKind.String)
            {
                var crStr = crEl.GetString();
                if (crStr is { Length: >= 4 } && int.TryParse(crStr[..4], out int parsed)) copyright = parsed;
            }

            string? coverUrl = item.TryGetProperty("formats", out var fmtEl) && fmtEl.ValueKind == JsonValueKind.Object
                ? GetImageUrl(fmtEl)
                : null;

            var subjects = new List<string>();
            if (item.TryGetProperty("subjects", out var subjEl) && subjEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var s in subjEl.EnumerateArray())
                {
                    if (s.ValueKind == JsonValueKind.String)
                    {
                        var subj = s.GetString();
                        if (!string.IsNullOrWhiteSpace(subj)) subjects.Add(subj);
                    }
                }
            }

            string? downloadUrl = GetDownloadUrl(fmtEl);
            string? sourceUrl = $"https://www.gutenberg.org/ebooks/{id}";

            list.Add(new GutendexBookResult(
                id, title.Trim(), author, copyright, coverUrl,
                subjects, sourceUrl, downloadUrl));
        }

        return list;
    }

    public async Task<GutendexImportResult> ImportAsync(GutendexBookResult result, CancellationToken ct = default)
    {
        string externalId = $"gutenberg:{result.Id}";
        var existing = await books.GetByExternalIdAsync(externalId, ct);
        if (existing is not null)
            return new GutendexImportResult(existing, false, $"“{existing.Title}” уже в каталоге.");

        string coverPath = string.Empty;
        if (!string.IsNullOrWhiteSpace(result.CoverUrl))
        {
            try
            {
                using var coverResponse = await http.GetAsync(result.CoverUrl, HttpCompletionOption.ResponseHeadersRead, ct);
                if (coverResponse.IsSuccessStatusCode)
                {
                    byte[] bytes = await coverResponse.Content.ReadAsByteArrayAsync(ct);
                    coverPath = coverArt.SaveExternalCover(bytes, $"gutenberg-{result.Id}") ?? string.Empty;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                logger.Log($"Gutendex cover download failed: {ex.Message}");
            }
        }

        var genres = result.Subjects.Where(s => GenreCatalog.Books.Any(g =>
            string.Equals(g, s, StringComparison.OrdinalIgnoreCase))).Take(3).ToList();
        string genre = genres.Count > 0 ? genres[0] : (result.Subjects.Count > 0 ? result.Subjects[0] : "General");

        var book = new Book
        {
            ExternalId = externalId,
            Title = result.Title,
            Author = result.Author ?? "Unknown author",
            Description = string.IsNullOrWhiteSpace(result.DownloadUrl)
                ? LocalizationService.Instance.T("books.noDescription")
                : $"Проект Gutenberg. Книга доступна для свободного скачивания. Источник: {result.SourceUrl}",
            PublicationYear = result.CopyrightYear,
            Genre = genre,
            Genres = GenreCatalog.Join(genres),
            Language = "Unknown",
            PageCount = null,
            Rating = 0,
            Popularity = 0,
            SourceUrl = result.SourceUrl,
            TextPath = result.DownloadUrl,
            TextFormat = result.DownloadUrl?.EndsWith(".epub", StringComparison.OrdinalIgnoreCase) == true ? "EPUB" : "TXT",
            IsDemo = false,
            AddedAt = DateTime.UtcNow
        };

        if (string.IsNullOrWhiteSpace(coverPath))
            coverPath = coverArt.EnsureBookCover(book);
        book.CoverPath = coverPath;

        var saved = await books.AddAsync(book, ct);
        logger.Log($"Imported Gutendex book {externalId}.");
        return new GutendexImportResult(saved, true, $"“{saved.Title}” добавлен из Gutendex.");
    }

    private static string? GetImageUrl(JsonElement formats)
    {
        foreach (var prop in formats.EnumerateObject())
        {
            if (prop.Value.ValueKind == JsonValueKind.String)
            {
                var url = prop.Value.GetString() ?? string.Empty;
                if (url.Contains("image/jpeg", StringComparison.OrdinalIgnoreCase) ||
                    url.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ||
                    url.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase))
                    return url;
            }
        }
        return null;
    }

    private static string? GetDownloadUrl(JsonElement formats)
    {
        foreach (var prop in formats.EnumerateObject())
        {
            if (prop.Value.ValueKind == JsonValueKind.String)
            {
                var url = prop.Value.GetString() ?? string.Empty;
                if (url.EndsWith(".epub", StringComparison.OrdinalIgnoreCase) ||
                    url.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
                    return url;
            }
        }
        return null;
    }

    private static string GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    private static string? GetStringOrNull(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
