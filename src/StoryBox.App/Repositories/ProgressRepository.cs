using Microsoft.EntityFrameworkCore;
using StoryBox.Data;
using StoryBox.Models;

namespace StoryBox.Repositories;

public interface IProgressRepository
{
    Task<ReadingProgress?> GetReadingAsync(int bookId, CancellationToken ct = default);
    Task SaveReadingAsync(int bookId, int currentPage, int totalPages, CancellationToken ct = default);
    Task<List<ReadingActivity>> GetContinueReadingAsync(int count = 6, CancellationToken ct = default);
    Task<List<ReadingHistoryDisplay>> GetReadingHistoryAsync(DateTime? since = null, CancellationToken ct = default);
    Task<WatchingProgress?> GetWatchingAsync(int movieId, CancellationToken ct = default);
    Task SaveWatchingAsync(int movieId, double positionSeconds, double durationSeconds, CancellationToken ct = default);
    Task<List<WatchingActivity>> GetContinueWatchingAsync(int count = 6, CancellationToken ct = default);
    Task<List<WatchingHistoryDisplay>> GetWatchingHistoryAsync(DateTime? since = null, CancellationToken ct = default);
    Task ClearHistoryAsync(ContentType type, CancellationToken ct = default);
    Task ClearAllHistoryAsync(CancellationToken ct = default);
    Task<HashSet<int>> GetInProgressBookIdsAsync(CancellationToken ct = default);
    Task<HashSet<int>> GetInProgressMovieIdsAsync(CancellationToken ct = default);
}

public sealed class ProgressRepository(IDbContextFactory<StoryBoxDbContext> factory) : IProgressRepository
{
    public async Task<ReadingProgress?> GetReadingAsync(int bookId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.ReadingProgress.AsNoTracking().FirstOrDefaultAsync(p => p.BookId == bookId, ct);
    }

    public async Task SaveReadingAsync(int bookId, int currentPage, int totalPages, CancellationToken ct = default)
    {
        totalPages = Math.Max(1, totalPages);
        currentPage = Math.Clamp(currentPage, 1, totalPages);
        double percent = Math.Round(currentPage * 100.0 / totalPages, 1);
        var now = DateTime.UtcNow;

        await using var db = await factory.CreateDbContextAsync(ct);
        var progress = await db.ReadingProgress.FirstOrDefaultAsync(p => p.BookId == bookId, ct);
        if (progress is null)
        {
            progress = new ReadingProgress { BookId = bookId };
            db.ReadingProgress.Add(progress);
        }
        progress.CurrentPage = currentPage;
        progress.TotalPages = totalPages;
        progress.ProgressPercent = percent;
        progress.LastOpened = now;

        var history = await db.ReadingHistory.FirstOrDefaultAsync(h => h.BookId == bookId, ct);
        if (history is null)
        {
            history = new ReadingHistory { BookId = bookId };
            db.ReadingHistory.Add(history);
        }
        history.LastPage = currentPage;
        history.TotalPages = totalPages;
        history.ProgressPercent = percent;
        history.LastOpened = now;

        await db.SaveChangesAsync(ct);
    }

    public async Task<List<ReadingActivity>> GetContinueReadingAsync(int count = 6, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var rows = await db.ReadingProgress.AsNoTracking()
            .Include(p => p.Book)
            .Where(p => p.Book != null && p.ProgressPercent > 0 && p.ProgressPercent < 99.5)
            .OrderByDescending(p => p.LastOpened)
            .Take(Math.Clamp(count, 1, 30))
            .ToListAsync(ct);
        return rows.Where(r => r.Book is not null).Select(r => new ReadingActivity(r.Book!, r)).ToList();
    }

    public async Task<List<ReadingHistoryDisplay>> GetReadingHistoryAsync(DateTime? since = null, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var query = db.ReadingHistory.AsNoTracking().Include(h => h.Book).AsQueryable();
        if (since is { } from) query = query.Where(h => h.LastOpened >= from);
        var rows = await query.OrderByDescending(h => h.LastOpened).Take(300).ToListAsync(ct);
        return rows.Where(r => r.Book is not null).Select(r => new ReadingHistoryDisplay(r.Book!, r)).ToList();
    }

