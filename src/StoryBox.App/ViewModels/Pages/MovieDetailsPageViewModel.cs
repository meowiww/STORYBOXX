using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StoryBox.Data;
using StoryBox.Localization;
using StoryBox.Models;
using StoryBox.Repositories;
using StoryBox.Services;
using StoryBox.ViewModels.Shared;

namespace StoryBox.ViewModels.Pages;

public sealed partial class MovieDetailsPageViewModel : PageViewModel
{
    private readonly int _movieId;
    private readonly IMovieRepository _movies;
    private readonly ILibraryRepository _library;
    private readonly IProgressRepository _progress;
    private readonly IReviewRepository _reviews;
    private readonly IBookmarkRepository _bookmarks;
    private readonly IUserStateService _userState;
    private readonly ICardFactory _cards;
    private readonly INavigationService _navigation;
    private readonly IDialogService _dialogs;
    private readonly IImageService _images;
    private readonly IToastService _toast;
    private readonly AppPaths _paths;
    private bool _loading;

    public MovieDetailsPageViewModel(
        int movieId,
        IMovieRepository movies,
        ILibraryRepository library,
        IProgressRepository progress,
        IReviewRepository reviews,
        IBookmarkRepository bookmarks,
        IUserStateService userState,
        ICardFactory cards,
        INavigationService navigation,
        IDialogService dialogs,
        IImageService images,
        IToastService toast,
        AppPaths paths,
        IAppLogger logger) : base(logger)
    {
        _movieId = movieId;
        _movies = movies;
        _library = library;
        _progress = progress;
        _reviews = reviews;
        _bookmarks = bookmarks;
        _userState = userState;
        _cards = cards;
        _navigation = navigation;
        _dialogs = dialogs;
        _images = images;
        _toast = toast;
        _paths = paths;
    }

    public override string Title => Movie?.Title ?? LocalizationService.Instance.T("movieDetails.film");

    [ObservableProperty] private Movie? _movie;
    [ObservableProperty] private Bitmap? _posterImage;
    [ObservableProperty] private bool _hasPoster;
    [ObservableProperty] private bool _isInLibrary;
    [ObservableProperty] private bool _isFavorite;
    [ObservableProperty] private string _libraryStatus = LibraryStatuses.WantToWatch;
    [ObservableProperty] private StatusOption? _selectedStatusOption;
    [ObservableProperty] private string _statusMessage = string.Empty;
    [ObservableProperty] private bool _hasProgress;
    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private string _progressLine = string.Empty;
    [ObservableProperty] private double _resumeSeconds;
    [ObservableProperty] private int _reviewRating;
    [ObservableProperty] private string _reviewText = string.Empty;
    [ObservableProperty] private bool _hasReview;
    [ObservableProperty] private string _reviewStars = "☆☆☆☆☆";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _demoLabel = string.Empty;
    [ObservableProperty] private string _licensingNote = string.Empty;
    [ObservableProperty] private string _bookmarksCountText = LocalizationService.Instance.T("bookDetails.noBookmarksYet");
    [ObservableProperty] private bool _hasVideo;
    [ObservableProperty] private bool _videoFileMissing;
    [ObservableProperty] private bool _isSeriesContent;
    [ObservableProperty] private Movie? _selectedEpisode;

    public ObservableCollection<BookmarkItemViewModel> Bookmarks { get; } = [];
    public ObservableCollection<MovieCardViewModel> Related { get; } = [];
    public ObservableCollection<Movie> Episodes { get; } = [];
    public ObservableCollection<int> Seasons { get; } = [];
    public ObservableCollection<Movie> SeasonEpisodes { get; } = [];
    public ObservableCollection<StatusOption> StatusOptions { get; } = [];

    [ObservableProperty] private int? _selectedSeasonNumber;

