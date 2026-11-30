using System.Net;
using System.Text.Json;
using StoryBox.Data;
using StoryBox.Models;
using StoryBox.Services;

namespace StoryBox.Services;

public sealed record TvMazeSeriesResult(
    int Id,
    string Title,
    string OriginalTitle,
    int? Year,
    string? Premiered,
    string? Ended,
    string Overview,
    string Status,
    IReadOnlyList<string> Genres,
    string? Network,
    string? Country,
    string? Language,
    double Rating,
    int Popularity,
    string PosterUrl,
    string SourceUrl,
    string? OfficialSite,
    int? RuntimeMinutes);

public sealed record TvMazeEpisodeResult(
    int Id,
    int SeriesId,
    string SeriesTitle,
    int Season,
    int Number,
    string? Title,
    string? AirDate,
    int? RuntimeMinutes,
    string? Overview,
    string SourceUrl);

public interface ITvMazeService
{
    Task<IReadOnlyList<TvMazeSeriesResult>> SearchAsync(string query, CancellationToken ct = default);
    Task<TvMazeSeriesResult?> GetAsync(int seriesId, CancellationToken ct = default);
    Task<IReadOnlyList<TvMazeEpisodeResult>> GetEpisodesAsync(int seriesId, CancellationToken ct = default);
    Task<string?> DownloadPosterAsync(string posterUrl, int showId, CancellationToken ct = default);
}

/// <summary>
/// Free, key-less TV series catalogue via the public TVMaze API. Only real metadata is returned:
/// no title, episode or rating is ever invented here.
/// </summary>
public sealed class TvMazeService(HttpClient http, ICoverArtService coverArt, IAppLogger logger) : ITvMazeService
{
    private const string ApiBase = "https://api.tvmaze.com";

    public async Task<IReadOnlyList<TvMazeSeriesResult>> SearchAsync(string query, CancellationToken ct = default)
    {
        var term = (query ?? string.Empty).Trim();
        if (term.Length < 2) return [];
        if (term.Length > 120) term = term[..120];

        var results = await GetShowListAsync($"search/shows?q={Uri.EscapeDataString(term)}", ct);
        return results;
    }

    public async Task<TvMazeSeriesResult?> GetAsync(int seriesId, CancellationToken ct = default)
    {
        if (seriesId <= 0) return null;
        var results = await GetShowListAsync($"shows/{seriesId}", ct);
        return results.FirstOrDefault(s => s.Id == seriesId);
    }

    public async Task<IReadOnlyList<TvMazeEpisodeResult>> GetEpisodesAsync(int seriesId, CancellationToken ct = default)
    {
        if (seriesId <= 0) return [];
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{ApiBase}/shows/{seriesId}/episodes");
        request.Headers.Accept.ParseAdd("application/json");
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
        {
            int code = (int)response.StatusCode;
            response.Dispose();
            logger.Log($"TVMaze episodes responded with {(int)response.StatusCode} for series {seriesId}.");
            throw new ExternalCatalogException("The series episodes service returned an error. Try again later.");
        }
        using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var root = document.RootElement;

        var list = new List<TvMazeEpisodeResult>();
        if (root.ValueKind != JsonValueKind.Array) return list;
        foreach (var item in root.EnumerateArray())
        {
            if (!item.TryGetProperty("season", out var season) || !season.TryGetInt32(out int seasonNumber)) continue;
            if (!item.TryGetProperty("number", out var number) || !number.TryGetInt32(out int numberValue)) continue;
            string? airDate = null;
            if (item.TryGetProperty("airdate", out var air) && air.ValueKind == JsonValueKind.String)
                airDate = air.GetString();
            int? runtime = item.TryGetProperty("runtime", out var runtimeElement) && runtimeElement.TryGetInt32(out int rt)
                ? rt
                : null;
            string? overview = null;
            if (item.TryGetProperty("overview", out var overviewElement) && overviewElement.ValueKind == JsonValueKind.String)
                overview = overviewElement.GetString();

            list.Add(new TvMazeEpisodeResult(
                seriesId * 100000 + seasonNumber * 1000 + numberValue,
                seriesId,
                string.Empty,
                seasonNumber,
                numberValue,
                item.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String
                    ? name.GetString()
                    : null,
                airDate,
                runtime,
                overview,
                string.Empty));
        }
        return list;
    }

