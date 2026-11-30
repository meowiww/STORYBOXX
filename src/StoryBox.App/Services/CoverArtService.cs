using Avalonia.Platform;
using SkiaSharp;
using StoryBox.Models;

namespace StoryBox.Services;

public interface ICoverArtService
{
    string EnsureBookCover(Book book);
    string EnsureMoviePoster(Movie movie);
    string? SaveExternalCover(byte[] bytes, string prefix);
}

/// <summary>
/// Creates original, locally rendered cover artwork. Nothing is copied from commercial editions or
/// film distributors: every seeded and imported item without artwork receives a unique typographic
/// cover in the STORYBOX palette.
/// </summary>
public sealed class CoverArtService(AppPaths paths) : ICoverArtService
{
    private static readonly object FontLock = new();
    private static SKTypeface? _serif;
    private static SKTypeface? _sans;

    private static readonly (SKColor Top, SKColor Bottom, SKColor Accent)[] BookPalettes =
    [
        (new SKColor(0x3C, 0x4D, 0x47), new SKColor(0x24, 0x31, 0x2D), new SKColor(0xD7, 0xBF, 0x97)),
        (new SKColor(0x6B, 0x46, 0x36), new SKColor(0x3B, 0x26, 0x1E), new SKColor(0xE7, 0xCF, 0xAB)),
        (new SKColor(0x40, 0x46, 0x55), new SKColor(0x25, 0x28, 0x31), new SKColor(0xC9, 0xB9, 0x9B)),
        (new SKColor(0x5A, 0x4A, 0x37), new SKColor(0x32, 0x28, 0x1D), new SKColor(0xE2, 0xC9, 0x9E)),
        (new SKColor(0x4A, 0x3F, 0x3B), new SKColor(0x2A, 0x23, 0x20), new SKColor(0xD9, 0xC3, 0xA5)),
        (new SKColor(0x3B, 0x47, 0x3A), new SKColor(0x1F, 0x29, 0x20), new SKColor(0xCF, 0xBE, 0x94)),
        (new SKColor(0x70, 0x4A, 0x42), new SKColor(0x3E, 0x27, 0x23), new SKColor(0xE8, 0xD0, 0xA9)),
        (new SKColor(0x47, 0x3E, 0x52), new SKColor(0x28, 0x22, 0x30), new SKColor(0xD6, 0xC3, 0xA7))
    ];

    private static readonly (SKColor Top, SKColor Bottom, SKColor Accent)[] MoviePalettes =
    [
        (new SKColor(0x24, 0x28, 0x2B), new SKColor(0x0F, 0x11, 0x12), new SKColor(0xC5, 0xA4, 0x77)),
        (new SKColor(0x2C, 0x24, 0x20), new SKColor(0x10, 0x0D, 0x0B), new SKColor(0xD7, 0xB8, 0x8C)),
        (new SKColor(0x22, 0x2B, 0x2A), new SKColor(0x0C, 0x11, 0x10), new SKColor(0xC1, 0xB1, 0x91)),
        (new SKColor(0x32, 0x25, 0x22), new SKColor(0x12, 0x0C, 0x0B), new SKColor(0xD0, 0xA7, 0x83)),
        (new SKColor(0x26, 0x27, 0x31), new SKColor(0x0E, 0x0E, 0x14), new SKColor(0xC8, 0xBB, 0xA2)),
        (new SKColor(0x30, 0x2A, 0x1F), new SKColor(0x15, 0x12, 0x0C), new SKColor(0xD9, 0xBB, 0x86))
    ];

    public string EnsureBookCover(Book book)
    {
        string slug = Slug($"{book.Title}-{book.Author}");
        string relative = $"Covers/book-{slug}.png";
        string full = Path.Combine(paths.Root, relative);
        if (!File.Exists(full))
        {
            Directory.CreateDirectory(paths.Covers);
            using var bitmap = RenderBookCover(book);
            Save(bitmap, full);
        }
        return relative.Replace('\\', '/');
    }

    public string EnsureMoviePoster(Movie movie)
    {
        string slug = Slug($"{movie.Title}-{movie.ReleaseDate?.Year.ToString() ?? "unknown"}");
        string relative = $"Covers/movie-{slug}.png";
        string full = Path.Combine(paths.Root, relative);
        if (!File.Exists(full))
        {
            Directory.CreateDirectory(paths.Covers);
            using var bitmap = RenderMoviePoster(movie);
            Save(bitmap, full);
        }
        return relative.Replace('\\', '/');
    }