    public bool HasBookmarks => Bookmarks.Count > 0;
    public bool HasRelated => Related.Count > 0;
    public bool HasDescription => !string.IsNullOrWhiteSpace(Movie?.Description);
    public bool HasSource => !string.IsNullOrWhiteSpace(Movie?.SourceUrl);
    public bool HasEpisodes => IsSeriesContent && Episodes.Count > 0;
    public bool HasNoEpisodes => IsSeriesContent && Episodes.Count == 0;
    public bool HasSeasons => Seasons.Count > 0;
    public bool HasSeasonEpisodes => SeasonEpisodes.Count > 0;
    public string SeasonHeader => SelectedSeasonNumber is { } sn
        ? string.Format(LocalizationService.Instance.T("movieDetails.season"), sn)
        : LocalizationService.Instance.T("movieDetails.seasons");
    public string HeaderKind => IsSeriesContent
        ? LocalizationService.Instance.T("movieDetails.series")
        : LocalizationService.Instance.T("movieDetails.film");
    public string DirectorLine => Movie is null || string.IsNullOrWhiteSpace(Movie.Director)
        ? string.Empty
        : string.Format(LocalizationService.Instance.T("movieDetails.directedBy"), Movie.Director);
    public bool HasDirectorLine => !string.IsNullOrEmpty(DirectorLine);
    public string GenreLine => Movie is null ? string.Empty : string.Join(" · ", Movie.GenreList.DefaultIfEmpty(Movie.Genre));
    public string YearLine => Movie?.YearText ?? string.Empty;
    public string RuntimeLine => Movie?.RuntimeText ?? string.Empty;
    public string RatingLine => Movie is null || Movie.Rating <= 0
        ? LocalizationService.Instance.T("movieDetails.noRating")
        : string.Format(LocalizationService.Instance.T("movieDetails.rating"), Movie.Rating.ToString("0.0"));
    public string CastLine => Movie is null || Movie.CastList.Count == 0
        ? LocalizationService.Instance.T("movieDetails.castNotListed")
        : string.Join(" · ", Movie.CastList);
    public string EndedDateLine => Movie?.HasEndedDate == true
        ? string.Format(LocalizationService.Instance.T("movieDetails.endedDate"), Movie.EndedDateText)
        : string.Empty;
    public bool HasEndedDateLine => Movie?.HasEndedDate == true;
    public string StatusLine => Movie?.SeriesStatus is { } s && !string.IsNullOrWhiteSpace(s)
        ? string.Format(LocalizationService.Instance.T("movieDetails.seriesStatus"), s)
        : string.Empty;
    public bool HasStatusLine => !string.IsNullOrEmpty(StatusLine);
    public string LanguageLine => Movie?.Language is { } l && !string.IsNullOrWhiteSpace(l)
        ? string.Format(LocalizationService.Instance.T("movieDetails.language"), l)
        : string.Empty;
    public bool HasLanguageLine => !string.IsNullOrEmpty(LanguageLine);
    public string OfficialSiteLine => Movie?.OfficialSite is { } os && !string.IsNullOrWhiteSpace(os)
        ? os
        : string.Empty;
    public bool HasOfficialSiteLine => !string.IsNullOrEmpty(OfficialSiteLine);
    public string SeasonCountText => Movie is null || !IsSeriesContent
        ? string.Empty
        : string.Format(LocalizationService.Instance.T("movieDetails.seasonCount"), Seasons.Count);
    public bool HasSeasonCountText => IsSeriesContent && Seasons.Count > 0;
    public string PlayLabel => HasVideo
        ? (IsSeriesContent ? LocalizationService.Instance.T("movieDetails.playEpisode") : LocalizationService.Instance.T("movieDetails.playFilm"))
        : VideoFileMissing
            ? LocalizationService.Instance.T("movieDetails.videoFileMissing")
            : LocalizationService.Instance.T("movieDetails.noVideoAttached");
    public string VideoNote => HasVideo
        ? LocalizationService.Instance.T("movieDetails.localVideo")
        : LocalizationService.Instance.T("movieDetails.noLocalVideo");

