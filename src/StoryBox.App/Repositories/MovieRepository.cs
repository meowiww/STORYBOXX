using Microsoft.EntityFrameworkCore;
using StoryBox.Data;
using StoryBox.Models;

namespace StoryBox.Repositories;

public interface IMovieRepository
{
    Task<List<Movie>> SearchAsync(MovieFilter filter, CancellationToken ct = default);
    Task<Movie?> GetByIdAsync(int id, CancellationToken ct = default);
    Task<List<Movie>> GetByIdsAsync(IEnumerable<int> ids, CancellationToken ct = default);
    Task<Movie?> GetByExternalIdAsync(string externalId, CancellationToken ct = default);
    Task<List<Movie>> GetPopularAsync(int count, CancellationToken ct = default);
    Task<List<Movie>> GetPopularAsync(int count, int offset, CancellationToken ct = default);
    Task<List<Movie>> GetRecentlyAddedAsync(int count, CancellationToken ct = default);
    Task<List<Movie>> GetRecentlyAddedAsync(int count, int offset, CancellationToken ct = default);
    Task<List<Movie>> GetRecommendationsAsync(IEnumerable<string> genres, IEnumerable<int> excludeIds, int count, CancellationToken ct = default);
    Task<Movie> AddAsync(Movie movie, CancellationToken ct = default);
    Task UpdateAsync(Movie movie, CancellationToken ct = default);
    Task<int> CountAsync(CancellationToken ct = default);
    Task<List<string>> GetLanguagesAsync(CancellationToken ct = default);
    Task<Movie?> FindDuplicateAsync(string title, int? year, CancellationToken ct = default);
    Task<List<Movie>> GetSeriesAsync(MovieFilter filter, CancellationToken ct = default);
    Task<List<Movie>> GetSeriesEpisodesAsync(int seriesId, MovieFilter filter, CancellationToken ct = default);
    Task<List<Movie>> GetPopularSeriesAsync(int count, CancellationToken ct = default);
    Task<List<Movie>> GetPopularSeriesAsync(int count, int offset, CancellationToken ct = default);
    Task<List<Movie>> GetNewSeriesAsync(int count, CancellationToken ct = default);
    Task<List<Movie>> GetNewSeriesAsync(int count, int offset, CancellationToken ct = default);
}

public sealed class MovieRepository(IDbContextFactory<StoryBoxDbContext> factory) : IMovieRepository
{
    public async Task<List<Movie>> SearchAsync(MovieFilter filter, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        IQueryable<Movie> query = db.Movies.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(filter.Query))
        {
            var term = filter.Query.Trim();
            var pattern = $"%{term.Replace("%", "\\%").Replace("_", "\\_")}%";
            int? yearTerm = int.TryParse(term, out var parsedYear) ? parsedYear : null;
            query = query.Where(m =>
                EF.Functions.Like(m.Title, pattern) ||
                (m.OriginalTitle != null && EF.Functions.Like(m.OriginalTitle, pattern)) ||
                EF.Functions.Like(m.Director, pattern) ||
                EF.Functions.Like(m.Cast, pattern) ||
                EF.Functions.Like(m.Genres, pattern) ||
                EF.Functions.Like(m.Language, pattern) ||
                (yearTerm != null && m.ReleaseDate != null && m.ReleaseDate.Value.Year == yearTerm));
        }

        if (filter.YearFrom is { } from)
            query = query.Where(m => m.ReleaseDate != null && m.ReleaseDate.Value.Year >= from);
        if (filter.YearTo is { } to)
            query = query.Where(m => m.ReleaseDate != null && m.ReleaseDate.Value.Year <= to);
        if (!string.IsNullOrWhiteSpace(filter.Language))
            query = query.Where(m => m.Language == filter.Language);
        if (filter.MinRating is { } min)
            query = query.Where(m => m.Rating >= min);
        if (filter.MinRuntime is { } minRuntime)
            query = query.Where(m => m.RuntimeMinutes >= minRuntime);
        if (filter.MaxRuntime is { } maxRuntime)
            query = query.Where(m => m.RuntimeMinutes <= maxRuntime);

