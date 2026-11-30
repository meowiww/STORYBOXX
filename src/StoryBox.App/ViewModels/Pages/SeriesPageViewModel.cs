using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StoryBox.Data;
using StoryBox.Localization;
using StoryBox.Models;
using StoryBox.Repositories;
using StoryBox.Services;
using StoryBox.ViewModels.Shared;

namespace StoryBox.ViewModels.Pages;

public sealed partial class SeriesPageViewModel : PageViewModel, IContextSearchPage
{
    private readonly IMovieRepository _movies;
    private readonly IUserStateService _userState;
    private readonly ICardFactory _cards;
    private readonly INavigationService _navigation;
    private readonly ITvMazeService _tvmaze;
    private readonly IDialogService _dialogs;
    private readonly INetworkService _network;
    private readonly IToastService _toast;
    private readonly IImageService _images;
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(340) };
    private CancellationTokenSource? _loadCts;
    private bool _suppressReload;

    public SeriesPageViewModel(
        IMovieRepository movies,
        IUserStateService userState,
        ICardFactory cards,
        INavigationService navigation,
        ITvMazeService tvmaze,
        IDialogService dialogs,
        INetworkService network,
        IToastService toast,
        IImageService images,
        IAppLogger logger) : base(logger)
    {
        _movies = movies;
        _userState = userState;
        _cards = cards;
        _navigation = navigation;
        _tvmaze = tvmaze;
        _dialogs = dialogs;
        _network = network;
        _toast = toast;
        _images = images;

        foreach (string genre in GenreCatalog.Movies)
            Genres.Add(new GenreOptionViewModel(genre, ScheduleReload));

        Languages.Add(LocalizationService.Instance.T("movies.anyLanguage"));
        _selectedLanguage = LocalizationService.Instance.T("movies.anyLanguage");
        _debounce.Tick += async (_, _) =>
        {
            _debounce.Stop();
            await LoadAsync();
        };
    }

    public override string Title => LocalizationService.Instance.T("series.page");

    protected override void OnLocaleChanged()
    {
        SelectedLanguage = LocalizationService.Instance.T("movies.anyLanguage");
        SelectedRating = LocalizationService.Instance.T("movies.anyRating");
        Languages.Clear();
        Languages.Add(LocalizationService.Instance.T("movies.anyLanguage"));
        foreach (string genre in GenreCatalog.Movies)
            Genres.Add(new GenreOptionViewModel(genre, ScheduleReload));
    }

    public ObservableCollection<MovieCardViewModel> Cards { get; } = [];
    public ObservableCollection<GenreOptionViewModel> Genres { get; } = [];
    public ObservableCollection<string> Languages { get; } = [];
    public ObservableCollection<OnlineMovieItemViewModel> OnlineResults { get; } = [];
    public IReadOnlyList<string> SortOptions => MovieSort.All;
    public IReadOnlyList<string> RatingOptions { get; } = [LocalizationService.Instance.T("movies.anyRating"), "7.0+", "8.0+", "9.0+"];

    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private string _selectedSort = MovieSort.Popularity;
    [ObservableProperty] private string _selectedRating = LocalizationService.Instance.T("movies.anyRating");
    [ObservableProperty] private string _selectedLanguage = LocalizationService.Instance.T("movies.anyLanguage");
    [ObservableProperty] private string _yearFromText = string.Empty;
    [ObservableProperty] private string _yearToText = string.Empty;
    [ObservableProperty] private bool _isFilterOpen;
    [ObservableProperty] private bool _hasResults;
    [ObservableProperty] private string _resultText = string.Empty;
    [ObservableProperty] private string _activeFilterText = string.Empty;
    [ObservableProperty] private bool _isOffline;
    [ObservableProperty] private bool _isOnlinePanelOpen;
    [ObservableProperty] private string _onlineQuery = string.Empty;
    [ObservableProperty] private string _onlineStatus = LocalizationService.Instance.T("series.searchHint");
    [ObservableProperty] private bool _isOnlineBusy;    [ObservableProperty] private bool _hasOnlineResults;
    [ObservableProperty] private string _onlineInitial = "S";

    partial void OnSearchQueryChanged(string value) => ScheduleReload();
    partial void OnSelectedSortChanged(string value) => ScheduleReload();
    partial void OnSelectedRatingChanged(string value) => ScheduleReload();
    partial void OnSelectedLanguageChanged(string value) => ScheduleReload();
    partial void OnYearFromTextChanged(string value) => ScheduleReload();
    partial void OnYearToTextChanged(string value) => ScheduleReload();

    public override async Task OnNavigatedToAsync()
    {
        if (Cards.Count == 0) await LoadLanguagesAsync();
        await LoadAsync();
    }

    public override Task OnNavigatedFromAsync()
    {
        _loadCts?.Cancel();
        _debounce.Stop();
        return Task.CompletedTask;
    }

    private void ScheduleReload()
    {
        if (_suppressReload) return;
        _debounce.Stop();
        _debounce.Start();
    }

    private async Task LoadLanguagesAsync()
    {
        try
        {
            foreach (var language in (await _movies.GetLanguagesAsync())
                         .Where(l => !string.IsNullOrWhiteSpace(l)).Take(30))
                if (!Languages.Contains(language)) Languages.Add(language);
        }
        catch (Exception ex)
        {
            Logger.Log($"Series language list failed: {ex.Message}");
        }
    }

    private static readonly string[] DefaultSeriesNames = [
        "Dexter", "Breaking Bad", "Stranger Things", "Game of Thrones",
        "Sherlock", "Friends", "The Office", "Wednesday",
        "The Last of Us", "House", "The Walking Dead", "The Big Bang Theory"
    ];

    [RelayCommand]
    private async Task LoadAsync()
    {
        _loadCts?.Cancel();
        var cts = new CancellationTokenSource();
        _loadCts = cts;
        IsBusy = true;
        ClearError();
        try
        {
            // Ensure the local catalog is populated on first launch
            await EnsureCatalogPopulatedAsync(cts.Token);
            if (cts.IsCancellationRequested) return;

            var stateTask = _userState.LoadLibrarySnapshotAsync(cts.Token);
            var movieTask = _movies.GetSeriesAsync(BuildFilter(), cts.Token);
            await Task.WhenAll(stateTask, movieTask);
            if (cts.IsCancellationRequested) return;

            var state = await stateTask;
            Cards.Clear();
            foreach (var movie in await movieTask)
            {
                Cards.Add(_cards.CreateMovie(movie, state));
            }

            HasResults = Cards.Count > 0;
            ResultText = Cards.Count == 1 ? LocalizationService.Instance.T("series.oneSeries") : string.Format(LocalizationService.Instance.T("series.series"), Cards.Count);
            int filters = Genres.Count(g => g.IsSelected) +
                          (SelectedRating == LocalizationService.Instance.T("movies.anyRating") ? 0 : 1) +
                          (SelectedLanguage == LocalizationService.Instance.T("movies.anyLanguage") ? 0 : 1) +
                          (string.IsNullOrWhiteSpace(YearFromText) ? 0 : 1) +
                          (string.IsNullOrWhiteSpace(YearToText) ? 0 : 1);
            ActiveFilterText = filters == 0 ? LocalizationService.Instance.T("movies.noFilters") : filters == 1 ? LocalizationService.Instance.T("movies.oneFilter") : string.Format(LocalizationService.Instance.T("movies.filtersCount"), filters);
            IsOffline = !_network.IsOnline;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Logger.Log($"Series page load failed: {ex}");
            ErrorMessage = LocalizationService.Instance.T("series.loadFailed");
            Cards.Clear();
            HasResults = false;
            ResultText = LocalizationService.Instance.T("movies.unavailable");
        }
        finally
        {
            if (ReferenceEquals(_loadCts, cts)) IsBusy = false;
        }
    }

    private async Task EnsureCatalogPopulatedAsync(CancellationToken ct)
    {
        int added = 0;
        int skipped = 0;

        foreach (var name in DefaultSeriesNames)
        {
            if (ct.IsCancellationRequested) break;
            try
            {
                var results = await _tvmaze.SearchAsync(name, ct);
                if (results.Count == 0)
                {
                    skipped++;
                    continue;
                }

                // Use the first (best) match
                var result = results[0];
                var existing = await _movies.GetByExternalIdAsync($"tvmaze:{result.Id}", ct);
                if (existing is not null)
                {
                    skipped++;
                    continue;
                }

                var detail = await _tvmaze.GetAsync(result.Id, ct);
                if (detail is null)
                {
                    skipped++;
                    continue;
                }

                var posterPath = await _tvmaze.DownloadPosterAsync(detail.PosterUrl, detail.Id, ct);
                var movie = new Movie
                {
                    ExternalId = $"tvmaze:{detail.Id}",
                    Title = detail.Title,
                    OriginalTitle = detail.OriginalTitle,
                    Description = string.IsNullOrWhiteSpace(detail.Overview)
                        ? LocalizationService.Instance.T("series.noSynopsis")
                        : detail.Overview,
                    PosterPath = posterPath,
                    ReleaseDate = detail.Year is { } y ? new DateTime(y, 1, 1) : null,
                    EndedDate = detail.Ended is { } e && DateTime.TryParse(e, out var endedParsed)
                        ? endedParsed
                        : null,
                    Director = string.Empty,
                    Cast = string.Empty,
                    Genre = detail.Genres.FirstOrDefault() ?? "Drama",
                    Genres = GenreCatalog.Join(detail.Genres),
                    Language = detail.Language ?? "English",
                    Country = detail.Country,
                    Rating = detail.Rating,
                    Popularity = detail.Popularity,
                    SourceUrl = detail.SourceUrl,
                    OfficialSite = detail.OfficialSite,
                    IsDemo = false,
                    IsSeries = true,
                    SeriesStatus = detail.Status,
                    Network = detail.Network,
                    AddedAt = DateTime.UtcNow
                    // VideoNote оставляем пустым — строка берётся из локализации при отображении (VM),
                    // чтобы не замораживать язык в БД.
                };

                await _movies.AddAsync(movie, ct);
                added++;
                Logger.Log($"Series catalog populated: {detail.Title} (TVmaze ID {detail.Id})");
            }
            catch (Exception ex)
            {
                Logger.Log($"Failed to populate series '{name}': {ex.Message}");
                skipped++;
            }
        }

        Logger.Log($"Series catalog seed complete: added={added}, skipped={skipped}.");
    }

    private MovieFilter BuildFilter()
    {
        var filter = new MovieFilter
        {
            Query = string.IsNullOrWhiteSpace(SearchQuery) ? null : SearchQuery.Trim(),
            ContentIsSeries = true,
            Sort = SelectedSort
        };
        foreach (var genre in Genres.Where(g => g.IsSelected)) filter.Genres.Add(genre.Name);
        filter.MinRating = SelectedRating switch
        {
            "7.0+" => 7.0,
            "8.0+" => 8.0,
            "9.0+" => 9.0,
            _ => null
        };
        if (SelectedLanguage != LocalizationService.Instance.T("movies.anyLanguage")) filter.Language = SelectedLanguage;
        if (int.TryParse(YearFromText.Trim(), out int from) && from is > 0 and < 3000) filter.YearFrom = from;
        if (int.TryParse(YearToText.Trim(), out int to) && to is > 0 and < 3000) filter.YearTo = to;
        return filter;
    }

    [RelayCommand]
    private void ToggleFilters() => IsFilterOpen = !IsFilterOpen;

    [RelayCommand]
    private async Task ClearGenresAsync()
    {
        _suppressReload = true;
        try
        {
            foreach (var genre in Genres) genre.IsSelected = false;
        }
        finally
        {
            _suppressReload = false;
        }
        await LoadAsync();
    }

    [RelayCommand]
    private async Task ClearFiltersAsync()
    {
        _suppressReload = true;
        try
        {
            SearchQuery = string.Empty;
            SelectedSort = MovieSort.Popularity;
            SelectedRating = LocalizationService.Instance.T("movies.anyRating");
            SelectedLanguage = LocalizationService.Instance.T("movies.anyLanguage");
            YearFromText = string.Empty;
            YearToText = string.Empty;
            foreach (var genre in Genres) genre.IsSelected = false;
        }
        finally
        {
            _suppressReload = false;
        }
        await LoadAsync();
    }

    [RelayCommand]
    private async Task ToggleOnlinePanelAsync()
    {
        IsOnlinePanelOpen = !IsOnlinePanelOpen;
        if (IsOnlinePanelOpen && !string.IsNullOrWhiteSpace(OnlineQuery) && OnlineResults.Count == 0 && !IsOnlineBusy)
            await SearchOnlineAsync();
    }

    [RelayCommand]
    private async Task SearchOnlineAsync()
    {
        if (IsOnlineBusy) return;
        if (!_network.IsOnline)
        {
            OnlineStatus = LocalizationService.Instance.T("series.onlineUnavailable");
            return;
        }

        string query = OnlineQuery.Trim();
        if (query.Length < 2)
        {
            OnlineStatus = LocalizationService.Instance.T("series.offlineSearch");
            return;
        }

        IsOnlineBusy = true;
        OnlineStatus = LocalizationService.Instance.T("series.searching");
        OnlineResults.Clear();
        HasOnlineResults = false;
        try
        {
            var results = await _tvmaze.SearchAsync(query);
            OnlineResults.Clear();
            foreach (var result in results)
                OnlineResults.Add(new OnlineMovieItemViewModel(new TmdbMovieResult(
                    result.Id, result.Title, result.OriginalTitle, result.Year, result.Overview, result.PosterUrl,
                    result.Rating, result.Popularity), AddOnlineSeriesAsync));
            HasOnlineResults = OnlineResults.Count > 0;
            OnlineStatus = results.Count == 0 ? LocalizationService.Instance.T("series.noSeries") : string.Format(LocalizationService.Instance.T("series.seriesFound"), results.Count);
        }
        catch (ExternalCatalogException ex)
        {
            OnlineStatus = ex.Message;
        }
        catch (Exception ex)
        {
            Logger.Log($"TVMaze series search failed: {ex.Message}");
            OnlineResults.Clear();
            HasOnlineResults = false;
            OnlineStatus = LocalizationService.Instance.T("series.onlineUnavailable");
        }
        finally
        {
            IsOnlineBusy = false;
        }
    }

    private async Task AddOnlineSeriesAsync(OnlineMovieItemViewModel item)
    {
        if (item.IsImporting || item.IsImported) return;
        item.IsImporting = true;
        try
        {
            var result = await FetchAndStoreSeriesAsync(item.Result.Id);
            item.IsImported = true;
            _toast.Show(result.Message, result.Created ? ToastKind.Success : ToastKind.Info);
            if (result.Created)
            {
                await LoadAsync();
                await _navigation.OpenMovieAsync(result.Movie.Id);
            }
        }
        catch (ExternalCatalogException ex)
        {
            _toast.Show(ex.Message, ToastKind.Error);
            OnlineStatus = ex.Message;
        }
        catch (Exception ex)
        {
            Logger.Log($"TVMaze series import failed: {ex.Message}");
            _toast.Show(LocalizationService.Instance.T("series.addFailed"), ToastKind.Error);
        }
        finally
        {
            item.IsImporting = false;
        }
    }

    private async Task<TmdbImportResult> FetchAndStoreSeriesAsync(int seriesId)
    {
        var found = await _tvmaze.GetAsync(seriesId);
        if (found is null)
            throw new ExternalCatalogException(LocalizationService.Instance.T("series.notFound"));

        var posterPath = await _tvmaze.DownloadPosterAsync(found.PosterUrl, found.Id);
        var movie = new Movie
        {
            ExternalId = $"tvmaze:{seriesId}",
            Title = found.Title,
            OriginalTitle = found.OriginalTitle,
            Description = string.IsNullOrWhiteSpace(found.Overview)
                ? LocalizationService.Instance.T("series.noSynopsis")
                : found.Overview,
            PosterPath = posterPath,
            ReleaseDate = found.Year is { } year ? new DateTime(year, 1, 1) : null,
            Director = "Unknown director",
            Cast = string.Empty,
            Genre = found.Genres.FirstOrDefault() ?? "Drama",
            Genres = GenreCatalog.Join(found.Genres),
            Language = "English",
            Country = null,
            Rating = Math.Round(found.Rating / 2, 1),
            Popularity = found.Popularity,
            SourceUrl = found.SourceUrl,
            IsDemo = false,
            IsSeries = true,
            SeriesStatus = found.Status,
            Network = found.Network,
            AddedAt = DateTime.UtcNow
            // VideoNote оставляем пустым — строка берётся из локализации при отображении (VM).
        };

        var saved = await _movies.AddAsync(movie);

        var addedMessage = string.Format(LocalizationService.Instance.T("series.added"), saved.Title);
        _toast.Show(addedMessage, ToastKind.Success);
        return new TmdbImportResult(saved, true, addedMessage);
    }

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync();

    [RelayCommand]
    private Task OpenSettingsAsync() => _navigation.NavigateAsync(PageKey.Settings);

    [RelayCommand]
    private Task BrowseMoviesAsync() => _navigation.NavigateAsync(PageKey.Movies);
}
