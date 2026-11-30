using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using StoryBox.Data;
using StoryBox.Models;
using StoryBox.Repositories;

namespace StoryBox.Services;

public sealed record TmdbMovieResult(
    int Id,
    string Title,
    string OriginalTitle,
    int? Year,
    string Overview,
    string PosterUrl,
    double Rating,
    int Popularity);

public sealed record TmdbImportResult(Movie Movie, bool Created, string Message);

public interface ITmdbService
{
    bool HasKey { get; }
    string KeyHint { get; }
    Task SaveKeyAsync(string key, CancellationToken ct = default);
    Task RemoveKeyAsync(CancellationToken ct = default);
    Task TestKeyAsync(CancellationToken ct = default);
    Task<IReadOnlyList<TmdbMovieResult>> SearchAsync(string query, CancellationToken ct = default);
    Task<TmdbMovieResult> GetAsync(int movieId, CancellationToken ct = default);
    Task<TmdbImportResult> ImportAsync(int movieId, CancellationToken ct = default);
}

/// <summary>
/// TMDB integration with a user-supplied API key. The key is protected with Windows DPAPI for the
/// current Windows account and is never written to logs or source control.
/// This is a desktop client; TMDB recommends server-side key handling for distributed apps.
/// </summary>
public sealed class TmdbService(
    HttpClient http,
    ISettingsService settings,
    IMovieRepository movies,
    ICoverArtService coverArt,
    IAppLogger logger) : ITmdbService
{
    private const string ApiBase = "https://api.themoviedb.org/3";

    public bool HasKey => !string.IsNullOrWhiteSpace(settings.Current.TmdbApiKeyProtected);

    public string KeyHint
    {
        get
        {
            string? key = UnprotectKey();
            if (string.IsNullOrWhiteSpace(key)) return "Not configured";
            return key.Length <= 4 ? "••••" : $"••••••••{key[^4..]}";
        }
    }

    public async Task SaveKeyAsync(string key, CancellationToken ct = default)
    {
        key = (key ?? string.Empty).Trim();
        if (key.Length is < 16 or > 400)
            throw new ExternalCatalogException("A TMDB API key should contain between 16 and 400 characters.");
        if (key.Any(char.IsWhiteSpace))
            throw new ExternalCatalogException("The TMDB API key must not contain spaces.");

        await TestKeyCoreAsync(key, ct);
        settings.Current.TmdbApiKeyProtected = Protect(key);
        await settings.SaveAsync(ct);
        logger.Log("TMDB API key saved (protected with DPAPI).");
    }

    public async Task RemoveKeyAsync(CancellationToken ct = default)
    {
        settings.Current.TmdbApiKeyProtected = null;
        await settings.SaveAsync(ct);
        logger.Log("TMDB API key removed.");
    }

    public async Task TestKeyAsync(CancellationToken ct = default)
    {
        string? key = UnprotectKey();
        if (string.IsNullOrWhiteSpace(key))
            throw new ExternalCatalogException("Add a TMDB API key in Settings before using film discovery.");
        await TestKeyCoreAsync(key, ct);
    }

    public async Task<IReadOnlyList<TmdbMovieResult>> SearchAsync(string query, CancellationToken ct = default)
    {
        query = (query ?? string.Empty).Trim();
        if (query.Length < 2) return [];
        if (query.Length > 160) query = query[..160];

        using var request = BuildRequest($"/search/movie?query={Uri.EscapeDataString(query)}&include_adult=false&language=en-US&page=1");
        using var response = await SendAsync(request, ct);
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: ct);

        if (!document.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
            return [];

        var list = new List<TmdbMovieResult>();
        foreach (var item in results.EnumerateArray())
        {
            if (!item.TryGetProperty("id", out var idElement) || !idElement.TryGetInt32(out int id)) continue;
            string title = GetString(item, "title");
            if (string.IsNullOrWhiteSpace(title)) continue;

            string date = GetString(item, "release_date");
            int? year = date.Length >= 4 && int.TryParse(date[..4], out int y) ? y : null;
            string posterPath = GetString(item, "poster_path");
            double rating = item.TryGetProperty("vote_average", out var vote) && vote.TryGetDouble(out double r) ? r : 0;
            int popularity = item.TryGetProperty("popularity", out var pop) && pop.TryGetDouble(out double p)
                ? (int)Math.Clamp(p, 0, int.MaxValue)
                : 0;

            list.Add(new TmdbMovieResult(id, title.Trim(), GetString(item, "original_title"), year,
                GetString(item, "overview"), posterPath.Length > 0 ? $"https://image.tmdb.org/t/p/w342{posterPath}" : string.Empty,
                Math.Round(rating / 2, 1), popularity));
        }
        return list;
    }

    public async Task<TmdbMovieResult> GetAsync(int movieId, CancellationToken ct = default)
    {
        if (movieId <= 0) throw new ExternalCatalogException("Invalid TMDB film identifier.");
        using var request = BuildRequest($"/movie/{movieId}?language=en-US");
        using var response = await SendAsync(request, ct);
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var root = document.RootElement;

        string date = GetString(root, "release_date");
        int? year = date.Length >= 4 && int.TryParse(date[..4], out int y) ? y : null;
        double rating = root.TryGetProperty("vote_average", out var vote) && vote.TryGetDouble(out double r) ? r : 0;
        int popularity = root.TryGetProperty("popularity", out var pop) && pop.TryGetDouble(out double p)
            ? (int)Math.Clamp(p, 0, int.MaxValue)
            : 0;
        string posterPath = GetString(root, "poster_path");

        return new TmdbMovieResult(movieId, GetString(root, "title"), GetString(root, "original_title"), year,
            GetString(root, "overview"),
            posterPath.Length > 0 ? $"https://image.tmdb.org/t/p/w500{posterPath}" : string.Empty,
            Math.Round(rating / 2, 1), popularity);
    }

    public async Task<TmdbImportResult> ImportAsync(int movieId, CancellationToken ct = default)
    {
        if (!HasKey)
            throw new ExternalCatalogException("Add a TMDB API key in Settings to import films.");
        if (movieId <= 0) throw new ExternalCatalogException("Invalid TMDB film identifier.");
        string externalId = $"tmdb:{movieId}";

        var existing = await movies.GetByExternalIdAsync(externalId, ct);
        if (existing is not null)
            return new TmdbImportResult(existing, false, $"“{existing.Title}” is already in the catalogue.");

        using var request = BuildRequest($"/movie/{movieId}?language=en-US&append_to_response=credits");
        using var response = await SendAsync(request, ct);
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var root = document.RootElement;

        string title = GetString(root, "title");
        if (string.IsNullOrWhiteSpace(title))
            throw new ExternalCatalogException("TMDB returned no title for this film.");

        var genres = new List<string>();
        if (root.TryGetProperty("genres", out var genreArray) && genreArray.ValueKind == JsonValueKind.Array)
        {
            foreach (var genre in genreArray.EnumerateArray())
            {
                string name = GetString(genre, "name");
                if (!string.IsNullOrWhiteSpace(name)) genres.Add(name);
            }
        }

        string director = "Unknown director";
        var cast = new List<string>();
        if (root.TryGetProperty("credits", out var credits))
        {
            if (credits.TryGetProperty("crew", out var crew) && crew.ValueKind == JsonValueKind.Array)
            {
                var directors = crew.EnumerateArray()
                    .Where(c => string.Equals(GetString(c, "job"), "Director", StringComparison.OrdinalIgnoreCase))
                    .Select(c => GetString(c, "name"))
                    .Where(n => !string.IsNullOrWhiteSpace(n))
                    .Take(3)
                    .ToList();
                if (directors.Count > 0) director = string.Join(", ", directors);
            }
            if (credits.TryGetProperty("cast", out var castArray) && castArray.ValueKind == JsonValueKind.Array)
            {
                cast = castArray.EnumerateArray()
                    .OrderBy(c => c.TryGetProperty("order", out var order) && order.TryGetInt32(out int o) ? o : int.MaxValue)
                    .Select(c => GetString(c, "name"))
                    .Where(n => !string.IsNullOrWhiteSpace(n))
                    .Take(8)
                    .ToList();
            }
        }

        string date = GetString(root, "release_date");
        DateTime? release = DateTime.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var parsed) ? parsed : null;
        int runtime = root.TryGetProperty("runtime", out var runtimeElement) && runtimeElement.TryGetInt32(out int rt) ? rt : 0;
        double vote = root.TryGetProperty("vote_average", out var voteElement) && voteElement.TryGetDouble(out double v) ? v : 0;
        int popularity = root.TryGetProperty("popularity", out var pop) && pop.TryGetDouble(out double p)
            ? (int)Math.Clamp(p, 0, int.MaxValue) : 0;
        string posterPath = GetString(root, "poster_path");
        string overview = GetString(root, "overview").Trim();
        string country = string.Empty;
        if (root.TryGetProperty("production_countries", out var countries) && countries.ValueKind == JsonValueKind.Array)
            country = countries.EnumerateArray().Select(c => GetString(c, "name")).FirstOrDefault(n => n.Length > 0) ?? string.Empty;

        var movie = new Movie
        {
            ExternalId = externalId,
            Title = title.Trim(),
            OriginalTitle = GetString(root, "original_title").Trim(),
            Description = overview.Length > 0
                ? overview
                : "TMDB does not provide a synopsis for this film. The source page may contain more information.",
            Director = director,
            Cast = string.Join("|", cast),
            ReleaseDate = release,
            RuntimeMinutes = runtime,
            Genre = genres.FirstOrDefault() ?? "General",
            Genres = GenreCatalog.Join(genres),
            Language = MapLanguage(GetString(root, "original_language")),
            Country = string.IsNullOrWhiteSpace(country) ? null : country,
            Rating = Math.Round(vote / 2, 1),
            Popularity = popularity,
            SourceUrl = $"https://www.themoviedb.org/movie/{movieId}",
            IsDemo = false,
            AddedAt = DateTime.UtcNow,
            VideoNote = "No local video attached. Attach a legally owned copy to watch it in STORYBOX."
        };

        if (posterPath.Length > 0)
        {
            try
            {
                using var posterResponse = await http.GetAsync($"https://image.tmdb.org/t/p/w500{posterPath}",
                    HttpCompletionOption.ResponseHeadersRead, ct);
                if (posterResponse.IsSuccessStatusCode)
                {
                    byte[] bytes = await posterResponse.Content.ReadAsByteArrayAsync(ct);
                    movie.PosterPath = coverArt.SaveExternalCover(bytes, $"tmdb-{title}");
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                logger.Log($"TMDB poster download failed: {ex.Message}");
            }
        }

        movie.PosterPath ??= coverArt.EnsureMoviePoster(movie);
        var saved = await movies.AddAsync(movie, ct);
        logger.Log($"Imported TMDB film {externalId}.");
        return new TmdbImportResult(saved, true, $"“{saved.Title}” was added from TMDB.");
    }

    private async Task TestKeyCoreAsync(string key, CancellationToken ct)
    {
        using var request = BuildRequest("/configuration", key);
        using var response = await SendAsync(request, ct, keyOverride: key);
        if (!response.IsSuccessStatusCode)
            throw new ExternalCatalogException("TMDB rejected this key. Check that you copied the API key (v3) correctly.");
    }

    private HttpRequestMessage BuildRequest(string relativePath, string? keyOverride = null)
    {
        string? key = keyOverride ?? UnprotectKey();
        if (string.IsNullOrWhiteSpace(key))
            throw new ExternalCatalogException("Add a TMDB API key in Settings before using film discovery.");

        bool bearer = key.StartsWith("eyJ", StringComparison.Ordinal);
        string url = $"{ApiBase}{relativePath}";
        var request = new HttpRequestMessage(HttpMethod.Get,
            bearer ? url : $"{url}{(relativePath.Contains('?') ? '&' : '?')}api_key={Uri.EscapeDataString(key)}");
        if (bearer) request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", key);
        request.Headers.Accept.ParseAdd("application/json");
        return request;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct, string? keyOverride = null)
    {
        try
        {
            var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            switch (response.StatusCode)
            {
                case HttpStatusCode.Unauthorized:
                    response.Dispose();
                    throw new ExternalCatalogException("TMDB rejected the API key. Update it in Settings.");
                case HttpStatusCode.NotFound:
                    response.Dispose();
                    throw new ExternalCatalogException("TMDB could not find that film.");
                case (HttpStatusCode)429:
                    response.Dispose();
                    throw new ExternalCatalogException("TMDB is rate-limiting requests. Wait a moment and try again.");
            }
            if (!response.IsSuccessStatusCode)
            {
                int code = (int)response.StatusCode;
                response.Dispose();
                throw new ExternalCatalogException($"TMDB returned an error ({code}). Try again later.");
            }
            return response;
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new ExternalCatalogException("TMDB did not respond in time. Check your connection and try again.");
        }
        catch (HttpRequestException)
        {
            throw new ExternalCatalogException("TMDB is unreachable. Check your internet connection.");
        }
    }

    private string? UnprotectKey()
    {
        if (!OperatingSystem.IsWindows()) return null;
        string? protectedValue = settings.Current.TmdbApiKeyProtected;
        if (string.IsNullOrWhiteSpace(protectedValue)) return null;
        try
        {
            byte[] data = Convert.FromBase64String(protectedValue);
            byte[] plain = ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(plain);
        }
        catch (Exception ex)
        {
            logger.Log($"TMDB key could not be unprotected: {ex.GetType().Name}. The key may belong to another Windows account.");
            return null;
        }
    }

    private static string Protect(string key)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("TMDB key protection uses Windows DPAPI.");
        byte[] plain = Encoding.UTF8.GetBytes(key);
        byte[] data = ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(data);
    }

    private static string GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    private static string MapLanguage(string code) => code.ToLowerInvariant() switch
    {
        "en" => "English",
        "fr" => "French",
        "de" => "German",
        "ru" => "Russian",
        "es" => "Spanish",
        "it" => "Italian",
        "pt" => "Portuguese",
        "ja" => "Japanese",
        "zh" => "Chinese",
        "ko" => "Korean",
        _ => string.IsNullOrWhiteSpace(code) ? "Unknown" : code.ToUpperInvariant()
    };
}