    private async Task<List<TvMazeSeriesResult>> GetShowListAsync(string path, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{ApiBase}/{path}");
        request.Headers.Accept.ParseAdd("application/json");
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
        {
            int code = (int)response.StatusCode;
            response.Dispose();
            logger.Log($"TVMaze responded with {(int)response.StatusCode} for {path}.");
            throw new ExternalCatalogException("The series catalogue service returned an error. Try again later.");
        }
        using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var root = document.RootElement;

        var list = new List<TvMazeSeriesResult>();
        if (root.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in root.EnumerateArray())
            {
                // TVmaze search/shows returns wrappers { score, show } — extract the inner show object.
                var showElement = item.TryGetProperty("show", out var show) && show.ValueKind == JsonValueKind.Object
                    ? show
                    : item;
                AddShow(list, showElement);
            }
        }
        else if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("id", out _))
        {
            AddShow(list, root);
        }
        return list;
    }

    private void AddShow(List<TvMazeSeriesResult> list, JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object) return;
        if (!element.TryGetProperty("id", out var id) || !id.TryGetInt32(out int idValue)) return;
        if (!element.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String) return;

        var originalName = element.TryGetProperty("originalName", out var original) && original.ValueKind == JsonValueKind.String
            ? original.GetString() : null;
        int? year = null;
        string? premiered = null;
        string? ended = null;
        if (element.TryGetProperty("premiered", out var prem) && prem.ValueKind == JsonValueKind.String)
        {
            var premStr = prem.GetString() ?? string.Empty;
            premiered = premStr;
            if (premStr.Length >= 4 && int.TryParse(premStr[..4], out int parsedYear)) year = parsedYear;
        }
        else if (element.TryGetProperty("airedFrom", out var aired) && aired.ValueKind == JsonValueKind.String)
        {
            var text = aired.GetString() ?? string.Empty;
            if (text.Length >= 4 && int.TryParse(text[..4], out int parsedYear)) year = parsedYear;
        }
        if (element.TryGetProperty("ended", out var endEl) && endEl.ValueKind == JsonValueKind.String)
            ended = endEl.GetString();

        var genres = new List<string>();
        if (element.TryGetProperty("_embedded", out var embedded) && embedded.ValueKind == JsonValueKind.Object &&
            embedded.TryGetProperty("genres", out var genreArray) && genreArray.ValueKind == JsonValueKind.Array)
        {
            foreach (var genre in genreArray.EnumerateArray())
            {
                var genreName = GetString(genre, "name");
                var genreId = GetString(genre, "id");
                var value = string.IsNullOrWhiteSpace(genreName) ? genreId : genreName;
                if (!string.IsNullOrWhiteSpace(value)) genres.Add(value);
            }
        }

        double rating = 0;
        int popularity = 0;
        if (element.TryGetProperty("rating", out var ratingElement))
        {
            if (ratingElement.ValueKind == JsonValueKind.Object &&
                ratingElement.TryGetProperty("average", out var avgEl) &&
                avgEl.ValueKind == JsonValueKind.Number)
            {
                rating = avgEl.GetDouble();
            }
            else if (ratingElement.ValueKind == JsonValueKind.Number)
            {
                rating = ratingElement.GetDouble();
            }
        }
        if (element.TryGetProperty("weight", out var weightElement) && weightElement.TryGetInt32(out int w))
            popularity = w;

        string? status = null;
        if (element.TryGetProperty("status", out var statusElement) && statusElement.ValueKind == JsonValueKind.String)
            status = statusElement.GetString();
        string? network = null;
        string? country = null;
        if (element.TryGetProperty("network", out var networkElement) && networkElement.ValueKind == JsonValueKind.Object)
        {
            network = networkElement.TryGetProperty("name", out var netName) && netName.ValueKind == JsonValueKind.String
                ? netName.GetString()
                : null;
            if (networkElement.TryGetProperty("country", out var countryEl) && countryEl.ValueKind == JsonValueKind.Object)
                country = countryEl.TryGetProperty("name", out var countryName) && countryName.ValueKind == JsonValueKind.String
                    ? countryName.GetString()
                    : null;
        }
        // Fallback: webChannel country
        if (string.IsNullOrEmpty(country) && element.TryGetProperty("webChannel", out var wcEl) && wcEl.ValueKind == JsonValueKind.Object)
            country = wcEl.TryGetProperty("country", out var wcCountry) && wcCountry.ValueKind == JsonValueKind.Object
                ? GetString(wcCountry, "name")
                : null;

        string? language = null;
        if (element.TryGetProperty("language", out var langEl) && langEl.ValueKind == JsonValueKind.String)
            language = langEl.GetString();

        string? officialSite = null;
        if (element.TryGetProperty("externals", out var extEl) && extEl.ValueKind == JsonValueKind.Object)
            officialSite = GetString(extEl, "officialSite");

        int? runtimeMinutes = null;
        if (element.TryGetProperty("runtime", out var rtEl) && rtEl.ValueKind == JsonValueKind.Number)
            runtimeMinutes = rtEl.GetInt32();

        string posterUrl = string.Empty;
        if (element.TryGetProperty("image", out var image) && image.ValueKind == JsonValueKind.String)
        {
            var imageUrl = image.GetString() ?? string.Empty;
            // TVmaze already returns a full image URL; do not prepend ApiBase.
            posterUrl = imageUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                ? imageUrl
                : $"{ApiBase}{imageUrl}";
        }

        list.Add(new TvMazeSeriesResult(
            idValue,
            name.GetString()!.Trim(),
            originalName ?? string.Empty,
            year,
            premiered,
            ended,
            element.TryGetProperty("overview", out var overview) && overview.ValueKind == JsonValueKind.String
                ? overview.GetString() ?? string.Empty
                : string.Empty,
            status ?? string.Empty,
            genres,
            network,
            country,
            language,
            Math.Round(rating, 1),
            popularity,
            posterUrl,
            $"https://www.tvmaze.com/shows/{idValue}",
            officialSite,
            runtimeMinutes));
    }

    public async Task<string?> DownloadPosterAsync(string posterUrl, int showId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(posterUrl)) return null;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, posterUrl);
            using var response = await http.GetAsync(posterUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode) return null;
            var bytes = await response.Content.ReadAsByteArrayAsync(ct);
            return coverArt.SaveExternalCover(bytes, $"tvmaze-{showId}");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.Log($"TVMaze poster download failed: {ex.Message}");
            return null;
        }
    }

    private static string GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;
}
