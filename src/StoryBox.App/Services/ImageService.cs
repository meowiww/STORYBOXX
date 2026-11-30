using Avalonia.Media.Imaging;

namespace StoryBox.Services;

public interface IImageService
{
    Bitmap? Load(string? storedPath);
    void ClearCache();
}

/// <summary>Caches cover and avatar bitmaps for the lifetime of the application.</summary>
public sealed class ImageService(AppPaths paths) : IImageService, IDisposable
{
    private readonly Dictionary<string, (DateTime Stamp, Bitmap Bitmap)> _cache = new(StringComparer.OrdinalIgnoreCase);

    public Bitmap? Load(string? storedPath)
    {
        var full = paths.ResolveReadableFile(storedPath);
        if (full is null) return null;

        try
        {
            var stamp = File.GetLastWriteTimeUtc(full);
            lock (_cache)
            {
                if (_cache.TryGetValue(full, out var cached) && cached.Stamp == stamp)
                    return cached.Bitmap;

                var bitmap = new Bitmap(full);
                if (_cache.TryGetValue(full, out var old)) old.Bitmap.Dispose();
                _cache[full] = (stamp, bitmap);
                return bitmap;
            }
        }
        catch
        {
            return null;
        }
    }

    public void ClearCache()
    {
        lock (_cache)
        {
            foreach (var entry in _cache.Values) entry.Bitmap.Dispose();
            _cache.Clear();
        }
    }

    public void Dispose() => ClearCache();
}
