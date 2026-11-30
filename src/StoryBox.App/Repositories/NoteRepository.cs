using Microsoft.EntityFrameworkCore;
using StoryBox.Data;
using StoryBox.Models;

namespace StoryBox.Repositories;

public interface INoteRepository
{
    Task<List<NoteDisplay>> GetAllAsync(string? search = null, CancellationToken ct = default);
    Task<List<Note>> GetForBookAsync(int bookId, CancellationToken ct = default);
    Task<Note> CreateAsync(int bookId, int page, string text, CancellationToken ct = default);
    Task<bool> UpdateAsync(int noteId, string text, CancellationToken ct = default);
    Task<bool> DeleteAsync(int noteId, CancellationToken ct = default);
    Task<int> CountAsync(CancellationToken ct = default);
}

public sealed class NoteRepository(IDbContextFactory<StoryBoxDbContext> factory) : INoteRepository
{
    public async Task<List<NoteDisplay>> GetAllAsync(string? search = null, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var query = db.Notes.AsNoTracking().Include(n => n.Book).AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = $"%{search.Trim()}%";
            query = query.Where(n => EF.Functions.Like(n.Text, pattern) ||
                                     (n.Book != null && EF.Functions.Like(n.Book.Title, pattern)));
        }

        var notes = await query.OrderByDescending(n => n.UpdatedAt).Take(400).ToListAsync(ct);
        return notes.Where(n => n.Book is not null)
            .Select(n => new NoteDisplay(n, n.Book!.Title, n.Book.CoverPath))
            .ToList();
    }

    public async Task<List<Note>> GetForBookAsync(int bookId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Notes.AsNoTracking()
            .Where(n => n.BookId == bookId)
            .OrderBy(n => n.PagePosition)
            .ThenByDescending(n => n.UpdatedAt)
            .ToListAsync(ct);
    }

    public async Task<Note> CreateAsync(int bookId, int page, string text, CancellationToken ct = default)
    {
        text = (text ?? string.Empty).Trim();
        if (text.Length == 0) throw new ArgumentException("A note cannot be empty.", nameof(text));
        if (text.Length > 4000) text = text[..4000];

        var note = new Note
        {
            BookId = bookId,
            PagePosition = Math.Max(1, page),
            Text = text,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        await using var db = await factory.CreateDbContextAsync(ct);
        if (!await db.Books.AnyAsync(b => b.Id == bookId, ct))
            throw new InvalidOperationException("The book no longer exists.");

        db.Notes.Add(note);
        await db.SaveChangesAsync(ct);
        return note;
    }

    public async Task<bool> UpdateAsync(int noteId, string text, CancellationToken ct = default)
    {
        text = (text ?? string.Empty).Trim();
        if (text.Length == 0 || text.Length > 4000) return false;

        await using var db = await factory.CreateDbContextAsync(ct);
        var note = await db.Notes.FirstOrDefaultAsync(n => n.Id == noteId, ct);
        if (note is null) return false;
        note.Text = text;
        note.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> DeleteAsync(int noteId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var note = await db.Notes.FirstOrDefaultAsync(n => n.Id == noteId, ct);
        if (note is null) return false;
        db.Notes.Remove(note);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<int> CountAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Notes.CountAsync(ct);
    }
}
