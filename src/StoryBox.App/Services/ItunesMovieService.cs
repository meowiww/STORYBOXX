using System.Net;
using System.Text.Json;
using StoryBox.Data;
using StoryBox.Localization;
using StoryBox.Models;
using StoryBox.Repositories;
using StoryBox.Services;

namespace StoryBox.Services;

/// <summary>
/// Результат поиска фильмов из iTunes Search API (без API-ключа).
/// </summary>
public sealed record ItunesMovieResult(
    long TrackId,
    string Title,
    string? ArtistName,
    string? PrimaryGenreName,
    DateTime? ReleaseDate,
    string? Overview,
    string? PosterUrl,
    string? SourceUrl);

public sealed record ItunesImportResult(Movie Movie, bool Created, string Message);

public interface IItunesMovieService
{
    Task<IReadOnlyList<ItunesMovieResult>> SearchAsync(string query, CancellationToken ct = default);
    Task<ItunesMovieResult?> GetAsync(long trackId, CancellationToken ct = default);
    Task<ItunesImportResult> ImportAsync(long trackId, CancellationToken ct = default);
}

/// <summary>
/// iTunes Search API — бесплатный каталог фильмов без API-ключа.
/// Описание подтягивается из Wikipedia REST (en → fallback ru).
/// </summary>
public sealed class ItunesMovieService(
    HttpClient http,
    IMovieRepository movies,
    ICoverArtService coverArt,
    IAppLogger logger) : IItunesMovieService
{
    private const string SearchBase = "https://itunes.apple.com/search";
    private const string LookupBase = "https://itunes.apple.com/lookup";
    private const string WikiBase = "https://{0}.wikipedia.org/api/rest_v1/page/summary/{1}";

    public async Task<IReadOnlyList<ItunesMovieResult>> SearchAsync(string query, CancellationToken ct = default)
    {
        var term = (query ?? string.Empty).Trim();
        if (term.Length < 2) return [];
        if (term.Length > 160) term = term[..160];

        var url = $"{SearchBase}?media=movie&entity=movie&term={Uri.EscapeDataString(term)}&limit=20";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("STORYBOX/1.0 (desktop library app)");

        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
        {
            logger.Log($"iTunes search responded with {(int)response.StatusCode} for '{term}'.");
            return [];
        }

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: ct);

        if (!document.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
            return [];

        var list = new List<ItunesMovieResult>();
        foreach (var item in results.EnumerateArray())
        {
            if (!item.TryGetProperty("trackId", out var idEl) || !idEl.TryGetInt64(out long trackId)) continue;
            string title = GetString(item, "trackName");
            if (string.IsNullOrWhiteSpace(title)) continue;

            string? artistName = GetStringOrNull(item, "artistName");
            string? genre = GetStringOrNull(item, "primaryGenreName");
            DateTime? releaseDate = null;
            if (item.TryGetProperty("releaseDate", out var rdEl) && rdEl.ValueKind == JsonValueKind.String)
            {
                var dateStr = rdEl.GetString();
                if (dateStr is { Length: >= 10 } && DateTime.TryParse(dateStr[..10], out var parsed))
                    releaseDate = parsed;
            }
            string? posterUrl = GetStringOrNull(item, "artworkUrl100")?.Replace("100x100", "600x600");
            string? sourceUrl = GetStringOrNull(item, "trackViewUrl");

            list.Add(new ItunesMovieResult(
                trackId,
                title.Trim(),
                artistName,
                genre,
                releaseDate,
                string.Empty, // описание заполняется через Wikipedia при импорте
                posterUrl,
                sourceUrl));
        }

        return list;
    }

    public async Task<ItunesMovieResult?> GetAsync(long trackId, CancellationToken ct = default)
    {
        var url = $"{LookupBase}?id={trackId}&entity=movie";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("STORYBOX/1.0 (desktop library app)");

        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode) return null;

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: ct);

        if (!document.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
            return null;

        foreach (var item in results.EnumerateArray())
        {
            if (!item.TryGetProperty("trackId", out var idEl) || !idEl.TryGetInt64(out long tid) || tid != trackId)
                continue;
            string title = GetString(item, "trackName");
            if (string.IsNullOrWhiteSpace(title)) continue;

            string? artistName = GetStringOrNull(item, "artistName");
            string? genre = GetStringOrNull(item, "primaryGenreName");
            DateTime? releaseDate = null;
            if (item.TryGetProperty("releaseDate", out var rdEl) && rdEl.ValueKind == JsonValueKind.String)
            {
                var dateStr = rdEl.GetString();
                if (dateStr is { Length: >= 10 } && DateTime.TryParse(dateStr[..10], out var parsed))
                    releaseDate = parsed;
            }
            string? posterUrl = GetStringOrNull(item, "artworkUrl100")?.Replace("100x100", "600x600");
            string? sourceUrl = GetStringOrNull(item, "trackViewUrl");
            string? overview = await FetchWikipediaSummaryAsync(title, ct);

            return new ItunesMovieResult(
                tid, title.Trim(), artistName, genre, releaseDate,
                overview ?? string.Empty, posterUrl, sourceUrl);
        }

        return null;
    }

    public async Task<ItunesImportResult> ImportAsync(long trackId, CancellationToken ct = default)
    {
        string externalId = $"itunes:{trackId}";
        var existing = await movies.GetByExternalIdAsync(externalId, ct);
        if (existing is not null)
            return new ItunesImportResult(existing, false, $"“{existing.Title}” уже в каталоге.");

        var detail = await GetAsync(trackId, ct);
        if (detail is null)
            throw new ExternalCatalogException("iTunes не вернул данные для этого фильма.");

        var posterPath = string.Empty;
        if (!string.IsNullOrWhiteSpace(detail.PosterUrl))
        {
            try
            {
                using var posterResponse = await http.GetAsync(detail.PosterUrl, HttpCompletionOption.ResponseHeadersRead, ct);
                if (posterResponse.IsSuccessStatusCode)
                {
                    byte[] bytes = await posterResponse.Content.ReadAsByteArrayAsync(ct);
                    posterPath = coverArt.SaveExternalCover(bytes, $"itunes-{trackId}") ?? string.Empty;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                logger.Log($"iTunes poster download failed: {ex.Message}");
            }
        }

        var movie = new Movie
        {
            ExternalId = externalId,
            Title = detail.Title,
            OriginalTitle = string.Empty,
            Description = string.IsNullOrWhiteSpace(detail.Overview)
                ? LocalizationService.Instance.T("movies.noDescription")
                : detail.Overview,
            PosterPath = string.IsNullOrWhiteSpace(posterPath) ? null : posterPath,
            ReleaseDate = detail.ReleaseDate,
            Director = string.IsNullOrWhiteSpace(detail.ArtistName) ? string.Empty : detail.ArtistName,
            Cast = string.Empty,
            Genre = string.IsNullOrWhiteSpace(detail.PrimaryGenreName) ? "General" : detail.PrimaryGenreName,
            Genres = string.IsNullOrWhiteSpace(detail.PrimaryGenreName) ? string.Empty : detail.PrimaryGenreName,
            Language = "Unknown",
            Country = null,
            Rating = 0,
            Popularity = 0,
            SourceUrl = detail.SourceUrl,
            IsDemo = false,
            IsSeries = false,
            AddedAt = DateTime.UtcNow,
            VideoNote = string.Empty
        };

        var saved = await movies.AddAsync(movie, ct);
        logger.Log($"Imported iTunes film {externalId}.");
        return new ItunesImportResult(saved, true, $"“{saved.Title}” добавлен из iTunes.");
    }

    private async Task<string?> FetchWikipediaSummaryAsync(string title, CancellationToken ct)
    {
        foreach (var lang in new[] { "en", "ru" })
        {
            try
            {
                var url = string.Format(WikiBase, lang, Uri.EscapeDataString(title));
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.UserAgent.ParseAdd("STORYBOX/1.0 (desktop library app)");
                using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
                if (!response.IsSuccessStatusCode) continue;

                await using var stream = await response.Content.ReadAsStreamAsync(ct);
                using var document = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                if (document.RootElement.TryGetProperty("extract", out var extract) && extract.ValueKind == JsonValueKind.String)
                {
                    var text = extract.GetString();
                    if (!string.IsNullOrWhiteSpace(text)) return text;
                }
            }
            catch
            {
                continue;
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
