using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StoryBox.Data;
using StoryBox.Localization;
using StoryBox.Models;
using StoryBox.Repositories;
using StoryBox.Services;

namespace StoryBox.ViewModels.Pages;

public sealed partial class SettingsPageViewModel : PageViewModel
{
    private readonly ISettingsService _settings;
    private readonly ISettingsRepository _settingsRepo;
    private readonly IAuthService _auth;
    private readonly IBackupService _backup;
    private readonly IDataMaintenanceService _maintenance;
    private readonly IProgressRepository _progress;
    private readonly IDialogService _dialogs;
    private readonly IImageService _images;
    private readonly IToastService _toast;
    private readonly AppPaths _paths;
    private readonly IReviewRepository _reviews;
    private readonly INavigationService _navigation;
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(420) };
    private bool _loading;

    public SettingsPageViewModel(
        ISettingsService settings,
        ISettingsRepository settingsRepo,
        IAuthService auth,
        IBackupService backup,
        IDataMaintenanceService maintenance,
        IProgressRepository progress,
        IDialogService dialogs,
        IImageService images,
        IToastService toast,
        AppPaths paths,
        IReviewRepository reviews,
        INavigationService navigation,
        IAppLogger logger) : base(logger)
    {
        _settings = settings;
        _settingsRepo = settingsRepo;
        _auth = auth;
        _backup = backup;
        _maintenance = maintenance;
        _progress = progress;
        _dialogs = dialogs;
        _images = images;
        _toast = toast;
        _paths = paths;
        _reviews = reviews;
        _navigation = navigation;

        _saveTimer.Tick += async (_, _) =>
        {
            _saveTimer.Stop();
            await SaveSettingsAsync();
        };
    }

    public override string Title => LocalizationService.Instance.T("page.settings");

    public ObservableCollection<BackupInfo> Backups { get; } = [];
    public ObservableCollection<MyReviewItem> MyReviews { get; } = [];
    public bool HasMyReviews => MyReviews.Count > 0;
    public ObservableCollection<string> ThemeOptions { get; } = ["Light", "Dark", "System"];
    public IReadOnlyList<string> ReaderThemeOptions { get; } = ["Light", "Sepia", "Night"];
    public IReadOnlyList<string> LanguageOptions { get; } = ["Русский", "English"];

    [ObservableProperty] private string _selectedTheme = "Dark";
    [ObservableProperty] private double _readerFontSize = 19;
    [ObservableProperty] private double _readerLineHeight = 1.75;
    [ObservableProperty] private double _readerTextWidth = 720;
    [ObservableProperty] private string _selectedReaderTheme = "Light";
    [ObservableProperty] private int _defaultVolume = 80;
    [ObservableProperty] private bool _autoResume = true;
    [ObservableProperty] private bool _autoPlayNext = true;
    [ObservableProperty] private string _selectedLanguage = "Русский";

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isSaving;
    [ObservableProperty] private string _saveStatus = string.Empty;
    [ObservableProperty] private string _databaseSizeText = string.Empty;
    [ObservableProperty] private string _mediaSizeText = string.Empty;
    [ObservableProperty] private string _cacheSizeText = string.Empty;
    [ObservableProperty] private string _backupStatus = string.Empty;
    [ObservableProperty] private bool _hasBackups;
    [ObservableProperty] private string _lastBackupText = string.Empty;
    [ObservableProperty] private bool _isOnline = true;
    [ObservableProperty] private string _accountName = string.Empty;
    [ObservableProperty] private string _accountEmail = string.Empty;
    [ObservableProperty] private string _memberSinceText = string.Empty;

    partial void OnSelectedThemeChanged(string value) => ScheduleSave();
    partial void OnReaderFontSizeChanged(double value)
    {
        OnPropertyChanged(nameof(ReaderFontLabel));
        ScheduleSave();
    }
    partial void OnReaderLineHeightChanged(double value)
    {
        OnPropertyChanged(nameof(LineHeightLabel));
        ScheduleSave();
    }
    partial void OnReaderTextWidthChanged(double value)
    {
        OnPropertyChanged(nameof(TextWidthLabel));
        ScheduleSave();
    }
    partial void OnSelectedReaderThemeChanged(string value)
    {
        OnPropertyChanged(nameof(IsReaderLight));
        OnPropertyChanged(nameof(IsReaderSepia));
        OnPropertyChanged(nameof(IsReaderNight));
        ScheduleSave();
    }
    partial void OnDefaultVolumeChanged(int value)
    {
        OnPropertyChanged(nameof(VolumeLabel));
        ScheduleSave();
    }
    partial void OnAutoResumeChanged(bool value) => ScheduleSave();
    partial void OnAutoPlayNextChanged(bool value) => ScheduleSave();
    partial void OnSelectedLanguageChanged(string value) => ScheduleSave();

    public string ReaderFontLabel => $"{ReaderFontSize:0} px";
    public string LineHeightLabel => $"{ReaderLineHeight:0.00}×";
    public string TextWidthLabel => $"{ReaderTextWidth:0} px";
    public string VolumeLabel => $"{DefaultVolume}%";
    public bool IsReaderLight => SelectedReaderTheme == "Light";
    public bool IsReaderSepia => SelectedReaderTheme == "Sepia";
    public bool IsReaderNight => SelectedReaderTheme == "Night";

    public override async Task OnNavigatedToAsync() => await LoadAsync();

    public override Task OnNavigatedFromAsync()
    {
        _saveTimer.Stop();
        return Task.CompletedTask;
    }

    protected override void OnLocaleChanged()
    {
        // Rebuild the theme list so its item containers re-run the label converter.
        string theme = SelectedTheme;
        bool wasLoading = _loading;
        _loading = true;
        try
        {
            ThemeOptions.Clear();
            ThemeOptions.Add("Light");
            ThemeOptions.Add("Dark");
            ThemeOptions.Add("System");
            SelectedTheme = theme;
        }
        finally
        {
            _loading = wasLoading;
        }

        if (_auth.CurrentAccount is { } account)
            MemberSinceText = string.Format(
                LocalizationService.Instance.T("settings.accountCreated"),
                account.CreatedAt.ToLocalTime().ToString("d MMMM yyyy"));

        if (SaveStatus.Length > 0)
            SaveStatus = string.Empty;

        _ = LoadBackupsAsync();
    }

    private async Task LoadAsync()
    {
        IsBusy = true;
        ClearError();
        _loading = true;
        try
        {
            await _settings.LoadAsync();
            var current = _settings.Current;
            SelectedTheme = ThemeOptions.Contains(current.Theme) ? current.Theme : "Light";
            ReaderFontSize = Math.Clamp(current.ReaderFontSize, 14, 30);
            ReaderLineHeight = Math.Clamp(current.ReaderLineHeight, 1.2, 2.4);
            ReaderTextWidth = Math.Clamp(current.ReaderTextWidth, 560, 900);
            SelectedReaderTheme = ReaderThemeOptions.Contains(current.ReaderTheme) ? current.ReaderTheme : "Light";
            DefaultVolume = Math.Clamp(current.DefaultVolume, 0, 100);
            AutoResume = current.AutoResume;
            AutoPlayNext = current.AutoPlayNext;
            SelectedLanguage = current.Language == "English" ? "English" : "Русский";

            if (_auth.CurrentAccount is { } account)
            {
                AccountName = account.Username;
                AccountEmail = account.Email;
                MemberSinceText = string.Format(
                    LocalizationService.Instance.T("settings.accountCreated"),
                    account.CreatedAt.ToLocalTime().ToString("d MMMM yyyy"));
            }

            RefreshStorage();
            await LoadBackupsAsync();
            await LoadMyReviewsAsync();

            // The static "saved automatically" hint already sits under the status line.
            // Leaving SaveStatus empty avoids showing the same sentence twice.
            SaveStatus = string.Empty;
        }
        catch (Exception ex)
        {
            Logger.Log($"Settings load failed: {ex}");
            ErrorMessage = "Settings could not be loaded. Defaults are shown and will be saved when changed.";
        }
        finally
        {
            _loading = false;
            IsBusy = false;
        }
    }

    private void ScheduleSave()
    {
        if (_loading) return;
        SaveStatus = LocalizationService.Instance.T("settings.saving");
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private async Task SaveSettingsAsync()
    {
        if (_loading) return;
        IsSaving = true;
        try
        {
            var current = _settings.Current;
            current.Theme = SelectedTheme;
            current.ReaderFontSize = ReaderFontSize;
            current.ReaderLineHeight = ReaderLineHeight;
            current.ReaderTextWidth = ReaderTextWidth;
            current.ReaderTheme = SelectedReaderTheme;
            current.DefaultVolume = DefaultVolume;
            current.AutoResume = AutoResume;
            current.AutoPlayNext = AutoPlayNext;
            current.Language = SelectedLanguage == "English" ? "English" : "Russian";
            current.LastUpdated = DateTime.UtcNow;
            await _settings.SaveAsync();
            SaveStatus = string.Format(LocalizationService.Instance.T("settings.savedAt"), DateTime.Now.ToString("HH:mm"));
        }
        catch (Exception ex)
        {
            Logger.Log($"Settings save failed: {ex}");
            SaveStatus = LocalizationService.Instance.T("settings.saveFailed");
            _toast.Show(LocalizationService.Instance.T("toast.settingsFailed"), ToastKind.Error);
        }
        finally
        {
            IsSaving = false;
        }
    }

    [RelayCommand]
    private async Task SaveNowAsync()
    {
        _saveTimer.Stop();
        await SaveSettingsAsync();
        _toast.Show(LocalizationService.Instance.T("toast.settingsSaved"), ToastKind.Success);
    }

    [RelayCommand]
    private async Task ChangePasswordAsync()
    {
        if (await _dialogs.ChangePasswordAsync())
            _toast.Show(LocalizationService.Instance.T("toast.passwordChanged"), ToastKind.Success);
    }

    private void RefreshStorage()
    {
        DatabaseSizeText = FormatSize(_maintenance.GetDatabaseSize());
        long media = DirectorySize(_paths.Covers) + DirectorySize(_paths.Books) +
                     DirectorySize(_paths.Videos) + DirectorySize(_paths.Avatars);
        MediaSizeText = FormatSize(media);
        CacheSizeText = FormatSize(DirectorySize(_paths.Temp));
    }

    private static long DirectorySize(string path)
    {
        try
        {
            if (!Directory.Exists(path)) return 0;
            return Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
                .Sum(f => { try { return new FileInfo(f).Length; } catch { return 0L; } });
        }
        catch
        {
            return 0;
        }
    }

    [RelayCommand]
    private async Task LoadBackupsAsync()
    {
        try
        {
            var list = await _backup.ListAsync();
            Backups.Clear();
            foreach (var item in list) Backups.Add(item);
            HasBackups = Backups.Count > 0;
            LastBackupText = Backups.Count == 0
                ? LocalizationService.Instance.T("settings.noBackups")
                : string.Format(
                    LocalizationService.Instance.T("settings.latestBackup"),
                    $"{Backups[0].CreatedText} · {Backups[0].SizeText}");
            BackupStatus = Backups.Count == 0
                ? LocalizationService.Instance.T("settings.backupsHint")
                : Backups.Count == 1
                    ? LocalizationService.Instance.T("settings.backupCountOne")
                    : string.Format(
                        LocalizationService.Instance.T("settings.backupCount"), Backups.Count);
        }
        catch (Exception ex)
        {
            Logger.Log($"Backup list failed: {ex}");
            BackupStatus = LocalizationService.Instance.T("settings.backupsFailed");
        }
    }

    [RelayCommand]
    private async Task CreateBackupAsync()
    {
        IsBusy = true;
        BackupStatus = LocalizationService.Instance.T("settings.backupCreating");
        try
        {
            var info = await _backup.CreateAsync();
            await LoadBackupsAsync();
            BackupStatus = $"Backup created: {info.FileName} ({info.SizeText}).";
            _toast.Show(LocalizationService.Instance.T("toast.backupCreated"), ToastKind.Success);
        }
        catch (BackupException ex)
        {
            BackupStatus = ex.Message;
        }
        catch (Exception ex)
        {
            Logger.Log($"Backup creation failed: {ex}");
            BackupStatus = LocalizationService.Instance.T("settings.backupCreateFailed");
            _toast.Show(LocalizationService.Instance.T("toast.backupFailed"), ToastKind.Error);
        }
        finally
        {
            IsBusy = false;
            RefreshStorage();
        }
    }

    [RelayCommand]
    private async Task RestoreBackupAsync(BackupInfo? info)
    {
        if (info is null) return;
        bool confirmed = await _dialogs.ConfirmAsync("Restore backup",
            "Restoring replaces your current library, progress, notes and reviews with the contents of this backup. " +
            "A safety copy of the current database is created first. Continue?",
            "Restore", danger: true);
        if (!confirmed) return;

        IsBusy = true;
        try
        {
            string message = await _backup.RestoreAsync(info.FullPath);
            _images.ClearCache();
            await _dialogs.ShowMessageAsync("Restore complete", message);
            RefreshStorage();
        }
        catch (BackupException ex)
        {
            _toast.Show(ex.Message, ToastKind.Error);
        }
        catch (Exception ex)
        {
            Logger.Log($"Backup restore failed: {ex}");
            _toast.Show("The backup could not be restored.", ToastKind.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RestoreFromFileAsync()
    {
        string? path = await _dialogs.PickBackupAsync();
        if (string.IsNullOrWhiteSpace(path)) return;
        bool confirmed = await _dialogs.ConfirmAsync(LocalizationService.Instance.T("settings.restoreConfirm"),
            LocalizationService.Instance.T("settings.restoreConfirmText"),
            LocalizationService.Instance.T("settings.restore"), danger: true);
        if (!confirmed) return;

        IsBusy = true;
        try
        {
            string message = await _backup.RestoreAsync(path);
            _images.ClearCache();
            await _dialogs.ShowMessageAsync(LocalizationService.Instance.T("settings.restoreComplete"), message);
        }
        catch (BackupException ex)
        {
            _toast.Show(ex.Message, ToastKind.Error);
        }
        catch (Exception ex)
        {
            Logger.Log($"Backup file restore failed: {ex}");
            _toast.Show(LocalizationService.Instance.T("toast.backupRestoreFailed"), ToastKind.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task DeleteBackupAsync(BackupInfo? info)
    {
        if (info is null) return;
        if (!await _dialogs.ConfirmAsync(LocalizationService.Instance.T("settings.deleteBackupConfirm"),
            string.Format(LocalizationService.Instance.T("settings.deleteBackupConfirmText"), info.FileName),
            LocalizationService.Instance.T("common.delete"), danger: true))
            return;
        try
        {
            await _backup.DeleteAsync(info.FullPath);
            await LoadBackupsAsync();
            _toast.Show(LocalizationService.Instance.T("toast.backupDeleted"), ToastKind.Info);
        }
        catch (BackupException ex)
        {
            _toast.Show(ex.Message, ToastKind.Error);
        }
        catch (Exception ex)
        {
            Logger.Log($"Backup delete failed: {ex}");
            _toast.Show(LocalizationService.Instance.T("toast.backupDeleteFailed"), ToastKind.Error);
        }
    }

    [RelayCommand]
    private async Task OpenBackupFolderAsync()
    {
        try
        {
            if (!Directory.Exists(_paths.Backups)) Directory.CreateDirectory(_paths.Backups);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_paths.Backups}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Logger.Log($"Open backup folder failed: {ex.Message}");
            _toast.Show(LocalizationService.Instance.T("toast.folderOpenFailed"), ToastKind.Error);
        }
    }

    [RelayCommand]
    private void OpenDataFolder()
    {
        try
        {
            Directory.CreateDirectory(_paths.Root);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_paths.Root}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Logger.Log($"Open data folder failed: {ex.Message}");
            _toast.Show(LocalizationService.Instance.T("toast.folderOpenFailed"), ToastKind.Error);
        }
    }

    [RelayCommand]
    private async Task ClearHistoryAsync()
    {
        if (!await _dialogs.ConfirmAsync(LocalizationService.Instance.T("settings.clearHistory"),
                LocalizationService.Instance.T("settings.clearHistoryConfirmText"),
                LocalizationService.Instance.T("settings.clearHistory"), danger: true)) return;
        try
        {
            await _progress.ClearAllHistoryAsync();
            _toast.Show(LocalizationService.Instance.T("history.cleared"), ToastKind.Success);
        }
        catch (Exception ex)
        {
            Logger.Log($"Clear history failed: {ex}");
            _toast.Show(LocalizationService.Instance.T("history.clearFailed"), ToastKind.Error);
        }
    }

    [RelayCommand]
    private async Task ClearAllActivityAsync()
    {
        if (!await _dialogs.ConfirmAsync(LocalizationService.Instance.T("settings.clearAll"),
                LocalizationService.Instance.T("settings.clearAllConfirmText"),
                LocalizationService.Instance.T("settings.clearAll"), danger: true)) return;
        IsBusy = true;
        try
        {
            await _maintenance.ClearAllActivityAsync();
            _toast.Show(LocalizationService.Instance.T("toast.activityCleared"), ToastKind.Success);
            RefreshStorage();
        }
        catch (Exception ex)
        {
            Logger.Log($"Clear activity failed: {ex}");
            _toast.Show(LocalizationService.Instance.T("toast.activityClearFailed"), ToastKind.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task VacuumDatabaseAsync()
    {
        IsBusy = true;
        try
        {
            await _maintenance.VacuumAsync();
            RefreshStorage();
            _toast.Show(LocalizationService.Instance.T("toast.databaseCompacted"), ToastKind.Success);
        }
        catch (Exception ex)
        {
            Logger.Log($"Vacuum failed: {ex}");
            _toast.Show(LocalizationService.Instance.T("toast.databaseCompactFailed"), ToastKind.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ResetSettingsAsync()
    {
        if (!await _dialogs.ConfirmAsync("Reset settings",
                "Restore theme, reading, playback and language settings to their defaults? " +
                "Your library and activity are kept.", "Reset settings", danger: true)) return;
        IsBusy = true;
        try
        {
            await _settingsRepo.ResetAsync();
            await _settings.LoadAsync();
            var current = _settings.Current;
            _loading = true;
            SelectedTheme = current.Theme;
            ReaderFontSize = current.ReaderFontSize;
            ReaderLineHeight = current.ReaderLineHeight;
            ReaderTextWidth = current.ReaderTextWidth;
            SelectedReaderTheme = current.ReaderTheme;
            DefaultVolume = current.DefaultVolume;
            AutoResume = current.AutoResume;
            AutoPlayNext = current.AutoPlayNext;
            SelectedLanguage = current.Language == "English" ? "English" : "Русский";
            _loading = false;
            SaveStatus = LocalizationService.Instance.T("settings.savedAt");
            _toast.Show(LocalizationService.Instance.T("toast.settingsReset"), ToastKind.Success);
        }
        catch (Exception ex)
        {
            Logger.Log($"Settings reset failed: {ex}");
            _toast.Show(LocalizationService.Instance.T("toast.settingsResetFailed"), ToastKind.Error);
        }
        finally
        {
            _loading = false;
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void SetReaderTheme(string theme)
    {
        SelectedReaderTheme = ReaderThemeOptions.Contains(theme) ? theme : "Light";
    }

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync();

    public sealed class MyReviewItem
    {
        public MyReviewItem(ReviewDisplay display)
        {
            Display = display;
            Review = display.Review;
        }

        public ReviewDisplay Display { get; }
        public Review Review { get; }
        public string Title => Display.ContentTitle;
        public string Subtitle => Display.ContentSubtitle;
        public int Rating => Review.Rating;
        public string Stars => new string('★', Math.Clamp(Review.Rating, 0, 5)) + new string('☆', Math.Max(0, 5 - Math.Clamp(Review.Rating, 0, 5)));
        public string Text => Review.Text;
    }

    [RelayCommand]
    private async Task LoadMyReviewsAsync()
    {
        MyReviews.Clear();
        var list = await _reviews.GetDisplayAsync();
        foreach (var display in list) MyReviews.Add(new MyReviewItem(display));
    }

    [RelayCommand]
    private Task EditMyReviewCommand(MyReviewItem? item)
    {
        if (item is null) return Task.CompletedTask;
        if (item.Review.ContentType == ContentType.Book) return _navigation.OpenBookAsync(item.Review.ContentId);
        return _navigation.OpenMovieAsync(item.Review.ContentId);
    }

    [RelayCommand]
    private async Task DeleteMyReviewCommand(MyReviewItem? item)
    {
        if (item is null) return;
        if (!await _dialogs.ConfirmAsync(LocalizationService.Instance.T("reviews.deleteConfirm"),
                string.Format(LocalizationService.Instance.T("reviews.deleteConfirmBody"), item.Title),
                LocalizationService.Instance.T("common.delete"), danger: true)) return;
        var deleted = await _reviews.DeleteForContentAsync(item.Review.ContentType, item.Review.ContentId);
        if (deleted)
        {
            await LoadMyReviewsAsync();
            _toast.Show(LocalizationService.Instance.T("reviews.deleted"), ToastKind.Success);
        }
        else
        {
            _toast.Show(LocalizationService.Instance.T("reviews.deleteFailed"), ToastKind.Error);
        }
    }

    private static string FormatSize(long bytes) => bytes switch
    {
        <= 0 => "0 KB",
        < 1024 * 1024 => $"{Math.Max(1, bytes / 1024)} KB",
        _ => $"{bytes / 1024.0 / 1024.0:0.0} MB"
    };
}
