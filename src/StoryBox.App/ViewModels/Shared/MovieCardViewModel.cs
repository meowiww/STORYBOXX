using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StoryBox.Localization;
using StoryBox.Models;
using StoryBox.Repositories;
using StoryBox.Services;

namespace StoryBox.ViewModels.Shared;

public partial class MovieCardViewModel : ObservableObject
{
    private readonly INavigationService _navigation;
    private readonly ILibraryRepository _library;
    private readonly IToastService _toast;
    private readonly WatchingProgress? _progress;

    public MovieCardViewModel(
        Movie movie,
        INavigationService navigation,
        ILibraryRepository library,
        IToastService toast,
        IImageService images,
        HashSet<int> libraryIds,
        HashSet<int> favoriteIds,
        string? status = null,
        WatchingProgress? progress = null)
    {
        Movie = movie;
        _navigation = navigation;
        _library = library;
        _toast = toast;
        _progress = progress;
        PosterImage = images.Load(movie.PosterPath);
        IsInLibrary = libraryIds.Contains(movie.Id);
        IsFavorite = favoriteIds.Contains(movie.Id);
        Status = status;

        if (progress is not null && progress.PositionSeconds > 0)
        {
            ProgressPercent = Math.Clamp(progress.ProgressPercent, 0, 100);
            string position = TimeSpan.FromSeconds(progress.PositionSeconds).ToString(@"hh\:mm\:ss");
            ProgressLine = LocalizationService.Format(
                LocalizationService.Instance.T("library.watchedAmount"),
                position,
                progress.ProgressPercent.ToString("0"));
            HasProgress = true;
        }
    }

    public Movie Movie { get; }
    public int Id => Movie.Id;
    public string Title => Movie.Title;
    public string Director => Movie.Director;
    public string MetaLine => $"{Movie.YearText} · {GenreText.For(Movie.Genre)}";
    public string GenreLine => GenreText.Line(Movie.GenreList);
    public string TypeLabel => LocalizationService.Instance.T(IsSeries ? "card.series" : "card.film");
    public string RatingText => Movie.Rating > 0 ? $"{Movie.Rating:0.0}" : "—";
    public string RuntimeText => Movie.RuntimeText;
    public Bitmap? PosterImage { get; }
    public bool HasPoster => PosterImage is not null;
    public bool IsSeries => Movie.IsSeries;

    /// <summary>Small credit line printed inside the poster, e.g. “FRITZ LANG · 1927”.</summary>
    public string CoverMeta
    {
        get
        {
            string credit = (IsSeries ? Movie.Network ?? Movie.Director : Movie.Director)?.Trim() ?? string.Empty;
            string year = Movie.ReleaseDate?.Year.ToString() ?? string.Empty;
            return string.IsNullOrEmpty(credit)
                ? year.ToUpperInvariant()
                : $"{credit.ToUpperInvariant()} · {year}".TrimEnd(' ', '·');
        }
    }

    public string? Status { get; }
    public bool HasStatus => !string.IsNullOrWhiteSpace(Status);
    public string StatusLabel => LibraryStatuses.Label(Status).ToUpperInvariant();
    public bool StatusIsFinished =>
        string.Equals(Status, LibraryStatuses.Watched, StringComparison.OrdinalIgnoreCase);

    [ObservableProperty] private bool _isInLibrary;
    [ObservableProperty] private bool _isFavorite;
    [ObservableProperty] private bool _hasProgress;
    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private string _progressLine = string.Empty;

    public bool CanContinue => _progress is not null;
    public bool CanAddToLibrary => !IsInLibrary;
    public string RatingBadge => $"★ {RatingText}";
    public string ContinueLabel => LocalizationService.Instance.T("history.continueWatching");
    public string FavoriteTooltip => IsFavorite
        ? LocalizationService.Instance.T("common.favoriteRemove")
        : LocalizationService.Instance.T("common.favoriteAdd");
    public string LibraryTooltip => IsInLibrary
        ? LocalizationService.Instance.T("common.alreadyInLibrary")
        : LocalizationService.Instance.T("common.addToLibrary");

    partial void OnIsFavoriteChanged(bool value) => OnPropertyChanged(nameof(FavoriteTooltip));
    partial void OnIsInLibraryChanged(bool value)
    {
        OnPropertyChanged(nameof(CanAddToLibrary));
        OnPropertyChanged(nameof(LibraryTooltip));
    }

    [RelayCommand]
    private Task OpenAsync() => _navigation.OpenMovieAsync(Movie.Id);

    [RelayCommand]
    private Task ContinueAsync()
    {
        if (_progress is null) return _navigation.OpenMovieAsync(Movie.Id);
        return _navigation.OpenPlayerAsync(Movie.Id, _progress.PositionSeconds);
    }

    [RelayCommand]
    private async Task ToggleFavoriteAsync()
    {
        try
        {
            IsFavorite = await _library.ToggleFavoriteAsync(ContentType.Movie, Movie.Id);
            _toast.Show(IsFavorite
                    ? LocalizationService.Instance.T("toast.favAdded")
                    : LocalizationService.Instance.T("toast.favRemoved"),
                IsFavorite ? ToastKind.Success : ToastKind.Info);
        }
        catch (Exception)
        {
            _toast.Show(LocalizationService.Instance.T("toast.favFailed"), ToastKind.Error);
        }
    }

    [RelayCommand]
    private async Task AddToLibraryAsync()
    {
        try
        {
            if (IsInLibrary)
            {
                _toast.Show(LocalizationService.Instance.T("toast.alreadyLibrary"), ToastKind.Info);
                return;
            }
            var (_, created) = await _library.AddAsync(ContentType.Movie, Movie.Id);
            IsInLibrary = true;
            _toast.Show(created
                    ? LocalizationService.Instance.T("toast.addedLibrary")
                    : LocalizationService.Instance.T("toast.alreadyLibrary"),
                ToastKind.Success);
        }
        catch (Exception)
        {
            _toast.Show(LocalizationService.Instance.T("toast.addFailed"), ToastKind.Error);
        }
    }
}
