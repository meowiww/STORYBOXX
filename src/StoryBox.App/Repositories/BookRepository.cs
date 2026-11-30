using Microsoft.EntityFrameworkCore;
using StoryBox.Data;
using StoryBox.Models;

namespace StoryBox.Repositories;

public interface IBookRepository
{
    Task<List<Book>> SearchAsync(BookFilter filter, CancellationToken ct = default);
    Task<Book?> GetByIdAsync(int id, CancellationToken ct = default);
    Task<Book?> GetByExternalIdAsync(string externalId, CancellationToken ct = default);
    Task<List<Book>> GetByIdsAsync(IEnumerable<int> ids, CancellationToken ct = default);
    Task<List<Book>> GetPopularAsync(int count, CancellationToken ct = default);
    Task<List<Book>> GetPopularAsync(int count, int offset, CancellationToken ct = default);
    Task<List<Book>> GetRecentlyAddedAsync(int count, CancellationToken ct = default);
    Task<List<Book>> GetRecentlyAddedAsync(int count, int offset, CancellationToken ct = default);
    Task<List<Book>> GetRecommendationsAsync(IEnumerable<string> genres, IEnumerable<int> excludeIds, int count, CancellationToken ct = default);
    Task<Book> AddAsync(Book book, CancellationToken ct = default);
    Task UpdateAsync(Book book, CancellationToken ct = default);
    Task<int> CountAsync(CancellationToken ct = default);
    Task<List<string>> GetLanguagesAsync(CancellationToken ct = default);
    Task<List<string>> GetAuthorsAsync(CancellationToken ct = default);
    Task<Book?> FindDuplicateAsync(string title, string author, CancellationToken ct = default);
}

public sealed class BookRepository(IDbContextFactory<StoryBoxDbContext> factory) : IBookRepository
{
    public async Task<List<Book>> SearchAsync(BookFilter filter, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        IQueryable<Book> query = db.Books.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(filter.Query))
        {
            var term = filter.Query.Trim();
            var pattern = $"%{EscapeLike(term)}%";
            int? yearTerm = int.TryParse(term, out var parsedYear) ? parsedYear : null;
            query = query.Where(b =>
                EF.Functions.Like(b.Title, pattern) ||
                EF.Functions.Like(b.Author, pattern) ||
                EF.Functions.Like(b.Genres, pattern) ||
                EF.Functions.Like(b.Language, pattern) ||
                (b.ISBN != null && EF.Functions.Like(b.ISBN, pattern)) ||
                (yearTerm != null && b.PublicationYear == yearTerm));
        }

        if (filter.YearFrom is { } from) query = query.Where(b => b.PublicationYear >= from);
        if (filter.YearTo is { } to) query = query.Where(b => b.PublicationYear <= to);
        if (!string.IsNullOrWhiteSpace(filter.Language))
            query = query.Where(b => b.Language == filter.Language);
        if (filter.MinRating is { } minRating)
            query = query.Where(b => b.Rating >= minRating);
        if (!string.IsNullOrWhiteSpace(filter.Author))
        {
            var author = $"%{EscapeLike(filter.Author.Trim())}%";
            query = query.Where(b => EF.Functions.Like(b.Author, author));
        }

        if (!string.IsNullOrWhiteSpace(filter.ReadingStatus) &&
            !string.Equals(filter.ReadingStatus, "All", StringComparison.OrdinalIgnoreCase))
        {
            if (string.Equals(filter.ReadingStatus, "Not in library", StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(b => !db.LibraryItems.Any(l =>
                    l.ContentType == ContentType.Book && l.ContentId == b.Id));
            }
            else
            {
                var status = filter.ReadingStatus;
                query = query.Where(b => db.LibraryItems.Any(l =>
                    l.ContentType == ContentType.Book && l.ContentId == b.Id && l.Status == status));
            }
        }

        query = filter.Sort switch
        {
            BookSort.Rating => query.OrderByDescending(b => b.Rating).ThenByDescending(b => b.Popularity),
            BookSort.TitleAsc => query.OrderBy(b => b.Title),
            BookSort.TitleDesc => query.OrderByDescending(b => b.Title),
            BookSort.Newest => query.OrderByDescending(b => b.PublicationYear).ThenBy(b => b.Title),
            BookSort.Oldest => query.OrderBy(b => b.PublicationYear).ThenBy(b => b.Title),
            _ => query.OrderByDescending(b => b.Popularity).ThenByDescending(b => b.Rating)
        };

        var results = await query.Take(400).ToListAsync(ct);

        if (filter.Genres.Count > 0)
        {
            results = results
                .Where(b => filter.Genres.Any(g => b.GenreList.Contains(g, StringComparer.OrdinalIgnoreCase)))
                .ToList();
        }

        return results;
    }

