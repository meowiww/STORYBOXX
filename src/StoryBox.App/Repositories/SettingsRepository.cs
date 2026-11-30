using Microsoft.EntityFrameworkCore;
using StoryBox.Data;
using StoryBox.Models;

namespace StoryBox.Repositories;

public interface ISettingsRepository
{
    Task<UserSettings> GetAsync(CancellationToken ct = default);
    Task SaveAsync(UserSettings settings, CancellationToken ct = default);
    Task ResetAsync(CancellationToken ct = default);
}

public sealed class SettingsRepository(IDbContextFactory<StoryBoxDbContext> factory) : ISettingsRepository
{
    public async Task<UserSettings> GetAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var settings = await db.UserSettings.FirstOrDefaultAsync(ct);
        if (settings is not null) return settings;

        settings = new UserSettings();
        db.UserSettings.Add(settings);
        await db.SaveChangesAsync(ct);
        return settings;
    }

    public async Task SaveAsync(UserSettings settings, CancellationToken ct = default)
    {
        settings.Theme = settings.Theme is "Light" or "Dark" or "System" ? settings.Theme : "Dark";
        settings.ReaderTheme = settings.ReaderTheme is "Light" or "Sepia" or "Night" or "Dark" ? settings.ReaderTheme : "Light";
        settings.UiScale = Math.Clamp(settings.UiScale, 0.85, 1.25);
        settings.BaseFontSize = Math.Clamp(settings.BaseFontSize, 12, 20);
        settings.ReaderFontSize = Math.Clamp(settings.ReaderFontSize, 13, 34);
        settings.ReaderLineHeight = Math.Clamp(settings.ReaderLineHeight, 1.2, 2.4);
        settings.ReaderTextWidth = Math.Clamp(settings.ReaderTextWidth, 420, 1100);
        settings.DefaultVolume = Math.Clamp(settings.DefaultVolume, 0, 100);
        settings.Language = settings.Language is "Russian" or "English" ? settings.Language : "Russian";
        settings.LastUpdated = DateTime.UtcNow;

        await using var db = await factory.CreateDbContextAsync(ct);
        var stored = await db.UserSettings.FirstOrDefaultAsync(ct);
        if (stored is null)
        {
            settings.Id = 0;
            db.UserSettings.Add(settings);
        }
        else
        {
            int storedId = stored.Id;
            int storedOwner = stored.OwnerId;
            db.Entry(stored).CurrentValues.SetValues(settings);
            stored.Id = storedId;
            stored.OwnerId = storedOwner;
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task ResetAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await db.UserSettings.ExecuteDeleteAsync(ct);
        db.UserSettings.Add(new UserSettings { Language = "Russian" });
        await db.SaveChangesAsync(ct);
    }
}
