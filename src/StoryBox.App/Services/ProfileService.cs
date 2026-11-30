using SkiaSharp;
using StoryBox.Data;
using StoryBox.Models;
using StoryBox.Repositories;

namespace StoryBox.Services;

public interface IProfileService
{
    UserProfile Current { get; }
    Task<UserProfile> LoadAsync(CancellationToken ct = default);
    Task UpdateNameAsync(string name, CancellationToken ct = default);
    Task<string?> SaveAvatarAsync(string sourcePath, CancellationToken ct = default);
    Task RemoveAvatarAsync(CancellationToken ct = default);
}

public sealed class ProfileService(
    IProfileRepository repository,
    AppPaths paths,
    IAppLogger logger) : IProfileService
{
    private UserProfile _current = new() { Name = "Reader" };

    public UserProfile Current => _current;

    public async Task<UserProfile> LoadAsync(CancellationToken ct = default)
    {
        _current = await repository.GetAsync(ct);
        return _current;
    }

    public async Task UpdateNameAsync(string name, CancellationToken ct = default)
    {
        name = (name ?? string.Empty).Trim();
        if (name.Length is 0 or > 60) throw new ArgumentException("Name must contain between 1 and 60 characters.");
        _current.Name = name;
        await repository.UpdateAsync(_current, ct);
    }

    public async Task<string?> SaveAvatarAsync(string sourcePath, CancellationToken ct = default)
    {
        try
        {
            var info = new FileInfo(sourcePath);
            if (!info.Exists) return null;
            if (info.Length > 8 * 1024 * 1024) return null;

            string ext = Path.GetExtension(sourcePath).ToLowerInvariant();
            if (ext is not (".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp")) return null;

            byte[] bytes = await File.ReadAllBytesAsync(sourcePath, ct);
            using var data = SKData.CreateCopy(bytes);
            using var codec = SKCodec.Create(data);
            if (codec is null || codec.Info.Width is < 16 or > 12000 || codec.Info.Height is < 16 or > 12000)
                return null;

            using var original = SKBitmap.Decode(codec);
            if (original is null) return null;

            const int size = 512;
            using var square = new SKBitmap(size, size);
            using (var canvas = new SKCanvas(square))
            using (var paint = new SKPaint { IsAntialias = true, FilterQuality = SKFilterQuality.High })
            {
                canvas.Clear(new SKColor(0xEA, 0xE1, 0xD5));
                float scale = Math.Max(size / (float)original.Width, size / (float)original.Height);
                float w = original.Width * scale;
                float h = original.Height * scale;
                canvas.DrawBitmap(original, new SKRect((size - w) / 2, (size - h) / 2, (size + w) / 2, (size + h) / 2), paint);
            }

            Directory.CreateDirectory(paths.Avatars);
            string file = $"avatar-{DateTime.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid():N}"[..40] + ".png";
            string target = Path.Combine(paths.Avatars, file);
            using (var image = SKImage.FromBitmap(square))
            using (var encoded = image.Encode(SKEncodedImageFormat.Png, 92))
            using (var stream = File.Create(target))
            {
                encoded.SaveTo(stream);
            }

            string stored = paths.ToStoredPath(target);
            _current.AvatarPath = stored;
            await repository.UpdateAsync(_current, ct);
            return stored;
        }
        catch (Exception ex)
        {
            logger.Log($"Avatar import failed: {ex.Message}");
            return null;
        }
    }

    public async Task RemoveAvatarAsync(CancellationToken ct = default)
    {
        _current.AvatarPath = null;
        await repository.UpdateAsync(_current, ct);
    }
}
