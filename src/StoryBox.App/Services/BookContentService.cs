using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using StoryBox.Data;
using StoryBox.Models;
using VersOne.Epub;

namespace StoryBox.Services;

public sealed record BookPage(int Number, int ChapterIndex, string ChapterTitle, IReadOnlyList<string> Paragraphs)
{
    public string PlainText => string.Join("\n\n", Paragraphs);
}

public sealed record BookChapter(int Index, string Title, int StartPage, int EndPage);

public sealed record TocEntry(string Title, int Page);

public sealed record BookSearchHit(int PageNumber, string ChapterTitle, string Snippet);

public sealed class BookContent
{
    public required string Title { get; init; }
    public required IReadOnlyList<BookPage> Pages { get; init; }
    public required IReadOnlyList<BookChapter> Chapters { get; init; }
    public required IReadOnlyList<TocEntry> TableOfContents { get; init; }
    public required string SourceFormat { get; init; }
    public int TotalPages => Pages.Count;

    public BookPage? PageAt(int number) =>
        Pages.Count == 0 ? null : Pages[Math.Clamp(number, 1, Pages.Count) - 1];

    public IReadOnlyList<BookSearchHit> Search(string query, int limit = 100)
    {
        if (string.IsNullOrWhiteSpace(query) || query.Trim().Length < 2) return [];
        var term = query.Trim();
        var hits = new List<BookSearchHit>();
        foreach (var page in Pages)
        {
            string text = page.PlainText;
            int index = text.IndexOf(term, StringComparison.OrdinalIgnoreCase);
            while (index >= 0 && hits.Count < limit)
            {
                int start = Math.Max(0, index - 55);
                int length = Math.Min(text.Length - start, term.Length + 110);
                string snippet = text.Substring(start, length).Replace('\n', ' ').Trim();
                hits.Add(new BookSearchHit(page.Number, page.ChapterTitle,
                    (start > 0 ? "…" : string.Empty) + snippet + (start + length < text.Length ? "…" : string.Empty)));
                index = text.IndexOf(term, index + Math.Max(1, term.Length), StringComparison.OrdinalIgnoreCase);
            }
            if (hits.Count >= limit) break;
        }
        return hits;
    }
}

public sealed class BookContentException(string message) : Exception(message);

public interface IBookContentService
{
    Task<BookContent> LoadAsync(Book book, CancellationToken ct = default);
    void InvalidateCache(int bookId);
}

/// <summary>
/// Loads real text from TXT or EPUB files and turns it into deterministic reader pages.
/// Page breaks fall on paragraph boundaries; pagination is intentionally independent of
/// window size so reading progress stays stable across sessions and displays.
/// </summary>
public sealed class BookContentService(AppPaths paths, IAppLogger logger) : IBookContentService
{
    private readonly ConcurrentDictionary<string, (DateTime Stamp, long Length, BookContent Content)> _cache = new(StringComparer.OrdinalIgnoreCase);