    private static string BookmarkCountText(int count) => count switch
    {
        0 => LocalizationService.Instance.T("bookDetails.noBookmarksYet"),
        1 => LocalizationService.Instance.T("bookDetails.bookmarkOne"),
        _ => string.Format(LocalizationService.Instance.T("bookDetails.bookmarkMany"), count)
    };

    partial void OnMovieChanged(Movie? value)
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(DirectorLine));
        OnPropertyChanged(nameof(HasDirectorLine));
        OnPropertyChanged(nameof(GenreLine));
        OnPropertyChanged(nameof(YearLine));
        OnPropertyChanged(nameof(RuntimeLine));
        OnPropertyChanged(nameof(RatingLine));
        OnPropertyChanged(nameof(CastLine));
        OnPropertyChanged(nameof(HasDescription));
        OnPropertyChanged(nameof(HasSource));
        OnPropertyChanged(nameof(VideoNote));
        OnPropertyChanged(nameof(PlayLabel));
        OnPropertyChanged(nameof(HeaderKind));
    }

    partial void OnPosterImageChanged(Bitmap? value) => HasPoster = value is not null;
    partial void OnHasVideoChanged(bool value) => OnPropertyChanged(nameof(PlayLabel));
    partial void OnVideoFileMissingChanged(bool value) => OnPropertyChanged(nameof(PlayLabel));
    partial void OnIsSeriesContentChanged(bool value)
    {
        OnPropertyChanged(nameof(HeaderKind));
        OnPropertyChanged(nameof(PlayLabel));
        OnPropertyChanged(nameof(HasEpisodes));
        OnPropertyChanged(nameof(HasNoEpisodes));
    }

    partial void OnSelectedSeasonNumberChanged(int? value)
    {
        UpdateSeasonEpisodes();
        OnPropertyChanged(nameof(SeasonHeader));
        OnPropertyChanged(nameof(HasSeasonEpisodes));
    }

    protected override void OnLocaleChanged()
    {
        OnPropertyChanged(nameof(DirectorLine));
        OnPropertyChanged(nameof(HasDirectorLine));
        OnPropertyChanged(nameof(RatingLine));
        OnPropertyChanged(nameof(CastLine));
        OnPropertyChanged(nameof(PlayLabel));
        OnPropertyChanged(nameof(VideoNote));
        OnPropertyChanged(nameof(HeaderKind));
        OnPropertyChanged(nameof(DemoLabel));
        OnPropertyChanged(nameof(LicensingNote));
        _ = LoadAsync();
    }

    partial void OnReviewRatingChanged(int value) =>
        ReviewStars = new string('★', Math.Clamp(value, 0, 5)) + new string('☆', 5 - Math.Clamp(value, 0, 5));

    partial void OnLibraryStatusChanged(string value)
    {
        if (_loading || !IsInLibrary) return;
        _ = SaveStatusAsync(value);
    }

    partial void OnSelectedStatusOptionChanged(StatusOption? value)
    {
        if (value is null) return;
        LibraryStatus = value.Value;
    }

    public override async Task OnNavigatedToAsync() => await LoadAsync();

    private async Task LoadAsync()
    {
        IsBusy = true;
        ClearError();
        try
        {
            var movie = await _movies.GetByIdAsync(_movieId);
            if (movie is null)
            {
                ErrorMessage = LocalizationService.Instance.T("movieDetails.notFound");
                return;
            }

            Movie = movie;
            IsSeriesContent = movie.IsSeries;
            PosterImage = _images.Load(movie.PosterPath);
            _loading = true;
            var state = await _userState.LoadLibrarySnapshotAsync();
            IsInLibrary = state.MovieLibraryIds.Contains(movie.Id);
            IsFavorite = state.MovieFavoriteIds.Contains(movie.Id);
            var item = IsInLibrary ? await _library.GetAsync(ContentType.Movie, movie.Id) : null;
            LibraryStatus = item?.Status ?? LibraryStatuses.WantToWatch;
            RefreshStatusOptions(LibraryStatus);
            SelectedStatusOption = StatusOptions.FirstOrDefault(o => o.Value == LibraryStatus);
            _loading = false;

            if (movie.IsSeries)
            {
                var episodes = await _movies.GetSeriesEpisodesAsync(movie.Id, new MovieFilter { Sort = MovieSort.Popularity });
                Episodes.Clear();
                Seasons.Clear();
                SeasonEpisodes.Clear();
                foreach (var episode in episodes) Episodes.Add(episode);
                foreach (var season in episodes
                    .Where(e => e.SeasonNumber is { } s && s > 0)
                    .Select(e => e.SeasonNumber!.Value)
                    .Distinct()
                    .OrderBy(s => s))
                {
                    Seasons.Add(season);
                }
                SelectedSeasonNumber = Seasons.Count > 0 ? Seasons[0] : null;
            }
            else
            {
                Episodes.Clear();
                Seasons.Clear();
                SeasonEpisodes.Clear();
                SelectedSeasonNumber = null;
            }

            DemoLabel = movie.IsDemo
                ? LocalizationService.Instance.T("movieDetails.demo")
                : LocalizationService.Instance.T("movieDetails.tmdbEntry");
            LicensingNote = movie.ExternalId == "storybox-demo:big-buck-bunny-2008"
                ? LocalizationService.Instance.T("movieDetails.licensingBbb")
                : movie.IsDemo && movie.HasVideo
                    ? LocalizationService.Instance.T("movieDetails.licensingBundled")
                    : movie.IsDemo
                        ? LocalizationService.Instance.T("movieDetails.licensingDemo")
                        : LocalizationService.Instance.T("movieDetails.licensingTmdb");

            bool hasAttached = !string.IsNullOrWhiteSpace(movie.VideoPath);
            HasVideo = hasAttached && _paths.ResolveReadableFile(movie.VideoPath) is not null;
            VideoFileMissing = hasAttached && !HasVideo;
            var progress = await _progress.GetWatchingAsync(movie.Id);
            if (progress is not null && progress.PositionSeconds > 0 && progress.ProgressPercent < 99)
            {
                HasProgress = true;
                ResumeSeconds = progress.PositionSeconds;
                ProgressPercent = Math.Clamp(progress.ProgressPercent, 0, 100);
                ProgressLine = string.Format(LocalizationService.Instance.T("history.watchedAmount"),
                    TimeSpan.FromSeconds(progress.PositionSeconds).ToString(@"hh\:mm\:ss"),
                    progress.ProgressPercent.ToString("0"));
            }
            else
            {
                HasProgress = false;
                ResumeSeconds = 0;
            }

            var review = await _reviews.GetForContentAsync(ContentType.Movie, movie.Id);
            HasReview = review is not null;
            ReviewRating = review?.Rating ?? 0;
            ReviewText = review?.Text ?? string.Empty;

            Bookmarks.Clear();
            foreach (var bookmark in await _bookmarks.GetForContentAsync(ContentType.Movie, movie.Id))
                Bookmarks.Add(new BookmarkItemViewModel(bookmark, movie.Title));
            BookmarksCountText = BookmarkCountText(Bookmarks.Count);
            OnPropertyChanged(nameof(HasBookmarks));

            Related.Clear();
            var related = await _movies.GetRecommendationsAsync(movie.GenreList, [movie.Id], 6);
            foreach (var other in related) Related.Add(_cards.CreateMovie(other, state));
            OnPropertyChanged(nameof(HasRelated));
        }
        catch (Exception ex)
        {
            Logger.Log($"Movie details load failed: {ex}");
            ErrorMessage = LocalizationService.Instance.T("movieDetails.loadFailed");
        }
        finally
        {
            _loading = false;
            IsBusy = false;
        }
    }

    private void RefreshStatusOptions(string? currentStatus)
    {
        StatusOptions.Clear();
        foreach (var value in LibraryStatuses.ForDisplay(ContentType.Movie, currentStatus))
            StatusOptions.Add(new StatusOption(value));
    }

    private void UpdateSeasonEpisodes()
    {
        SeasonEpisodes.Clear();
        if (SelectedSeasonNumber is not { } sn) return;
        foreach (var ep in Episodes.Where(e => e.SeasonNumber == sn)
                     .OrderBy(e => e.EpisodeNumber ?? 0))
        {
            SeasonEpisodes.Add(ep);
        }
    }

    [RelayCommand]
    private async Task PlayEpisodeAsync(Movie? episode)
    {
        if (episode is null) return;
        bool hasVideo = !string.IsNullOrWhiteSpace(episode.VideoPath) && _paths.ResolveReadableFile(episode.VideoPath) is not null;
        if (!hasVideo)
        {
            _toast.Show(LocalizationService.Instance.T(string.IsNullOrWhiteSpace(episode.VideoPath)
                ? "movieDetails.noVideoAttached"
                : "movieDetails.missingVideo"), ToastKind.Info);
            return;
        }
        await _navigation.OpenPlayerAsync(episode.Id, null);
    }

    [RelayCommand]
    private Task BackAsync() => _navigation.GoBackAsync();

    [RelayCommand]
    private async Task PlayAsync()
    {
        if (Movie is null) return;
        var target = Movie;
        if (Movie.IsSeries)
        {
            target = SelectedEpisode ?? (Episodes.Count == 1 ? Movie : null);
            if (target is null)
            {
                _toast.Show(LocalizationService.Instance.T("movieDetails.selectEpisode"), ToastKind.Info);
                return;
            }
        }
        if (target is null) return;

        bool hasAttached = !string.IsNullOrWhiteSpace(target.VideoPath);
        bool hasVideo = hasAttached && _paths.ResolveReadableFile(target.VideoPath) is not null;
        if (!hasVideo)
        {
            _toast.Show(LocalizationService.Instance.T(hasAttached
                ? "movieDetails.missingVideo"
                : "movieDetails.noVideoAttached"), ToastKind.Info);
            return;
        }

        var progress = await _progress.GetWatchingAsync(target.Id);
        double resumeSeconds = progress is not null && progress.PositionSeconds > 0 && progress.ProgressPercent < 99
            ? progress.PositionSeconds
            : 0;
        await _navigation.OpenPlayerAsync(target.Id, resumeSeconds > 0 ? resumeSeconds : null);
    }

    [RelayCommand]
    private async Task AttachVideoAsync(Movie movie)
    {
        if (movie is null) return;
        string? path = await _dialogs.PickVideoAsync();
        if (string.IsNullOrWhiteSpace(path)) return;

        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length == 0)
            {
                _toast.Show(LocalizationService.Instance.T("movieDetails.missingVideo"), ToastKind.Error);
                return;
            }
            if (info.Length > 30L * 1024 * 1024 * 1024)
            {
                _toast.Show(LocalizationService.Instance.T("movieDetails.tooLarge"), ToastKind.Error);
                return;
            }

            string extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension is not (".mp4" or ".mkv" or ".webm" or ".avi" or ".mov" or ".m4v" or ".ogv" or ".wmv" or ".flv"))
            {
                _toast.Show(LocalizationService.Instance.T("movieDetails.unsupportedFormat"), ToastKind.Error);
                return;
            }

            movie.VideoPath = Path.GetFullPath(path);
            movie.VideoNote = LocalizationService.Instance.T("movieDetails.localVideo");
            await _movies.UpdateAsync(movie);
            HasVideo = true;
            OnPropertyChanged(nameof(VideoNote));
            _toast.Show(LocalizationService.Instance.T("movieDetails.videoAttached"), ToastKind.Success);
        }
        catch (Exception ex)
        {
            Logger.Log($"Video attach failed: {ex}");
            _toast.Show(LocalizationService.Instance.T("movieDetails.videoAttachFailed"), ToastKind.Error);
        }
    }

    [RelayCommand]
    private async Task ToggleFavoriteAsync()
    {
        if (Movie is null) return;
        try
        {
            IsFavorite = await _library.ToggleFavoriteAsync(ContentType.Movie, Movie.Id);
            _toast.Show(IsFavorite
                    ? LocalizationService.Instance.T("toast.favAdded")
                    : LocalizationService.Instance.T("toast.favRemoved"),
                IsFavorite ? ToastKind.Success : ToastKind.Info);
        }
        catch (Exception ex)
        {
            Logger.Log($"Movie favourite toggle failed: {ex}");
            _toast.Show(LocalizationService.Instance.T("toast.favFailed"), ToastKind.Error);
        }
    }

    [RelayCommand]
    private async Task AddToLibraryAsync()
    {
        if (Movie is null || IsInLibrary) return;
        try
        {
            var (item, created) = await _library.AddAsync(ContentType.Movie, Movie.Id);
            _loading = true;
            IsInLibrary = true;
            LibraryStatus = item.Status;
            SelectedStatusOption = StatusOptions.FirstOrDefault(o => o.Value == LibraryStatus);
            _loading = false;
            _toast.Show(created
                    ? LocalizationService.Instance.T("movieDetails.addedLibrary")
                    : LocalizationService.Instance.T("movieDetails.alreadyLibrary"),
                created ? ToastKind.Success : ToastKind.Info);
        }
        catch (Exception ex)
        {
            Logger.Log($"Movie add to library failed: {ex}");
            _toast.Show(LocalizationService.Instance.T("movieDetails.addFailed"), ToastKind.Error);
        }
    }

    private async Task SaveStatusAsync(string status)
    {
        if (Movie is null || !LibraryStatuses.IsValid(ContentType.Movie, status)) return;
        try
        {
            var item = await _library.GetAsync(ContentType.Movie, Movie.Id);
            if (item is null) return;
            await _library.SetStatusAsync(item.Id, status);
            StatusMessage = string.Format(LocalizationService.Instance.T("movieDetails.statusUpdated"),
                LibraryStatuses.Label(status));
        }
        catch (Exception ex)
        {
            Logger.Log($"Movie status update failed: {ex}");
            StatusMessage = LocalizationService.Instance.T("movieDetails.statusFailed");
        }
    }

    [RelayCommand]
    private void SetRating(string value)
    {
        if (int.TryParse(value, out int rating)) ReviewRating = Math.Clamp(rating, 1, 5);
    }

    [RelayCommand]
    private async Task SaveReviewAsync()
    {
        if (Movie is null) return;
        if (ReviewRating is < 1 or > 5)
        {
            _toast.Show(LocalizationService.Instance.T("movieDetails.ratingRequired"), ToastKind.Info);
            return;
        }
        if (ReviewText.Length > 2000)
        {
            _toast.Show(LocalizationService.Instance.T("movieDetails.reviewTooLong"), ToastKind.Info);
            return;
        }

        try
        {
            var (review, created) = await _reviews.UpsertAsync(ContentType.Movie, Movie.Id, ReviewRating, ReviewText);
            ReviewRating = review.Rating;
            ReviewText = review.Text;
            HasReview = true;
            _toast.Show(LocalizationService.Instance.T(created
                ? "movieDetails.reviewSaved"
                : "movieDetails.reviewUpdated"), ToastKind.Success);
        }
        catch (Exception ex)
        {
            Logger.Log($"Movie review save failed: {ex}");
            _toast.Show(LocalizationService.Instance.T("movieDetails.reviewSaveFailed"), ToastKind.Error);
        }
    }

    [RelayCommand]
    private async Task DeleteReviewAsync()
    {
        if (Movie is null || !HasReview) return;
        if (!await _dialogs.ConfirmAsync(
                LocalizationService.Instance.T("movieDetails.deleteReviewTitle"),
                LocalizationService.Instance.T("movieDetails.deleteReviewConfirm"),
                LocalizationService.Instance.T("movieDetails.deleteReviewButton"), danger: true)) return;
        try
        {
            await _reviews.DeleteForContentAsync(ContentType.Movie, Movie.Id);
            HasReview = false;
            ReviewRating = 0;
            ReviewText = string.Empty;
            _toast.Show(LocalizationService.Instance.T("movieDetails.reviewRemoved"), ToastKind.Info);
        }
        catch (Exception ex)
        {
            Logger.Log($"Movie review delete failed: {ex}");
            _toast.Show(LocalizationService.Instance.T("movieDetails.reviewRemoveFailed"), ToastKind.Error);
        }
    }

    [RelayCommand]
    private async Task AddBookmarkAsync()
    {
        if (Movie is null) return;
        double position = HasProgress ? ResumeSeconds : 0;
        try
        {
            var bookmark = await _bookmarks.CreateAsync(ContentType.Movie, Movie.Id, position,
                position > 0
                    ? TimeSpan.FromSeconds(position).ToString(@"hh\:mm\:ss")
                    : LocalizationService.Instance.T("movieDetails.bookmarkStart"));
            Bookmarks.Insert(0, new BookmarkItemViewModel(bookmark, Movie.Title));
            BookmarksCountText = BookmarkCountText(Bookmarks.Count);
            OnPropertyChanged(nameof(HasBookmarks));
            _toast.Show(LocalizationService.Instance.T("movieDetails.bookmarkAdded"), ToastKind.Success);
        }
        catch (Exception ex)
        {
            Logger.Log($"Movie bookmark add failed: {ex}");
            _toast.Show(LocalizationService.Instance.T("movieDetails.bookmarkSaveFailed"), ToastKind.Error);
        }
    }

    [RelayCommand]
    private async Task OpenBookmarkAsync(BookmarkItemViewModel? item)
    {
        if (item is null || Movie is null) return;
        if (!HasVideo)
        {
            _toast.Show(LocalizationService.Instance.T(VideoFileMissing ? "movieDetails.missingVideo" : "movieDetails.attachBeforePlay"), ToastKind.Info);
            return;
        }
        await _navigation.OpenPlayerAsync(Movie.Id, item.Bookmark.Position);
    }

    [RelayCommand]
    private async Task DeleteBookmarkAsync(BookmarkItemViewModel? item)
    {
        if (item is null) return;
        try
        {
            await _bookmarks.DeleteAsync(item.Bookmark.Id);
            Bookmarks.Remove(item);
            BookmarksCountText = BookmarkCountText(Bookmarks.Count);
            OnPropertyChanged(nameof(HasBookmarks));
        }
        catch (Exception ex)
        {
            Logger.Log($"Movie bookmark delete failed: {ex}");
        }
    }

    [RelayCommand]
    private void OpenSource()
    {
        string? url = Movie?.SourceUrl;
        if (string.IsNullOrWhiteSpace(url)) return;
        try
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            {
                _toast.Show("The source link is not valid.", ToastKind.Error);
                return;
            }
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Logger.Log($"Movie source open failed: {ex.Message}");
            _toast.Show("The source page could not be opened.", ToastKind.Error);
        }
    }

    [RelayCommand]
    private void OpenOfficialSite()
    {
        string? url = Movie?.OfficialSite;
        if (string.IsNullOrWhiteSpace(url)) return;
        try
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            {
                _toast.Show("The official site link is not valid.", ToastKind.Error);
                return;
            }
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Logger.Log($"Movie official site open failed: {ex.Message}");
            _toast.Show("The official site could not be opened.", ToastKind.Error);
        }
    }
}