    public async Task<Book?> GetByIdAsync(int id, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Books.AsNoTracking().FirstOrDefaultAsync(b => b.Id == id, ct);
    }

    public async Task<Book?> GetByExternalIdAsync(string externalId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Books.AsNoTracking().FirstOrDefaultAsync(b => b.ExternalId == externalId, ct);
    }

    public async Task<List<Book>> GetByIdsAsync(IEnumerable<int> ids, CancellationToken ct = default)
    {
        var set = ids.Distinct().ToArray();
        if (set.Length == 0) return [];
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Books.AsNoTracking().Where(b => set.Contains(b.Id)).ToListAsync(ct);
    }

    public async Task<List<Book>> GetPopularAsync(int count, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Books.AsNoTracking()
            .OrderByDescending(b => b.Popularity)
            .ThenByDescending(b => b.Rating)
            .Take(Math.Clamp(count, 1, 50))
            .ToListAsync(ct);
    }

    public async Task<List<Book>> GetPopularAsync(int count, int offset, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Books.AsNoTracking()
            .OrderByDescending(b => b.Popularity)
            .ThenByDescending(b => b.Rating)
            .Skip(Math.Max(0, offset))
            .Take(Math.Clamp(count, 1, 50))
            .ToListAsync(ct);
    }

    public async Task<List<Book>> GetRecentlyAddedAsync(int count, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Books.AsNoTracking()
            .OrderByDescending(b => b.AddedAt)
            .Take(Math.Clamp(count, 1, 50))
            .ToListAsync(ct);
    }

    public async Task<List<Book>> GetRecentlyAddedAsync(int count, int offset, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Books.AsNoTracking()
            .OrderByDescending(b => b.AddedAt)
            .Skip(Math.Max(0, offset))
            .Take(Math.Clamp(count, 1, 50))
            .ToListAsync(ct);
    }

    public async Task<List<Book>> GetRecommendationsAsync(IEnumerable<string> genres, IEnumerable<int> excludeIds, int count, CancellationToken ct = default)
    {
        var genreSet = genres.Where(g => !string.IsNullOrWhiteSpace(g)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var excluded = excludeIds.ToHashSet();
        await using var db = await factory.CreateDbContextAsync(ct);
        var candidates = await db.Books.AsNoTracking()
            .OrderByDescending(b => b.Rating)
            .ThenByDescending(b => b.Popularity)
            .Take(200)
            .ToListAsync(ct);

        var preferred = candidates.Where(b => !excluded.Contains(b.Id) &&
                                              (genreSet.Length == 0 || b.GenreList.Any(g => genreSet.Contains(g, StringComparer.OrdinalIgnoreCase))))
            .Take(count)
            .ToList();

        if (preferred.Count >= count) return preferred;

        var filler = candidates.Where(b => !excluded.Contains(b.Id) && preferred.All(p => p.Id != b.Id))
            .Take(count - preferred.Count);
        preferred.AddRange(filler);
        return preferred;
    }

    public async Task<Book> AddAsync(Book book, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        db.Books.Add(book);
        await db.SaveChangesAsync(ct);
        return book;
    }

    public async Task UpdateAsync(Book book, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        db.Books.Update(book);
        await db.SaveChangesAsync(ct);
    }

    public async Task<int> CountAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Books.CountAsync(ct);
    }

    public async Task<List<string>> GetLanguagesAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Books.AsNoTracking()
            .Where(b => b.Language != "")
            .Select(b => b.Language)
            .Distinct()
            .OrderBy(l => l)
            .ToListAsync(ct);
    }

    public async Task<List<string>> GetAuthorsAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Books.AsNoTracking()
            .Select(b => b.Author)
            .Distinct()
            .OrderBy(a => a)
            .Take(300)
            .ToListAsync(ct);
    }

    public async Task<Book?> FindDuplicateAsync(string title, string author, CancellationToken ct = default)
    {
        var t = title.Trim().ToLower();
        var a = author.Trim().ToLower();
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Books.AsNoTracking()
            .FirstOrDefaultAsync(b => b.Title.ToLower() == t && b.Author.ToLower() == a, ct);
    }

    internal static string EscapeLike(string value) =>
        value.Replace("%", "\\%").Replace("_", "\\_");
}
