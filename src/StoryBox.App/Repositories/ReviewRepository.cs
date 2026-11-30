using Microsoft.EntityFrameworkCore;
using StoryBox.Data;
using StoryBox.Models;

namespace StoryBox.Repositories;

public interface IReviewRepository
{
    Task<Review?> GetForContentAsync(ContentType type, int contentId, CancellationToken ct = default);
    Task<(Review Review, bool Created)> UpsertAsync(ContentType type, int contentId, int rating, string? text, CancellationToken ct = default);
    Task<bool> DeleteAsync(int reviewId, CancellationToken ct = default);
    Task<bool> DeleteForContentAsync(ContentType type, int contentId, CancellationToken ct = default);
    Task<List<ReviewDisplay>> GetDisplayAsync(ContentType? type = null, CancellationToken ct = default);
    Task<int> CountAsync(CancellationToken ct = default);
}

public sealed class ReviewRepository(IDbContextFactory<StoryBoxDbContext> factory) : IReviewRepository
{
    public async Task<Review?> GetForContentAsync(ContentType type, int contentId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Reviews.AsNoTracking()
            .FirstOrDefaultAsync(r => r.ContentType == type && r.ContentId == contentId, ct);
    }

    public async Task<(Review Review, bool Created)> UpsertAsync(ContentType type, int contentId, int rating, string? text, CancellationToken ct = default)
    {
        rating = Math.Clamp(rating, 1, 5);
        text = (text ?? string.Empty).Trim();
        if (text.Length > 2000) text = text[..2000];

        await using var db = await factory.CreateDbContextAsync(ct);
        bool contentExists = type == ContentType.Book
            ? await db.Books.AnyAsync(b => b.Id == contentId, ct)
            : await db.Movies.AnyAsync(m => m.Id == contentId, ct);
        if (!contentExists) throw new InvalidOperationException("The selected item no longer exists.");

        var review = await db.Reviews
            .FirstOrDefaultAsync(r => r.ContentType == type && r.ContentId == contentId, ct);
        bool created = review is null;
        if (review is null)
        {
            review = new Review
            {
                ContentType = type,
                ContentId = contentId,
                CreatedAt = DateTime.UtcNow
            };
            db.Reviews.Add(review);
        }

        review.Rating = rating;
        review.Text = text;
        review.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return (review, created);
    }

    public async Task<bool> DeleteAsync(int reviewId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var review = await db.Reviews.FirstOrDefaultAsync(r => r.Id == reviewId, ct);
        if (review is null) return false;
        db.Reviews.Remove(review);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> DeleteForContentAsync(ContentType type, int contentId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var review = await db.Reviews.FirstOrDefaultAsync(r => r.ContentType == type && r.ContentId == contentId, ct);
        if (review is null) return false;
        db.Reviews.Remove(review);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<List<ReviewDisplay>> GetDisplayAsync(ContentType? type = null, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var query = db.Reviews.AsNoTracking().AsQueryable();
        if (type is { } t) query = query.Where(r => r.ContentType == t);
        var reviews = await query.OrderByDescending(r => r.UpdatedAt).Take(400).ToListAsync(ct);

        var bookIds = reviews.Where(r => r.ContentType == ContentType.Book).Select(r => r.ContentId).Distinct().ToArray();
        var movieIds = reviews.Where(r => r.ContentType == ContentType.Movie).Select(r => r.ContentId).Distinct().ToArray();
        var books = await db.Books.AsNoTracking().Where(b => bookIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id, ct);
        var movies = await db.Movies.AsNoTracking()
            .Where(m => movieIds.Contains(m.Id) && !m.IsSeries && m.SeriesId == null)
            .ToDictionaryAsync(m => m.Id, ct);

        var result = new List<ReviewDisplay>();
        foreach (var review in reviews)
        {
            if (review.ContentType == ContentType.Book && books.TryGetValue(review.ContentId, out var book))
            {
                result.Add(new ReviewDisplay(review, book.Title, book.CoverPath, book.Author));
            }
            else if (review.ContentType == ContentType.Movie && movies.TryGetValue(review.ContentId, out var movie))
            {
                result.Add(new ReviewDisplay(review, movie.Title, movie.PosterPath,
                    $"{movie.YearText} · {movie.Director}"));
            }
        }
        return result;
    }

    public async Task<int> CountAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Reviews.CountAsync(ct);
    }
}