    public string? SaveExternalCover(byte[] bytes, string prefix)
    {
        if (bytes.Length is 0 or > 12 * 1024 * 1024) return null;

        try
        {
            using var data = SKData.CreateCopy(bytes);
            using var codec = SKCodec.Create(data);
            if (codec is null) return null;

            using var bitmap = SKBitmap.Decode(codec);
            if (bitmap is null) return null;

            // Normalise to a 2:3 JPEG-free PNG, capped at 900 px high.
            int width = 600;
            int height = 900;
            using var target = new SKBitmap(width, height);
            using (var canvas = new SKCanvas(target))
            using (var paint = new SKPaint { IsAntialias = true, FilterQuality = SKFilterQuality.High })
            {
                canvas.Clear(new SKColor(0xEA, 0xE1, 0xD5));
                float scale = Math.Max(width / (float)bitmap.Width, height / (float)bitmap.Height);
                float w = bitmap.Width * scale;
                float h = bitmap.Height * scale;
                var dest = new SKRect((width - w) / 2, (height - h) / 2, (width + w) / 2, (height + h) / 2);
                canvas.DrawBitmap(bitmap, dest, paint);
            }

            var slug = Slug(prefix);
            string name = slug.Length > 85 ? slug[..85] + ".png" : slug + ".png";
            string relative = $"Covers/{name}";
            Save(target, Path.Combine(paths.Root, relative));
            return relative.Replace('\\', '/');
        }
        catch
        {
            return null;
        }
    }

    private static SKBitmap RenderBookCover(Book book)
    {
        var (top, bottom, accent) = BookPalettes[StableHash(book.Title) % BookPalettes.Length];
        var bitmap = new SKBitmap(600, 900, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        using var background = new SKPaint
        {
            Shader = SKShader.CreateLinearGradient(
                new SKPoint(0, 0), new SKPoint(600, 900),
                [top, bottom], [0f, 1f], SKShaderTileMode.Clamp)
        };
        canvas.DrawRect(new SKRect(0, 0, 600, 900), background);

        DrawPaperGrain(canvas, 600, 900, StableHash(book.Title));

        using var frame = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.4f,
            Color = accent.WithAlpha(150)
        };
        canvas.DrawRect(new SKRect(32, 32, 568, 868), frame);
        using var frame2 = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 0.8f,
            Color = accent.WithAlpha(80)
        };
        canvas.DrawRect(new SKRect(41, 41, 559, 859), frame2);

        var serif = GetSerif();
        var sans = GetSans();

        // Publisher line.
        DrawCentered(canvas, "STORYBOX  CLASSICS", sans, 14, accent.WithAlpha(220), 92, 600);
        DrawCentered(canvas, "·  ·  ·", sans, 14, accent.WithAlpha(130), 116, 600);

