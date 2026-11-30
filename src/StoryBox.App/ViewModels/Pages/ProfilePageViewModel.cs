using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StoryBox.Data;
using StoryBox.Localization;
using StoryBox.Models;
using StoryBox.Repositories;
using StoryBox.Services;

namespace StoryBox.ViewModels.Pages;

public sealed partial class ProfilePageViewModel : PageViewModel
{
    private readonly IProfileService _profileService;
    private readonly IProfileRepository _profileRepo;
    private readonly ILibraryRepository _library;
    private readonly IProgressRepository _progress;
    private readonly IImageService _images;
    private readonly INavigationService _navigation;
    private readonly IDialogService _dialogs;
    private readonly IAuthService _auth;
    private readonly IToastService _toast;

    public ProfilePageViewModel(
        IProfileService profileService,
        IProfileRepository profileRepo,
        ILibraryRepository library,
        IProgressRepository progress,
        IImageService images,
        INavigationService navigation,
        IDialogService dialogs,
        IAuthService auth,
        IToastService toast,
        IAppLogger logger) : base(logger)
    {
        _profileService = profileService;
        _profileRepo = profileRepo;
        _library = library;
        _progress = progress;
        _images = images;
        _navigation = navigation;
        _dialogs = dialogs;
        _auth = auth;
        _toast = toast;
    }

    public override string Title => "Profile";

    public ObservableCollection<string> FavoriteGenres { get; } = [];
    public ObservableCollection<HistoryRowViewModel> Activity { get; } = [];

    [ObservableProperty] private UserProfile? _profile;
    [ObservableProperty] private ProfileStatistics? _statistics;
    [ObservableProperty] private Bitmap? _avatar;
    [ObservableProperty] private bool _hasAvatar;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _hasFavoriteGenres;
    [ObservableProperty] private bool _hasActivity;
    [ObservableProperty] private bool _noActivity;
    [ObservableProperty] private bool _noFavoriteGenres;
    [ObservableProperty] private string _memberSince = string.Empty;
    [ObservableProperty] private int _favoriteCount;
    [ObservableProperty] private string _initial = "R";
    [ObservableProperty] private bool _isSignedIn;
    [ObservableProperty] private string _accountEmail = string.Empty;
    [ObservableProperty] private string _accountCreated = string.Empty;

    partial void OnAvatarChanged(Bitmap? value) => HasAvatar = value is not null;

    partial void OnProfileChanged(UserProfile? value)
    {
        if (value is null) return;
        Initial = value.Name.Length > 0 ? value.Name[..1].ToUpperInvariant() : "R";
        MemberSince = $"Member since {value.CreatedAt.ToLocalTime():MMMM yyyy}";
    }

    public override async Task OnNavigatedToAsync() => await LoadAsync();