    private static readonly Regex ChapterRegex = new(
        @"^(?:(?:CHAPTER|Chapter|BOOK|Book|PART|Part|ADVENTURE|Adventure)\s+(?:[IVXLCDM]+|\d+|[A-Za-z]+)(?:[.:\s].*)?|[IVXLCDM]+\.\s+[A-Z][A-Z0-9\s,'’\-:]{2,90})$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex LooseChapterRegex = new(
        @"^(?:CHAPTER|BOOK|PART)\s+[IVXLCDM\d]+[.:]?\s*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex HtmlBreakRegex = new(
        @"<\s*(?:br|/p|/div|/h[1-6]|/li|/tr)\s*/?\s*>",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex TagRegex = new(@"<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex ScriptRegex = new(@"<\s*(script|style)[^>]*>.*?<\s*/\s*\1\s*>",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Singleline);

    public async Task<BookContent> LoadAsync(Book book, CancellationToken ct = default)
    {
        string? fullPath = paths.ResolveReadableFile(book.TextPath);
        if (fullPath is null)
            throw new BookContentException("The book file is missing. Import a TXT or EPUB file to start reading.");

        var info = new FileInfo(fullPath);
        if (_cache.TryGetValue(fullPath, out var cached) && cached.Stamp == info.LastWriteTimeUtc && cached.Length == info.Length)
            return cached.Content;

        BookContent content;
        string extension = Path.GetExtension(fullPath).ToLowerInvariant();
        if (extension == ".epub" || string.Equals(book.TextFormat, "EPUB", StringComparison.OrdinalIgnoreCase))
        {
            content = await LoadEpubAsync(fullPath, book, ct);
        }
        else
        {
            string text = await ReadTextAsync(fullPath, ct);
            content = BuildFromText(text, book, "TXT");
        }

        if (content.Pages.Count == 0)
            throw new BookContentException("The selected file contains no readable text.");

        _cache[fullPath] = (info.LastWriteTimeUtc, info.Length, content);
        logger.Log($"Loaded '{book.Title}' ({content.SourceFormat}): {content.TotalPages} pages");
        return content;
    }

    public void InvalidateCache(int bookId) => _cache.Clear();

    private static async Task<string> ReadTextAsync(string path, CancellationToken ct)
    {
        var fileInfo = new FileInfo(path);
        if (fileInfo.Length > 100L * 1024 * 1024)
            throw new BookContentException("The text file is larger than the 100 MB safety limit.");

        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        string text = await reader.ReadToEndAsync(ct);

        int control = text.Count(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t'));
        if (text.Length > 200 && control > text.Length / 50)
            throw new BookContentException("This file does not look like a plain-text book.");

        return text;
    }

    private async Task<BookContent> LoadEpubAsync(string path, Book book, CancellationToken ct)
    {
        EpubBook epub;
        try
        {
            epub = await Task.Run(() => EpubReader.ReadBookAsync(path), ct);
        }
        catch (Exception ex)
        {
            logger.Log($"EPUB parse failed: {ex.Message}");
            throw new BookContentException("This EPUB file could not be read. It may be damaged or DRM-protected.");
        }

        if (epub is null)
            throw new BookContentException("This EPUB file could not be read.");

        var titles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Walk(IEnumerable<EpubNavigationItem> items)
        {
            foreach (var item in items)
            {
                if (item.HtmlContentFile is { } file && !string.IsNullOrWhiteSpace(item.Title))
                    titles[file.FilePath] = item.Title.Trim();
                if (item.NestedItems.Count > 0) Walk(item.NestedItems);
            }
        }
        Walk(epub.Navigation ?? []);

        var chapters = new List<(string Title, string Body)>();
        int index = 1;
        foreach (var file in epub.ReadingOrder)
        {
            ct.ThrowIfCancellationRequested();
            string html = file.Content ?? string.Empty;
            string plain = HtmlToPlainText(html);
            if (string.IsNullOrWhiteSpace(plain)) continue;

            string title = titles.TryGetValue(file.FilePath, out var t) && !string.IsNullOrWhiteSpace(t)
                ? t
                : $"Section {index}";
            chapters.Add((title, plain));
            index++;
        }

        if (chapters.Count == 0)
            throw new BookContentException("This EPUB file does not contain readable chapters.");

        return BuildFromChapters(chapters, book, "EPUB");
    }

    private static string HtmlToPlainText(string html)
    {
        if (string.IsNullOrWhiteSpace(html)) return string.Empty;
        html = ScriptRegex.Replace(html, " ");
        html = HtmlBreakRegex.Replace(html, "\n\n");
        html = TagRegex.Replace(html, " ");
        html = WebUtility.HtmlDecode(html);
        html = html.Replace("\r\n", "\n").Replace('\r', '\n');
        html = Regex.Replace(html, @"[ \t]+", " ");
        html = Regex.Replace(html, @"\n{3,}", "\n\n");
        return html.Trim();
    }

    private BookContent BuildFromText(string raw, Book book, string format)
    {
        string text = CleanGutenberg(raw);
        text = text.Replace("\r\n", "\n").Replace('\r', '\n');
        text = Regex.Replace(text, @"[ \t]+", " ");
        text = Regex.Replace(text, @"\n{3,}", "\n\n");
        text = text.Trim();

        var lines = text.Split('\n');
        var chapters = new List<(string Title, string Body)>();
        var currentTitle = string.Empty;
        var currentBody = new StringBuilder();

        void Flush()
        {
            string body = currentBody.ToString().Trim();
            if (body.Length > 0)
            {
                chapters.Add((string.IsNullOrWhiteSpace(currentTitle) ? "Text" : currentTitle, body));
            }
            currentBody.Clear();
        }

        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            bool isHeading = IsChapterHeading(line, out var heading);
            if (isHeading)
            {
                Flush();
                currentTitle = heading;
            }
            else
            {
                if (line.StartsWith("[Illustration", StringComparison.OrdinalIgnoreCase)) continue;
                if (line.All(c => c is '*' or ' ' or '_' or '-') && line.Length > 3) continue;
                currentBody.AppendLine(rawLine);
            }
        }
        Flush();

        // Drop the table-of-contents / Gutenberg preamble when real chapters exist.
        if (chapters.Count > 2 && chapters[0].Title.Equals("Text", StringComparison.OrdinalIgnoreCase))
        {
            chapters.RemoveAt(0);
        }

        if (chapters.Count == 0)
            chapters.Add(("Text", text));

        return BuildFromChapters(chapters, book, format);
    }

    private static bool IsChapterHeading(string line, out string heading)
    {
        heading = string.Empty;
        if (line.Length is < 2 or > 110) return false;
        if (!ChapterRegex.IsMatch(line) && !LooseChapterRegex.IsMatch(line)) return false;
        if (line.Count(char.IsLetter) < 2) return false;

        heading = line.Trim().TrimEnd('.');
        return true;
    }

    private static string CleanGutenberg(string text)
    {
        int start = text.IndexOf("*** START OF THE PROJECT GUTENBERG EBOOK", StringComparison.OrdinalIgnoreCase);
        if (start >= 0)
        {
            int lineEnd = text.IndexOf('\n', start);
            if (lineEnd > 0) text = text[(lineEnd + 1)..];
        }

        int end = text.IndexOf("*** END OF THE PROJECT GUTENBERG EBOOK", StringComparison.OrdinalIgnoreCase);
        if (end > 0) text = text[..end];

        return text.Trim();
    }

    private static BookContent BuildFromChapters(List<(string Title, string Body)> source, Book book, string format)
    {
        var pages = new List<BookPage>();
        var chapters = new List<BookChapter>();
        var toc = new List<TocEntry>();

        for (int chapterIndex = 0; chapterIndex < source.Count; chapterIndex++)
        {
            var (title, body) = source[chapterIndex];
            var paragraphs = SplitParagraphs(body);
            if (paragraphs.Count == 0) continue;

            int startPage = pages.Count + 1;
            var buffer = new List<string>();
            int bufferLength = 0;

            void Emit()
            {
                if (buffer.Count == 0) return;
                pages.Add(new BookPage(pages.Count + 1, chapterIndex, title, buffer.ToArray()));
                buffer = [];
                bufferLength = 0;
            }

            foreach (var paragraph in paragraphs)
            {
                foreach (var piece in SplitLongParagraph(paragraph, 2200))
                {
                    if (bufferLength > 0 && bufferLength + piece.Length > 1700)
                    {
                        Emit();
                    }
                    buffer.Add(piece);
                    bufferLength += piece.Length;
                }
            }
            Emit();

            int endPage = pages.Count;
            if (endPage >= startPage)
            {
                chapters.Add(new BookChapter(chapterIndex, title, startPage, endPage));
                toc.Add(new TocEntry(title, startPage));
            }
        }

        if (pages.Count > 0 && toc.Count <= 1 && pages.Count > 18)
        {
            toc.Clear();
            for (int page = 1; page <= pages.Count; page += 10)
            {
                toc.Add(new TocEntry($"Section {toc.Count + 1} · page {page}", page));
            }
        }

        return new BookContent
        {
            Title = book.Title,
            Pages = pages,
            Chapters = chapters,
            TableOfContents = toc,
            SourceFormat = format
        };
    }

    private static List<string> SplitParagraphs(string body)
    {
        var result = new List<string>();
        foreach (var block in Regex.Split(body, @"\n\s*\n"))
        {
            string paragraph = block.Trim();
            if (paragraph.Length == 0) continue;
            paragraph = Regex.Replace(paragraph, @"\s*\n\s*", " ");
            paragraph = Regex.Replace(paragraph, @" {2,}", " ");
            if (paragraph.Length > 0 && !paragraph.All(c => c is '*' or '_' or '-' or ' '))
                result.Add(paragraph);
        }
        return result;
    }

    private static IEnumerable<string> SplitLongParagraph(string paragraph, int max)
    {
        if (paragraph.Length <= max)
        {
            yield return paragraph;
            yield break;
        }

        int position = 0;
        while (position < paragraph.Length)
        {
            int length = Math.Min(max, paragraph.Length - position);
            if (position + length < paragraph.Length)
            {
                int breakAt = paragraph.LastIndexOf(' ', position + length - 1, length);
                if (breakAt > position + max / 2) length = breakAt - position;
            }
            yield return paragraph.Substring(position, length).Trim();
            position += length;
            while (position < paragraph.Length && paragraph[position] == ' ') position++;
        }
    }
}
