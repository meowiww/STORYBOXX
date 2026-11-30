using StoryBox.Data;
using StoryBox.Localization;
using StoryBox.Models;
using StoryBox.Repositories;

namespace StoryBox.Services;

public interface ISettingsService
{
    UserSettings Current { get; }
    Task LoadAsync(CancellationToken ct = default);
    Task SaveAsync(CancellationToken ct = default);
    event EventHandler? Changed;
}

public sealed class SettingsService(
    ISettingsRepository repository,
    IThemeService themeService,
    IAppLogger logger) : ISettingsService
{
    private readonly SemaphoreSlim _saveLock = new(1, 1);
    private UserSettings _current = new() { Language = "Russian" };

    public UserSettings Current => _current;

    public event EventHandler? Changed;

    public async Task LoadAsync(CancellationToken ct = default)
    {
        _current = await repository.GetAsync(ct);
        themeService.Apply(_current.Theme);
        LocalizationService.Instance.SetLanguage(_current.Language);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task SaveAsync(CancellationToken ct = default)
    {
        await _saveLock.WaitAsync(ct);
        try
        {
            await repository.SaveAsync(_current, ct);
            themeService.Apply(_current.Theme);
            LocalizationService.Instance.SetLanguage(_current.Language);
            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            logger.Log($"Settings save failed: {ex}");
            throw;
        }
        finally
        {
            _saveLock.Release();
        }
    }
}
