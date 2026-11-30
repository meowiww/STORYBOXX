using System.Net;
using System.Text.Json;
using StoryBox.Data;
using StoryBox.Models;
using StoryBox.Repositories;

namespace StoryBox.Services;

public sealed record OpenLibraryResult(
    string WorkKey,
    string Title,
    string Author,
    int? Year,
    int? CoverId,
    string Subject,
    int EditionCount,
    string Language);

public sealed record OpenLibraryImportResult(Book Book, bool Created, string Message);

public interface IOpenLibraryService
{
    Task<IReadOnlyList<OpenLibraryResult>> SearchAsync(string query, CancellationToken ct = default);
    Task<OpenLibraryImportResult> ImportAsync(OpenLibraryResult result, CancellationToken ct = default);
}

/// <summary>
/// Real metadata lookup against the Open Library public API. STORYBOX never invents catalogue
/// entries: when the API is unreachable the UI shows an offline/error state instead of fake results.
/// </summary>
public sealed class OpenLibraryService(
    HttpClient http,
    IBookRepository books,
    ICoverArtService coverArt,
    IAppLogger logger) : IOpenLibraryService
{
    private const string SearchBase = "https://openlibrary.org/search.json";
    private const string WorkBase = "https://openlibrary.org";

    public async Task<IReadOnlyList<OpenLibraryResult>> SearchAsync(string query, CancellationToken ct = default)
    {
        query = (query ?? string.Empty).Trim();
        if (query.Length < 2) return [];
        if (query.Length > 160) query = query[..160];

        string url = $"{SearchBase}?q={Uri.EscapeDataString(query)}&limit=24" +
                     "&fields=key,title,author_name,first_publish_year,cover_i,subject,edition_count,language,number_of_pages_median,isbn";

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("STORYBOX/1.0 (desktop reading app)");
        using var response = await SendAsync(request, ct);

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        if (!document.RootElement.TryGetProperty("docs", out var docs) || docs.ValueKind != JsonValueKind.Array)
            return [];

        var results = new List<OpenLibraryResult>();
        foreach (var doc in docs.EnumerateArray())
        {
            string key = GetString(doc, "key");
            string title = GetString(doc, "title");
            if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(title)) continue;

            string author = "Unknown author";
            if (doc.TryGetProperty("author_name", out var authors) && authors.ValueKind == JsonValueKind.Array)
            {
                var names = authors.EnumerateArray()
                    .Where(a => a.ValueKind == JsonValueKind.String)
                    .Select(a => a.GetString())
                    .Where(a => !string.IsNullOrWhiteSpace(a))
                    .Take(3)
                    .ToList();
                if (names.Count > 0) author = string.Join(", ", names!);
            }

            int? year = doc.TryGetProperty("first_publish_year", out var y) && y.TryGetInt32(out int parsedYear) ? parsedYear : null;
            int? coverId = doc.TryGetProperty("cover_i", out var c) && c.TryGetInt32(out int parsedCover) ? parsedCover : null;
            int editions = doc.TryGetProperty("edition_count", out var e) && e.TryGetInt32(out int parsedEditions) ? parsedEditions : 0;
            string subject = "General";
            if (doc.TryGetProperty("subject", out var subjects) && subjects.ValueKind == JsonValueKind.Array)
            {
                subject = subjects.EnumerateArray()
                    .Where(s => s.ValueKind == JsonValueKind.String)
                    .Select(s => s.GetString()!)
                    .FirstOrDefault(IsKnownGenre) ?? "General";
            }

            results.Add(new OpenLibraryResult(key, title.Trim(), author, year, coverId, subject, editions,
                MapLanguage(doc)));
        }

        return results
            .GroupBy(r => r.WorkKey, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();
    }

    public async Task<OpenLibraryImportResult> ImportAsync(OpenLibraryResult result, CancellationToken ct = default)
    {
        if (result is null) throw new ExternalCatalogException("No Open Library title was selected.");
        string externalId = $"openlibrary:{result.WorkKey}";

        var existing = await books.GetByExternalIdAsync(externalId, ct);
        if (existing is not null)
            return new OpenLibraryImportResult(existing, false, $"“{existing.Title}” is already in the catalogue.");

        string description = string.Empty;
        var subjects = new List<string>();
        int? pageCount = null;
        string? isbn = null;

        string workUrl = $"{WorkBase}{result.WorkKey}.json";
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, workUrl);
            request.Headers.UserAgent.ParseAdd("STORYBOX/1.0 (desktop reading app)");
            using var response = await SendAsync(request, ct);
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            var root = document.RootElement;

            if (root.TryGetProperty("description", out var desc))
            {
                description = desc.ValueKind == JsonValueKind.String
                    ? desc.GetString() ?? string.Empty
                    : desc.ValueKind == JsonValueKind.Object && desc.TryGetProperty("value", out var value)
                        ? value.GetString() ?? string.Empty
                        : string.Empty;
            }

            if (root.TryGetProperty("subjects", out var subjectArray) && subjectArray.ValueKind == JsonValueKind.Array)
            {
                subjects = subjectArray.EnumerateArray()
                    .Where(s => s.ValueKind == JsonValueKind.String)
                    .Select(s => s.GetString()!)
                    .Take(40)
                    .ToList();
            }
        }
        catch (ExternalCatalogException ex)
        {
            // The search data is still enough to create an honest catalogue entry; record the limitation.
            logger.Log($"Open Library work details unavailable for {result.WorkKey}: {ex.Message}");
        }

        description = CleanText(description, 6000);
        if (string.IsNullOrWhiteSpace(description))
            description = "Open Library does not provide a description for this work. Use “View source” to read more on openlibrary.org.";

        string genre = result.Subject;
        if (genre == "General")
            genre = subjects.FirstOrDefault(IsKnownGenre) ?? "General";
        var genres = subjects.Where(IsKnownGenre).Distinct(StringComparer.OrdinalIgnoreCase).Take(3).ToList();
        if (genres.Count == 0 && genre != "General") genres.Add(genre);

        var book = new Book
        {
            ExternalId = externalId,
            Title = CleanText(result.Title, 240),
            Author = CleanText(result.Author, 160),
            Description = description,
            PublicationYear = result.Year,
            Genre = genre,
            Genres = GenreCatalog.Join(genres),
            Language = result.Language,
            ISBN = isbn,
            PageCount = pageCount,
            Rating = 0,
            Popularity = Math.Clamp(result.EditionCount, 0, 5000),
            SourceUrl = $"{WorkBase}{result.WorkKey}",
            TextFormat = "TXT",
            IsDemo = false,
            AddedAt = DateTime.UtcNow
        };

        if (result.CoverId is { } coverId && coverId > 0)
        {
            try
            {
                using var coverResponse = await http.GetAsync(
                    $"https://covers.openlibrary.org/b/id/{coverId}-L.jpg", HttpCompletionOption.ResponseHeadersRead, ct);
                if (coverResponse.IsSuccessStatusCode)
                {
                    byte[] bytes = await coverResponse.Content.ReadAsByteArrayAsync(ct);
                    book.CoverPath = coverArt.SaveExternalCover(bytes, $"ol-{result.CoverId}");
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                logger.Log($"Open Library cover download failed: {ex.Message}");
            }
        }

        book.CoverPath ??= coverArt.EnsureBookCover(book);
        var saved = await books.AddAsync(book, ct);
        logger.Log($"Imported Open Library work {externalId}.");
        return new OpenLibraryImportResult(saved, true, $"“{saved.Title}” was added from Open Library.");
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        try
        {
            var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                response.Dispose();
                throw new ExternalCatalogException("Open Library could not find that title.");
            }
            if ((int)response.StatusCode == 429)
            {
                response.Dispose();
                throw new ExternalCatalogException("Open Library is rate-limiting requests. Please wait a minute and try again.");
            }
            if (!response.IsSuccessStatusCode)
            {
                response.Dispose();
                throw new ExternalCatalogException($"Open Library returned an error ({(int)response.StatusCode}). Try again later.");
            }
            return response;
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new ExternalCatalogException("Open Library did not respond in time. Check your connection and try again.");
        }
        catch (HttpRequestException)
        {
            throw new ExternalCatalogException("Open Library is unreachable. Check your internet connection and try again.");
        }
    }

    private static string GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    private static string MapLanguage(JsonElement doc)
    {
        if (!doc.TryGetProperty("language", out var languages) || languages.ValueKind != JsonValueKind.Array)
            return "Unknown";
        string code = languages.EnumerateArray()
            .Where(l => l.ValueKind == JsonValueKind.String)
            .Select(l => l.GetString()!)
            .FirstOrDefault() ?? string.Empty;
        return code.ToLowerInvariant() switch
        {
            "eng" => "English",
            "fre" or "fra" => "French",
            "ger" or "deu" => "German",
            "rus" => "Russian",
            "spa" => "Spanish",
            "ita" => "Italian",
            "por" => "Portuguese",
            "dut" or "nld" => "Dutch",
            "jpn" => "Japanese",
            "chi" or "zho" => "Chinese",
            _ => string.IsNullOrWhiteSpace(code) ? "Unknown" : code
        };
    }

    private static bool IsKnownGenre(string value) =>
        GenreCatalog.Books.Any(g => string.Equals(g, value, StringComparison.OrdinalIgnoreCase));

    private static string CleanText(string text, int max)
    {
        text = (text ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
        while (text.Contains("  ", StringComparison.Ordinal)) text = text.Replace("  ", " ");
        return text.Length <= max ? text : text[..max].Trim();
    }
}

public sealed class ExternalCatalogException(string message) : Exception(message);

/// <summary>Shared HttpClient with a bounded timeout, created once by the DI container.</summary>
public static class Http
{
    public static HttpClient Client { get; } = Create();

    private static HttpClient Create()
    {
        var client = new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(12)
        })
        {
            Timeout = TimeSpan.FromSeconds(25)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("STORYBOX/1.0 (Windows desktop app)");
        return client;
    }
}