        if (filter.ContentIsSeries is true)
            query = query.Where(m => m.IsSeries && m.SeriesId == null);
        else if (filter.ContentIsSeries is false)
            query = query.Where(m => !m.IsSeries && m.SeriesId == null);
        else
            query = query.Where(m => m.SeriesId == null && !m.IsSeries);

        if (filter.SeriesId is { } seriesId)
            query = query.Where(m => m.SeriesId == seriesId);

        if (!string.IsNullOrWhiteSpace(filter.WatchingStatus) &&
            !string.Equals(filter.WatchingStatus, "All", StringComparison.OrdinalIgnoreCase))
        {
            if (string.Equals(filter.WatchingStatus, "Not in library", StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(m => !db.LibraryItems.Any(l =>
                    l.ContentType == ContentType.Movie && l.ContentId == m.Id));
            }
            else
            {
                var status = filter.WatchingStatus;
                query = query.Where(m => db.LibraryItems.Any(l =>
                    l.ContentType == ContentType.Movie && l.ContentId == m.Id && l.Status == status));
            }
        }

        query = filter.Sort switch
        {
            MovieSort.Rating => query.OrderByDescending(m => m.Rating).ThenByDescending(m => m.Popularity),
            MovieSort.ReleaseDate => query.OrderByDescending(m => m.ReleaseDate).ThenBy(m => m.Title),
            MovieSort.TitleAsc => query.OrderBy(m => m.Title),
            MovieSort.TitleDesc => query.OrderByDescending(m => m.Title),
            _ => query.OrderByDescending(m => m.Popularity).ThenByDescending(m => m.Rating)
        };

        var results = await query.Take(400).ToListAsync(ct);
        if (filter.Genres.Count > 0)
        {
            results = results
                .Where(m => filter.Genres.Any(g => m.GenreList.Contains(g, StringComparer.OrdinalIgnoreCase)))
                .ToList();
        }
        return results;
    }

    public async Task<Movie?> GetByIdAsync(int id, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Movies.AsNoTracking().FirstOrDefaultAsync(m => m.Id == id, ct);
    }

    public async Task<List<Movie>> GetByIdsAsync(IEnumerable<int> ids, CancellationToken ct = default)
    {
        var list = ids.Distinct().ToList();
        if (list.Count == 0) return [];
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Movies.AsNoTracking().Where(m => list.Contains(m.Id)).ToListAsync(ct);
    }

    public async Task<Movie?> GetByExternalIdAsync(string externalId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Movies.AsNoTracking().FirstOrDefaultAsync(m => m.ExternalId == externalId, ct);
    }

    public async Task<List<Movie>> GetPopularAsync(int count, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Movies.AsNoTracking()
            .Where(m => m.SeriesId == null && !m.IsSeries)
            .OrderByDescending(m => m.Popularity)
            .ThenByDescending(m => m.Rating)
            .Take(Math.Clamp(count, 1, 50))
            .ToListAsync(ct);
    }

    public async Task<List<Movie>> GetPopularAsync(int count, int offset, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Movies.AsNoTracking()
            .Where(m => m.SeriesId == null && !m.IsSeries)
            .OrderByDescending(m => m.Popularity)
            .ThenByDescending(m => m.Rating)
            .Skip(Math.Max(0, offset))
            .Take(Math.Clamp(count, 1, 50))
            .ToListAsync(ct);
    }

    public async Task<List<Movie>> GetRecentlyAddedAsync(int count, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Movies.AsNoTracking()
            .Where(m => m.SeriesId == null && !m.IsSeries)
            .OrderByDescending(m => m.AddedAt)
            .Take(Math.Clamp(count, 1, 50))
            .ToListAsync(ct);
    }

    public async Task<List<Movie>> GetRecentlyAddedAsync(int count, int offset, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Movies.AsNoTracking()
            .Where(m => m.SeriesId == null && !m.IsSeries)
            .OrderByDescending(m => m.AddedAt)
            .Skip(Math.Max(0, offset))
            .Take(Math.Clamp(count, 1, 50))
            .ToListAsync(ct);
    }