    private async Task LoadAsync()
    {
        IsBusy = true;
        ClearError();
        try
        {
            var account = _auth.CurrentAccount;
            IsSignedIn = account is not null;
            if (account is not null)
            {
                AccountEmail = account.Email;
                AccountCreated = $"Member since {account.CreatedAt.ToLocalTime():d MMMM yyyy}";
            }

            var profile = await _profileService.LoadAsync();
            Profile = profile;
            Avatar = _images.Load(profile.AvatarPath);

            Statistics = await _profileRepo.GetStatisticsAsync();
            FavoriteCount = await _library.CountFavoritesAsync();

            FavoriteGenres.Clear();
            foreach (string genre in Statistics.FavoriteGenres) FavoriteGenres.Add(genre);
            HasFavoriteGenres = FavoriteGenres.Count > 0;
            NoFavoriteGenres = FavoriteGenres.Count == 0;

            Activity.Clear();
            var reading = await _progress.GetReadingHistoryAsync(null);
            var watching = await _progress.GetWatchingHistoryAsync(null);
            foreach (var display in reading) Activity.Add(new HistoryRowViewModel(display.Book, display.History, _images.Load(display.Book.CoverPath)));
            foreach (var display in watching)
                if (!display.Movie.IsSeries && display.Movie.SeriesId is null)
                    Activity.Add(new HistoryRowViewModel(display.Movie, display.History, _images.Load(display.Movie.PosterPath)));
            HasActivity = Activity.Count > 0;
            NoActivity = Activity.Count == 0;
        }
        catch (Exception ex)
        {
            Logger.Log($"Profile load failed: {ex}");
            ErrorMessage = "Your profile could not be loaded. Reopen this section to try again.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task EditNameAsync()
    {
        if (Profile is null) return;
        string? name = await _dialogs.PromptAsync("Edit profile name",
            "Choose the name STORYBOX greets you with. Up to 60 characters.",
            initial: Profile.Name, watermark: "Your name", maxLength: 60);
        if (string.IsNullOrWhiteSpace(name)) return;

        try
        {
            await _profileService.UpdateNameAsync(name);
            Profile.Name = name.Trim();
            OnPropertyChanged(nameof(Profile));
            Initial = Profile.Name[..1].ToUpperInvariant();
            _toast.Show(LocalizationService.Instance.T("profile.nameUpdated"), ToastKind.Success);
        }
        catch (ArgumentException ex)
        {
            _toast.Show(ex.Message, ToastKind.Info);
        }
        catch (Exception ex)
        {
            Logger.Log($"Profile name update failed: {ex}");
            _toast.Show(LocalizationService.Instance.T("profile.nameFailed"), ToastKind.Error);
        }
    }

    [RelayCommand]
    private async Task ChangeAvatarAsync()
    {
        string? path = await _dialogs.PickImageAsync();
        if (string.IsNullOrWhiteSpace(path)) return;

        IsBusy = true;
        try
        {
            string? stored = await _profileService.SaveAvatarAsync(path);
            if (stored is null)
            {
                _toast.Show("Choose a PNG, JPG, WebP or BMP image smaller than 8 MB.", ToastKind.Error);
                return;
            }
            _images.ClearCache();
            Avatar = _images.Load(stored);
            _toast.Show(LocalizationService.Instance.T("profile.avatarUpdated"), ToastKind.Success);
        }
        catch (Exception ex)
        {
            Logger.Log($"Avatar update failed: {ex}");
            _toast.Show(LocalizationService.Instance.T("profile.avatarFailed"), ToastKind.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RemoveAvatarAsync()
    {
        if (!HasAvatar) return;
        if (!await _dialogs.ConfirmAsync("Remove picture", "Remove your profile picture?", "Remove", danger: true)) return;
        try
        {
            await _profileService.RemoveAvatarAsync();
            Avatar = null;
            _toast.Show(LocalizationService.Instance.T("profile.avatarRemoved"), ToastKind.Info);
        }
        catch (Exception ex)
        {
            Logger.Log($"Avatar removal failed: {ex}");
            _toast.Show(LocalizationService.Instance.T("profile.avatarRemoveFailed"), ToastKind.Error);
        }
    }

    [RelayCommand]
    private async Task SignOutAsync()
    {
        if (!await _dialogs.ConfirmAsync("Sign out", "Sign out of this local account? Your data stays on this computer.", "Sign out"))
            return;
        try
        {
            await _auth.LogoutAsync();
            _toast.Show(LocalizationService.Instance.T("profile.signedOut"), ToastKind.Info);
        }
        catch (Exception ex)
        {
            Logger.Log($"Sign out failed: {ex}");
            _toast.Show(LocalizationService.Instance.T("profile.signOutFailed"), ToastKind.Error);
        }
    }

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync();

    [RelayCommand]
    private async Task ChangePasswordCommand()
    {
        if (await _dialogs.ChangePasswordAsync())
            _toast.Show("Password changed.", ToastKind.Success);
    }

    [RelayCommand]
    private Task OpenLibraryAsync() => _navigation.NavigateAsync(PageKey.Library);

    [RelayCommand]
    private Task OpenHistoryAsync() => _navigation.NavigateAsync(PageKey.History);

    [RelayCommand]
    private Task OpenBookmarksAsync() => _navigation.NavigateAsync(PageKey.Bookmarks);

    [RelayCommand]
    private Task OpenSettingsAsync() => _navigation.NavigateAsync(PageKey.Settings);
}