        // Abstract motif.
        using var motif = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.2f,
            Color = accent.WithAlpha(95)
        };
        canvas.DrawCircle(300, 320, 92, motif);
        canvas.DrawCircle(300, 320, 118, motif);
        using var motifFill = new SKPaint
        {
            IsAntialias = true,
            Color = accent.WithAlpha(28)
        };
        canvas.DrawCircle(300, 320, 76, motifFill);
        canvas.DrawLine(208, 320, 392, 320, motif);
        using var small = new SKPaint { IsAntialias = true, Color = accent.WithAlpha(190) };
        canvas.DrawCircle(300, 320, 3.5f, small);

        // Title block.
        float titleSize = FitTitle(book.Title, serif, 600 - 140, 4, 56, 30);
        var lines = WrapText(book.Title.ToUpperInvariant(), serif, titleSize, 460);
        float y = 505 - (lines.Count - 1) * (titleSize * 0.62f);
        using var titlePaint = new SKPaint
        {
            IsAntialias = true,
            Typeface = serif,
            TextSize = titleSize,
            Color = new SKColor(0xF7, 0xF0, 0xE4),
            TextAlign = SKTextAlign.Center,
            IsStroke = false
        };
        foreach (var line in lines.Take(4))
        {
            canvas.DrawText(line, 300, y, titlePaint);
            y += titleSize * 1.23f;
        }

        // Divider and author.
        DrawCentered(canvas, "———", serif, 20, accent.WithAlpha(170), (int)(y + 18), 600);
        DrawCentered(canvas, book.Author.ToUpperInvariant(), sans, 17, new SKColor(0xF0, 0xE6, 0xD7, 235), (int)(y + 64), 600);

        // Footer.
        using var footerPaint = new SKPaint
        {
            IsAntialias = true,
            Typeface = sans,
            TextSize = 13,
            Color = accent.WithAlpha(190),
            TextAlign = SKTextAlign.Center
        };
        canvas.DrawText(book.YearText, 300, 812, footerPaint);
        using var rule = new SKPaint { Color = accent.WithAlpha(100), StrokeWidth = 0.8f };
        canvas.DrawLine(250, 790, 350, 790, rule);
        canvas.Flush();
        return bitmap;
    }

    private static SKBitmap RenderMoviePoster(Movie movie)
    {
        var (top, bottom, accent) = MoviePalettes[StableHash(movie.Title) % MoviePalettes.Length];
        var bitmap = new SKBitmap(600, 900, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        using var background = new SKPaint
        {
            Shader = SKShader.CreateLinearGradient(
                new SKPoint(0, 0), new SKPoint(0, 900),
                [top, bottom], [0f, 1f], SKShaderTileMode.Clamp)
        };
        canvas.DrawRect(new SKRect(0, 0, 600, 900), background);

        // Cinematic glow.
        using var glow = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateRadialGradient(
                new SKPoint(300, 330), 260,
                [accent.WithAlpha(60), accent.WithAlpha(0)],
                [0f, 1f], SKShaderTileMode.Clamp)
        };
        canvas.DrawCircle(300, 330, 260, glow);

        DrawPaperGrain(canvas, 600, 900, StableHash(movie.Title) + 7);

        using var frame = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.2f,
            Color = accent.WithAlpha(110)
        };
        canvas.DrawRect(new SKRect(34, 34, 566, 866), frame);

        var serif = GetSerif();
        var sans = GetSans();

        DrawCentered(canvas, "STORYBOX  CINEMA", sans, 13, accent.WithAlpha(200), 78, 600);
        using var line = new SKPaint { Color = accent.WithAlpha(90), StrokeWidth = 0.8f };
        canvas.DrawLine(210, 96, 390, 96, line);

        // Abstract "moon" motif.
        using var circleStroke = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1f,
            Color = accent.WithAlpha(130)
        };
        canvas.DrawCircle(300, 300, 118, circleStroke);
        canvas.DrawCircle(300, 300, 88, circleStroke);
        using var arc = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 2f,
            Color = accent.WithAlpha(170)
        };
        using var arcPath = new SKPath();
        arcPath.AddArc(new SKRect(212, 212, 388, 388), -60, 120);
        canvas.DrawPath(arcPath, arc);
        using var dot = new SKPaint { IsAntialias = true, Color = accent.WithAlpha(200) };
        canvas.DrawCircle(300, 300, 4, dot);

        float titleSize = FitTitle(movie.Title, serif, 460, 3, 62, 32);
        var lines = WrapText(movie.Title.ToUpperInvariant(), serif, titleSize, 460);
        float y = 560 - (lines.Count - 1) * (titleSize * 0.62f);
        using var titlePaint = new SKPaint
        {
            IsAntialias = true,
            Typeface = serif,
            TextSize = titleSize,
            Color = new SKColor(0xF7, 0xF1, 0xE5),
            TextAlign = SKTextAlign.Center
        };
        foreach (var l in lines.Take(3))
        {
            canvas.DrawText(l, 300, y, titlePaint);
            y += titleSize * 1.17f;
        }

        DrawCentered(canvas, $"{movie.YearText}   ·   {movie.Genre}".ToUpperInvariant(), sans, 13,
            accent.WithAlpha(230), (int)(y + 16), 600);
        if (!string.IsNullOrWhiteSpace(movie.Director))
        {
            DrawCentered(canvas, $"DIRECTED BY {movie.Director.ToUpperInvariant()}", sans, 11,
                accent.WithAlpha(180), (int)(y + 48), 600);
        }

        using var bottomPaint = new SKPaint
        {
            IsAntialias = true,
            Typeface = sans,
            TextSize = 12,
            Color = accent.WithAlpha(150),
            TextAlign = SKTextAlign.Center
        };
        canvas.DrawText("ORIGINAL STORYBOX ARTWORK", 300, 826, bottomPaint);
        canvas.Flush();
        return bitmap;
    }

    private static void DrawPaperGrain(SKCanvas canvas, int width, int height, int seed)
    {
        var random = new Random(seed);
        using var paint = new SKPaint { IsAntialias = true };
        for (int i = 0; i < 460; i++)
        {
            paint.Color = new SKColor(0xFF, 0xF8, 0xEB, (byte)random.Next(3, 12));
            float x = random.Next(width);
            float y = random.Next(height);
            float r = random.Next(1, 3);
            canvas.DrawCircle(x, y, r, paint);
        }
    }

    private static float FitTitle(string text, SKTypeface typeface, float maxWidth, int maxLines, float start, float min)
    {
        for (float size = start; size >= min; size -= 2)
        {
            if (WrapText(text.ToUpperInvariant(), typeface, size, maxWidth).Count <= maxLines) return size;
        }
        return min;
    }

    private static List<string> WrapText(string text, SKTypeface typeface, float size, float maxWidth)
    {
        using var paint = new SKPaint { Typeface = typeface, TextSize = size, IsAntialias = true };
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var lines = new List<string>();
        var current = new System.Text.StringBuilder();

        foreach (var word in words)
        {
            string candidate = current.Length == 0 ? word : $"{current} {word}";
            if (paint.MeasureText(candidate) <= maxWidth || current.Length == 0)
            {
                current.Clear();
                current.Append(candidate);
            }
            else
            {
                lines.Add(current.ToString());
                current.Clear();
                current.Append(word);
            }
        }

        if (current.Length > 0) lines.Add(current.ToString());
        return lines;
    }

    private static void DrawCentered(SKCanvas canvas, string text, SKTypeface typeface, float size, SKColor color, float y, int canvasWidth)
    {
        using var paint = new SKPaint
        {
            IsAntialias = true,
            Typeface = typeface,
            TextSize = size,
            Color = color,
            TextAlign = SKTextAlign.Center
        };
        canvas.DrawText(text, canvasWidth / 2f, y, paint);
    }

    private static void DrawCentered(SKCanvas canvas, string text, SKTypeface typeface, float size, SKColor color, int y, int canvasWidth)
        => DrawCentered(canvas, text, typeface, size, color, (float)y, canvasWidth);

    private static void Save(SKBitmap bitmap, string fullPath)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 92);
        using var stream = File.Create(fullPath);
        data.SaveTo(stream);
    }

    private static SKTypeface GetSerif()
    {
        lock (FontLock)
        {
            return _serif ??= LoadTypeface("Lora.ttf", ["Georgia", "Cambria", "Times New Roman"]);
        }
    }

    private static SKTypeface GetSans()
    {
        lock (FontLock)
        {
            return _sans ??= LoadTypeface("Inter.ttf", ["Segoe UI", "Arial"]);
        }
    }

    private static SKTypeface LoadTypeface(string assetName, string[] fallbacks)
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri($"avares://STORYBOX/Assets/Fonts/{assetName}"));
            var face = SKTypeface.FromStream(stream);
            if (face is not null) return face;
        }
        catch
        {
            // Fall through to a system font.
        }

        foreach (var fallback in fallbacks)
        {
            var face = SKTypeface.FromFamilyName(fallback);
            if (face is not null) return face;
        }
        return SKTypeface.Default;
    }

    private static int StableHash(string text)
    {
        unchecked
        {
            int hash = 23;
            foreach (char c in text) hash = hash * 31 + c;
            return Math.Abs(hash);
        }
    }

    private static string Slug(string text)
    {
        var chars = text.ToLowerInvariant()
            .Select(c => char.IsLetterOrDigit(c) ? c : '-')
            .ToArray();
        var slug = new string(chars).Trim('-');
        while (slug.Contains("--", StringComparison.Ordinal)) slug = slug.Replace("--", "-");
        if (slug.Length > 60) slug = slug[..60].Trim('-');
        return string.IsNullOrWhiteSpace(slug) ? "storybox" : slug;
    }
}
