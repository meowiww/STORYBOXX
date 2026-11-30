using Microsoft.EntityFrameworkCore;
using StoryBox.Data;
using StoryBox.Models;

namespace StoryBox.Repositories;

public interface IProfileRepository
{
    Task<UserProfile> GetAsync(CancellationToken ct = default);
    Task UpdateAsync(UserProfile profile, CancellationToken ct = default);
    Task<ProfileStatistics> GetStatisticsAsync(CancellationToken ct = default);
    Task ResetAsync(CancellationToken ct = default);
}

public sealed class ProfileRepository(IDbContextFactory<StoryBoxDbContext> factory) : IProfileRepository
{
    public async Task<UserProfile> GetAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var profile = await db.UserProfiles.FirstOrDefaultAsync(ct);
        if (profile is not null) return profile;

        profile = new UserProfile { Name = "Reader", CreatedAt = DateTime.UtcNow };
        db.UserProfiles.Add(profile);
        await db.SaveChangesAsync(ct);
        return profile;
    }

    public async Task UpdateAsync(UserProfile profile, CancellationToken ct = default)
    {
        profile.Name = (profile.Name ?? string.Empty).Trim();
        if (profile.Name.Length is 0 or > 80) throw new ArgumentException("Name must contain 1–80 characters.");

        await using var db = await factory.CreateDbContextAsync(ct);
        var stored = await db.UserProfiles.FirstOrDefaultAsync(ct);
        if (stored is null)
        {
            profile.Id = 0;
            db.UserProfiles.Add(profile);
        }
        else
        {
            stored.Name = profile.Name;
            stored.AvatarPath = profile.AvatarPath;
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task<ProfileStatistics> GetStatisticsAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        int finishedBooks = await db.LibraryItems.CountAsync(l =>
            l.ContentType == ContentType.Book && l.Status == LibraryStatuses.Finished, ct);
        int watchedMovies = await db.LibraryItems.CountAsync(l =>
            l.ContentType == ContentType.Movie && l.Status == LibraryStatuses.Watched, ct);
        int seriesWatched = await db.LibraryItems.CountAsync(l =>
            l.ContentType == ContentType.Movie &&
            l.Status == LibraryStatuses.Watched &&
            db.Movies.AsNoTracking().Where(m => m.Id == l.ContentId && m.IsSeries && m.SeriesId == null).Any(), ct);
        int reviews = await db.Reviews.CountAsync(ct);
        int bookmarks = await db.Bookmarks.CountAsync(ct);
        int notes = await db.Notes.CountAsync(ct);
        int libraryBooks = await db.LibraryItems.CountAsync(l => l.ContentType == ContentType.Book, ct);
        int libraryMovies = await db.LibraryItems.CountAsync(l => l.ContentType == ContentType.Movie, ct);

        var bookIds = await db.LibraryItems.AsNoTracking()
            .Where(l => l.ContentType == ContentType.Book).Select(l => l.ContentId).ToListAsync(ct);
        var movieIds = await db.LibraryItems.AsNoTracking()
            .Where(l => l.ContentType == ContentType.Movie).Select(l => l.ContentId).ToListAsync(ct);
        var genres = new List<string>();
        genres.AddRange(await db.Books.AsNoTracking().Where(b => bookIds.Contains(b.Id))
            .Select(b => b.Genres).ToListAsync(ct));
        genres.AddRange(await db.Movies.AsNoTracking().Where(m => movieIds.Contains(m.Id))
            .Select(m => m.Genres).ToListAsync(ct));

        var favoriteGenres = genres
            .SelectMany(GenreCatalog.Split)
            .GroupBy(g => g, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key)
            .Take(3)
            .Select(g => g.Key)
            .ToList();

        return new ProfileStatistics(finishedBooks, watchedMovies, seriesWatched, reviews, bookmarks, notes,
            libraryBooks, libraryMovies, favoriteGenres);
    }

    public async Task ResetAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await db.UserProfiles.ExecuteDeleteAsync(ct);
        db.UserProfiles.Add(new UserProfile { Name = "Reader", CreatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync(ct);
    }
}