    public async Task<WatchingProgress?> GetWatchingAsync(int movieId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.WatchingProgress.AsNoTracking().FirstOrDefaultAsync(p => p.MovieId == movieId, ct);
    }

    public async Task SaveWatchingAsync(int movieId, double positionSeconds, double durationSeconds, CancellationToken ct = default)
    {
        positionSeconds = Math.Max(0, positionSeconds);
        double percent = durationSeconds > 0
            ? Math.Round(Math.Clamp(positionSeconds / durationSeconds * 100.0, 0, 100), 1)
            : 0;
        var now = DateTime.UtcNow;

        await using var db = await factory.CreateDbContextAsync(ct);
        var progress = await db.WatchingProgress.FirstOrDefaultAsync(p => p.MovieId == movieId, ct);
        if (progress is null)
        {
            progress = new WatchingProgress { MovieId = movieId };
            db.WatchingProgress.Add(progress);
        }
        progress.PositionSeconds = positionSeconds;
        progress.ProgressPercent = percent;
        progress.LastWatched = now;

        var history = await db.WatchingHistory.FirstOrDefaultAsync(h => h.MovieId == movieId, ct);
        if (history is null)
        {
            history = new WatchingHistory { MovieId = movieId };
            db.WatchingHistory.Add(history);
        }
        history.LastPosition = positionSeconds;
        history.ProgressPercent = percent;
        history.LastWatched = now;

        await db.SaveChangesAsync(ct);
    }

    public async Task<List<WatchingActivity>> GetContinueWatchingAsync(int count = 6, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var rows = await db.WatchingProgress.AsNoTracking()
            .Include(p => p.Movie)
            .Where(p => p.Movie != null && p.ProgressPercent > 0 && p.ProgressPercent < 97)
            .OrderByDescending(p => p.LastWatched)
            .Take(Math.Clamp(count, 1, 30))
            .ToListAsync(ct);
        return rows.Where(r => r.Movie is not null).Select(r => new WatchingActivity(r.Movie!, r)).ToList();
    }

    public async Task<List<WatchingHistoryDisplay>> GetWatchingHistoryAsync(DateTime? since = null, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var query = db.WatchingHistory.AsNoTracking().Include(h => h.Movie).AsQueryable();
        if (since is { } from) query = query.Where(h => h.LastWatched >= from);
        var rows = await query.OrderByDescending(h => h.LastWatched).Take(300).ToListAsync(ct);
        return rows.Where(r => r.Movie is not null).Select(r => new WatchingHistoryDisplay(r.Movie!, r)).ToList();
    }

    public async Task ClearHistoryAsync(ContentType type, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        if (type == ContentType.Book)
        {
            await db.ReadingHistory.ExecuteDeleteAsync(ct);
            await db.ReadingProgress.ExecuteDeleteAsync(ct);
        }
        else
        {
            await db.WatchingHistory.ExecuteDeleteAsync(ct);
            await db.WatchingProgress.ExecuteDeleteAsync(ct);
        }
    }

    public async Task ClearAllHistoryAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await db.ReadingHistory.ExecuteDeleteAsync(ct);
        await db.ReadingProgress.ExecuteDeleteAsync(ct);
        await db.WatchingHistory.ExecuteDeleteAsync(ct);
        await db.WatchingProgress.ExecuteDeleteAsync(ct);
    }

    public async Task<HashSet<int>> GetInProgressBookIdsAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return (await db.ReadingProgress.AsNoTracking().Select(p => p.BookId).ToListAsync(ct)).ToHashSet();
    }

    public async Task<HashSet<int>> GetInProgressMovieIdsAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return (await db.WatchingProgress.AsNoTracking().Select(p => p.MovieId).ToListAsync(ct)).ToHashSet();
    }
}
