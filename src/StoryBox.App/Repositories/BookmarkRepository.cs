using Microsoft.EntityFrameworkCore;
using StoryBox.Data;
using StoryBox.Models;

namespace StoryBox.Repositories;

public interface IBookmarkRepository
{
    Task<Bookmark> CreateAsync(ContentType type, int contentId, double position, string title, CancellationToken ct = default);
    Task<List<BookmarkDisplay>> GetDisplayAsync(ContentType type, CancellationToken ct = default);
    Task<List<Bookmark>> GetForContentAsync(ContentType type, int contentId, CancellationToken ct = default);
    Task<bool> DeleteAsync(int id, CancellationToken ct = default);
    Task<int> CountAsync(CancellationToken ct = default);
}

public sealed class BookmarkRepository(
    IDbContextFactory<StoryBoxDbContext> factory) : IBookmarkRepository
{
    public async Task<Bookmark> CreateAsync(ContentType type, int contentId, double position, string title, CancellationToken ct = default)
    {
        var bookmark = new Bookmark
        {
            ContentType = type,
            ContentId = contentId,
            Position = Math.Max(0, position),
            Title = (title ?? string.Empty).Trim(),
            CreatedAt = DateTime.UtcNow
        };
        if (bookmark.Title.Length > 120) bookmark.Title = bookmark.Title[..120];

        await using var db = await factory.CreateDbContextAsync(ct);
        db.Bookmarks.Add(bookmark);
        await db.SaveChangesAsync(ct);
        return bookmark;
    }

    public async Task<List<BookmarkDisplay>> GetDisplayAsync(ContentType type, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var bookmarks = await db.Bookmarks.AsNoTracking()
            .Where(b => b.ContentType == type)
            .OrderByDescending(b => b.CreatedAt)
            .ToListAsync(ct);

        var result = new List<BookmarkDisplay>(bookmarks.Count);
        if (type == ContentType.Book)
        {
            var ids = bookmarks.Select(b => b.ContentId).Distinct().ToArray();
            var books = await db.Books.AsNoTracking().Where(b => ids.Contains(b.Id))
                .ToDictionaryAsync(b => b.Id, ct);
            foreach (var bookmark in bookmarks)
            {
                if (!books.TryGetValue(bookmark.ContentId, out var book)) continue;
                var title = string.IsNullOrWhiteSpace(bookmark.Title)
                    ? $"Page {Math.Round(bookmark.Position)}"
                    : bookmark.Title;
                result.Add(new BookmarkDisplay(bookmark, book.Title, book.CoverPath,
                    $"{book.Author} · Page {Math.Round(bookmark.Position)} · {title}"));
            }
        }
        else
        {
            var ids = bookmarks.Select(b => b.ContentId).Distinct().ToArray();
            var movies = await db.Movies.AsNoTracking()
                .Where(m => ids.Contains(m.Id) && !m.IsSeries && m.SeriesId == null)
                .ToDictionaryAsync(m => m.Id, ct);
            foreach (var bookmark in bookmarks)
            {
                if (!movies.TryGetValue(bookmark.ContentId, out var movie)) continue;
                string stamp = TimeSpan.FromSeconds(bookmark.Position).ToString(@"hh\:mm\:ss");
                var title = string.IsNullOrWhiteSpace(bookmark.Title) ? $"At {stamp}" : bookmark.Title;
                result.Add(new BookmarkDisplay(bookmark, movie.Title, movie.PosterPath,
                    $"{movie.Director} · {stamp} · {title}"));
            }
        }
        return result;
    }

    public async Task<List<Bookmark>> GetForContentAsync(ContentType type, int contentId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Bookmarks.AsNoTracking()
            .Where(b => b.ContentType == type && b.ContentId == contentId)
            .OrderByDescending(b => b.CreatedAt)
            .ToListAsync(ct);
    }

    public async Task<bool> DeleteAsync(int id, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var bookmark = await db.Bookmarks.FirstOrDefaultAsync(b => b.Id == id, ct);
        if (bookmark is null) return false;
        db.Bookmarks.Remove(bookmark);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<int> CountAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Bookmarks.CountAsync(ct);
    }
}