    public async Task<List<Movie>> GetRecommendationsAsync(IEnumerable<string> genres, IEnumerable<int> excludeIds, int count, CancellationToken ct = default)
    {
        var genreSet = genres.Where(g => !string.IsNullOrWhiteSpace(g)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var excluded = excludeIds.ToHashSet();
        await using var db = await factory.CreateDbContextAsync(ct);
        var candidates = await db.Movies.AsNoTracking()
            .Where(m => !m.IsSeries && m.SeriesId == null)
            .OrderByDescending(m => m.Rating)
            .ThenByDescending(m => m.Popularity)
            .Take(200)
            .ToListAsync(ct);

        var preferred = candidates.Where(m => !excluded.Contains(m.Id) &&
                                              (genreSet.Length == 0 || m.GenreList.Any(g => genreSet.Contains(g, StringComparer.OrdinalIgnoreCase))))
            .Take(count)
            .ToList();
        if (preferred.Count >= count) return preferred;

        preferred.AddRange(candidates
            .Where(m => !excluded.Contains(m.Id) && preferred.All(p => p.Id != m.Id))
            .Take(count - preferred.Count));
        return preferred;
    }

    public async Task<Movie> AddAsync(Movie movie, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        db.Movies.Add(movie);
        await db.SaveChangesAsync(ct);
        return movie;
    }

    public async Task UpdateAsync(Movie movie, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        db.Movies.Update(movie);
        await db.SaveChangesAsync(ct);
    }

    public async Task<int> CountAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Movies.CountAsync(ct);
    }

    public async Task<List<string>> GetLanguagesAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Movies.AsNoTracking()
            .Where(m => m.Language != "" && !m.IsSeries && m.SeriesId == null)
            .Select(m => m.Language)
            .Distinct()
            .OrderBy(l => l)
            .ToListAsync(ct);
    }

    public async Task<Movie?> FindDuplicateAsync(string title, int? year, CancellationToken ct = default)
    {
        var t = title.Trim().ToLower();
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Movies.AsNoTracking().FirstOrDefaultAsync(m =>
            m.Title.ToLower() == t &&
            (year == null || (m.ReleaseDate != null && m.ReleaseDate.Value.Year == year)), ct);
    }

    public Task<List<Movie>> GetSeriesAsync(MovieFilter filter, CancellationToken ct = default)
    {
        filter.ContentIsSeries = true;
        return SearchAsync(filter, ct);
    }

    public async Task<List<Movie>> GetSeriesEpisodesAsync(int seriesId, MovieFilter filter, CancellationToken ct = default)
    {
        filter.ContentIsSeries = false;
        filter.SeriesId = seriesId;
        var results = await SearchAsync(filter, ct);
        return results
            .OrderBy(m => m.SeasonNumber ?? 0)
            .ThenBy(m => m.EpisodeNumber ?? 0)
            .ToList();
    }

    public async Task<List<Movie>> GetPopularSeriesAsync(int count, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Movies.AsNoTracking()
            .Where(m => m.IsSeries && m.SeriesId == null)
            .OrderByDescending(m => m.Popularity)
            .ThenByDescending(m => m.Rating)
            .ThenByDescending(m => m.AddedAt)
            .Take(Math.Clamp(count, 1, 50))
            .ToListAsync(ct);
    }

    public async Task<List<Movie>> GetPopularSeriesAsync(int count, int offset, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Movies.AsNoTracking()
            .Where(m => m.IsSeries && m.SeriesId == null)
            .OrderByDescending(m => m.Popularity)
            .ThenByDescending(m => m.Rating)
            .ThenByDescending(m => m.AddedAt)
            .Skip(Math.Max(0, offset))
            .Take(Math.Clamp(count, 1, 50))
            .ToListAsync(ct);
    }

    public async Task<List<Movie>> GetNewSeriesAsync(int count, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Movies.AsNoTracking()
            .Where(m => m.IsSeries && m.SeriesId == null)
            .OrderByDescending(m => m.AddedAt)
            .ThenByDescending(m => m.Popularity)
            .Take(Math.Clamp(count, 1, 50))
            .ToListAsync(ct);
    }

    public async Task<List<Movie>> GetNewSeriesAsync(int count, int offset, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Movies.AsNoTracking()
            .Where(m => m.IsSeries && m.SeriesId == null)
            .OrderByDescending(m => m.AddedAt)
            .ThenByDescending(m => m.Popularity)
            .Skip(Math.Max(0, offset))
            .Take(Math.Clamp(count, 1, 50))
            .ToListAsync(ct);
    }
}
