using Microsoft.EntityFrameworkCore;
using StoryBox.Data;
using StoryBox.Models;

namespace StoryBox.Repositories;

public interface ILibraryRepository
{
    Task<LibraryItem?> GetAsync(ContentType type, int contentId, CancellationToken ct = default);
    Task<LibraryItem?> GetByIdAsync(int id, CancellationToken ct = default);
    Task<List<LibraryItem>> GetAllAsync(ContentType type, CancellationToken ct = default);
    Task<List<LibraryItem>> GetAllAsync(CancellationToken ct = default);
    Task<(LibraryItem Item, bool Created)> AddAsync(ContentType type, int contentId, string? status = null, CancellationToken ct = default);
    Task<bool> SetStatusAsync(int libraryItemId, string status, CancellationToken ct = default);
    Task<bool> RemoveAsync(int libraryItemId, CancellationToken ct = default);
    Task<bool> RemoveAsync(ContentType type, int contentId, CancellationToken ct = default);
    Task<bool> IsInLibraryAsync(ContentType type, int contentId, CancellationToken ct = default);
    Task<HashSet<int>> GetLibraryIdsAsync(ContentType type, CancellationToken ct = default);
    Task<bool> ToggleFavoriteAsync(ContentType type, int contentId, CancellationToken ct = default);
    Task<bool> IsFavoriteAsync(ContentType type, int contentId, CancellationToken ct = default);
    Task<HashSet<int>> GetFavoriteIdsAsync(ContentType type, CancellationToken ct = default);
    Task<int> CountFavoritesAsync(CancellationToken ct = default);
}

public sealed class LibraryRepository(IDbContextFactory<StoryBoxDbContext> factory) : ILibraryRepository
{
    public async Task<LibraryItem?> GetAsync(ContentType type, int contentId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.LibraryItems.AsNoTracking()
            .FirstOrDefaultAsync(l => l.ContentType == type && l.ContentId == contentId, ct);
    }

    public async Task<LibraryItem?> GetByIdAsync(int id, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.LibraryItems.AsNoTracking().FirstOrDefaultAsync(l => l.Id == id, ct);
    }

    public async Task<List<LibraryItem>> GetAllAsync(ContentType type, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.LibraryItems.AsNoTracking()
            .Where(l => l.ContentType == type)
            .OrderByDescending(l => l.DateAdded)
            .ToListAsync(ct);
    }

    public async Task<List<LibraryItem>> GetAllAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.LibraryItems.AsNoTracking().ToListAsync(ct);
    }

    public async Task<(LibraryItem Item, bool Created)> AddAsync(ContentType type, int contentId, string? status = null, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var existing = await db.LibraryItems
            .FirstOrDefaultAsync(l => l.ContentType == type && l.ContentId == contentId, ct);
        if (existing is not null)
        {
            if (!string.IsNullOrWhiteSpace(status) && !string.Equals(existing.Status, status, StringComparison.OrdinalIgnoreCase))
            {
                existing.Status = status;
                await db.SaveChangesAsync(ct);
            }
            return (existing, false);
        }

        var item = new LibraryItem
        {
            ContentType = type,
            ContentId = contentId,
            Status = LibraryStatuses.IsValid(type, status) ? status! : LibraryStatuses.Default(type),
            DateAdded = DateTime.UtcNow
        };
        db.LibraryItems.Add(item);
        await db.SaveChangesAsync(ct);
        return (item, true);
    }

    public async Task<bool> SetStatusAsync(int libraryItemId, string status, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var item = await db.LibraryItems.FirstOrDefaultAsync(l => l.Id == libraryItemId, ct);
        if (item is null || !LibraryStatuses.IsValid(item.ContentType, status)) return false;
        item.Status = status;
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> RemoveAsync(int libraryItemId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var item = await db.LibraryItems.FirstOrDefaultAsync(l => l.Id == libraryItemId, ct);
        if (item is null) return false;
        db.LibraryItems.Remove(item);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> RemoveAsync(ContentType type, int contentId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var item = await db.LibraryItems.FirstOrDefaultAsync(l => l.ContentType == type && l.ContentId == contentId, ct);
        if (item is null) return false;
        db.LibraryItems.Remove(item);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> IsInLibraryAsync(ContentType type, int contentId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.LibraryItems.AnyAsync(l => l.ContentType == type && l.ContentId == contentId, ct);
    }

    public async Task<HashSet<int>> GetLibraryIdsAsync(ContentType type, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var ids = await db.LibraryItems.AsNoTracking()
            .Where(l => l.ContentType == type)
            .Select(l => l.ContentId)
            .ToListAsync(ct);
        return ids.ToHashSet();
    }

    public async Task<bool> ToggleFavoriteAsync(ContentType type, int contentId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var existing = await db.FavoriteItems
            .FirstOrDefaultAsync(f => f.ContentType == type && f.ContentId == contentId, ct);
        if (existing is not null)
        {
            db.FavoriteItems.Remove(existing);
            await db.SaveChangesAsync(ct);
            return false;
        }

        db.FavoriteItems.Add(new FavoriteItem { ContentType = type, ContentId = contentId });
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> IsFavoriteAsync(ContentType type, int contentId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.FavoriteItems.AnyAsync(f => f.ContentType == type && f.ContentId == contentId, ct);
    }

    public async Task<HashSet<int>> GetFavoriteIdsAsync(ContentType type, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var ids = await db.FavoriteItems.AsNoTracking()
            .Where(f => f.ContentType == type)
            .Select(f => f.ContentId)
            .ToListAsync(ct);
        return ids.ToHashSet();
    }

    public async Task<int> CountFavoritesAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.FavoriteItems.CountAsync(ct);
    }
}
