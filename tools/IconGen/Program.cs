using SkiaSharp;

// Renders the STORYBOX brand mark exactly as specified:
// a rounded dark-chocolate square, a thin ivory outline, a play triangle
// and a small four-pointed sparkle in the upper-right corner.
// No books, film reels or other decorative elements are added.

string output = args.Length > 0
    ? args[0]
    : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "StoryBox.App", "Assets"));

Directory.CreateDirectory(output);

const int Master = 1024;
using var master = Render(Master);
SavePng(master, Path.Combine(output, "storybox-icon-1024.png"));

int[] sizes = [512, 256, 128, 64, 48, 32, 24, 16];
var pngs = new Dictionary<int, byte[]>();
foreach (int size in sizes)
{
    using var bmp = Render(size);
    string path = Path.Combine(output, size >= 256 ? $"storybox-icon-{size}.png" : $"storybox-icon-{size}.png");
    SavePng(bmp, path);
    using var image = SKImage.FromBitmap(bmp);
    using var data = image.Encode(SKEncodedImageFormat.Png, 100);
    pngs[size] = data.ToArray();
}

// The interface logo is the same square mark, without any extra decoration.
File.Copy(Path.Combine(output, "storybox-icon-512.png"), Path.Combine(output, "storybox-logo.png"), true);

WriteIco(Path.Combine(output, "storybox.ico"), pngs);
Console.WriteLine($"STORYBOX icon set written to {output}");
return;

static SKBitmap Render(int size)
{
    var bmp = new SKBitmap(size, size, SKColorType.Rgba8888, SKAlphaType.Premul);
    using var canvas = new SKCanvas(bmp);
    canvas.Clear(SKColors.Transparent);

    float s = size;
    float pad = s * 0.015f;
    var rect = new SKRect(pad, pad, s - pad, s - pad);
    float radius = s * 0.215f;

    using var background = new SKPaint
    {
        IsAntialias = true,
        Shader = SKShader.CreateLinearGradient(
            new SKPoint(0, 0),
            new SKPoint(s, s),
            [new SKColor(0x38, 0x2C, 0x25), new SKColor(0x24, 0x1D, 0x18)],
            [0f, 1f],
            SKShaderTileMode.Clamp)
    };
    canvas.DrawRoundRect(rect, radius, radius, background);

    using var innerGlow = new SKPaint
    {
        IsAntialias = true,
        Style = SKPaintStyle.Stroke,
        StrokeWidth = Math.Max(1f, s * 0.012f),
        Color = new SKColor(0xF5, 0xF0, 0xE8, 22)
    };
    canvas.DrawRoundRect(new SKRect(pad * 2.4f, pad * 2.4f, s - pad * 2.4f, s - pad * 2.4f), radius * 0.9f, radius * 0.9f, innerGlow);

    using var border = new SKPaint
    {
        IsAntialias = true,
        Style = SKPaintStyle.Stroke,
        StrokeWidth = Math.Max(1f, s * 0.022f),
        Color = new SKColor(0xEF, 0xE4, 0xD2, 235)
    };
    float inset = s * 0.072f;
    canvas.DrawRoundRect(new SKRect(inset, inset, s - inset, s - inset), radius * 0.72f, radius * 0.72f, border);

    // Play triangle, optically centred.
    float cx = s * 0.472f;
    float cy = s * 0.535f;
    float tri = s * 0.205f;
    var triangle = new SKPath();
    triangle.MoveTo(cx - tri * 0.62f, cy - tri);
    triangle.LineTo(cx + tri * 0.98f, cy);
    triangle.LineTo(cx - tri * 0.62f, cy + tri);
    triangle.Close();
    using var playPaint = new SKPaint
    {
        IsAntialias = true,
        Style = SKPaintStyle.Fill,
        Color = new SKColor(0xF7, 0xF0, 0xE4)
    };
    canvas.DrawPath(triangle, playPaint);

    // Four-pointed sparkle, upper right.
    float scx = s * 0.755f;
    float scy = s * 0.245f;
    float outer = s * 0.062f;
    float inner = outer * 0.20f;
    var star = new SKPath();
    star.MoveTo(scx, scy - outer);
    star.QuadTo(scx + inner, scy - inner, scx + outer, scy);
    star.QuadTo(scx + inner, scy + inner, scx, scy + outer);
    star.QuadTo(scx - inner, scy + inner, scx - outer, scy);
    star.QuadTo(scx - inner, scy - inner, scx, scy - outer);
    star.Close();
    using var starPaint = new SKPaint
    {
        IsAntialias = true,
        Style = SKPaintStyle.Fill,
        Color = new SKColor(0xF7, 0xF0, 0xE4)
    };
    canvas.DrawPath(star, starPaint);

    canvas.Flush();
    return bmp;
}

static void SavePng(SKBitmap bitmap, string path)
{
    using var image = SKImage.FromBitmap(bitmap);
    using var data = image.Encode(SKEncodedImageFormat.Png, 100);
    using var stream = File.Create(path);
    data.SaveTo(stream);
}

static void WriteIco(string path, Dictionary<int, byte[]> pngs)
{
    using var stream = File.Create(path);
    using var writer = new BinaryWriter(stream);
    writer.Write((ushort)0);
    writer.Write((ushort)1);
    writer.Write((ushort)pngs.Count);

    int offset = 6 + 16 * pngs.Count;
    foreach (var (size, bytes) in pngs.OrderBy(kv => kv.Key))
    {
        writer.Write((byte)(size >= 256 ? 0 : size));
        writer.Write((byte)(size >= 256 ? 0 : size));
        writer.Write((byte)0);
        writer.Write((byte)0);
        writer.Write((ushort)1);
        writer.Write((ushort)32);
        writer.Write(bytes.Length);
        writer.Write(offset);
        offset += bytes.Length;
    }

    foreach (var (_, bytes) in pngs.OrderBy(kv => kv.Key))
    {
        writer.Write(bytes);
    }
}
