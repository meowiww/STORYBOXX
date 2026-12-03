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

public sealed partial class MoviesPageViewModel : PageViewModel, IContextSearchPage
{
    private readonly IMovieRepository _movies;
    private readonly IProgressRepository _progress;
    private readonly IUserStateService _userState;
    private readonly ICardFactory _cards;
    private readonly INavigationService _navigation;
    private readonly ITmdbService _tmdb;
    private readonly IDialogService _dialogs;
    private readonly INetworkService _network;
    private readonly IToastService _toast;
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(340) };
    private CancellationTokenSource? _loadCts;
    private bool _suppressReload;

    public MoviesPageViewModel(
        IMovieRepository movies,
        IProgressRepository progress,
        IUserStateService userState,
        ICardFactory cards,
        INavigationService navigation,
        ITmdbService tmdb,
        IDialogService dialogs,
        INetworkService network,
        IToastService toast,
        IAppLogger logger) : base(logger)
    {
        _movies = movies;
        _progress = progress;
        _userState = userState;
        _cards = cards;
        _navigation = navigation;
        _tmdb = tmdb;
        _dialogs = dialogs;
        _network = network;
        _toast = toast;

        foreach (string genre in GenreCatalog.Movies)
            Genres.Add(new GenreOptionViewModel(genre, ScheduleReload));

        Languages.Add(LocalizationService.Instance.T("movies.anyLanguage"));
        _selectedLanguage = LocalizationService.Instance.T("movies.anyLanguage");
        RebuildRatingOptions();
        _debounce.Tick += async (_, _) =>
        {
            _debounce.Stop();
            await LoadAsync();
        };
    }

    public override string Title => LocalizationService.Instance.T("movies.page");

    protected override void OnLocaleChanged()
    {
        var selectedGenres = Genres.Where(g => g.IsSelected)
            .Select(g => g.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var realLanguages = Languages.Skip(1).ToList();
        string anyLanguage = LocalizationService.Instance.T("movies.anyLanguage");

        _suppressReload = true;
        try
        {
            // Rebuild instead of appending, so switching language never duplicates genres.
            Genres.Clear();
            foreach (string genre in GenreCatalog.Movies)
                Genres.Add(new GenreOptionViewModel(genre, ScheduleReload)
                {
                    IsSelected = selectedGenres.Contains(genre)
                });

            RebuildRatingOptions();

            Languages.Clear();
            Languages.Add(anyLanguage);
            foreach (var language in realLanguages) Languages.Add(language);
            SelectedLanguage = anyLanguage;
        }
        finally
        {
            _suppressReload = false;
        }

        // The sort items are stable values shown through a converter; re-render their labels.
        OnPropertyChanged(nameof(SortOptions));
    }

    private void RebuildRatingOptions()
    {
        string current = SelectedRating;
        string any = LocalizationService.Instance.T("movies.anyRating");
        RatingOptions.Clear();
        RatingOptions.Add(any);
        RatingOptions.Add("3.0+");
        RatingOptions.Add("4.0+");
        RatingOptions.Add("4.5+");
        SelectedRating = RatingOptions.Contains(current) ? current : any;
    }

    public ObservableCollection<MovieCardViewModel> Cards { get; } = [];
    public ObservableCollection<GenreOptionViewModel> Genres { get; } = [];
    public ObservableCollection<string> Languages { get; } = [];
    public ObservableCollection<OnlineMovieItemViewModel> OnlineResults { get; } = [];
    public IReadOnlyList<string> SortOptions => MovieSort.All;
    public ObservableCollection<string> RatingOptions { get; } = [];

    public string TmdbKeyConnectedText => string.Format(LocalizationService.Instance.T("movies.keyConnected"), TmdbKeyHint);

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
    [ObservableProperty] private string _onlineStatus = "Search TMDB for films to add to your catalogue.";
    [ObservableProperty] private bool _isOnlineBusy;
    [ObservableProperty] private bool _hasOnlineResults;
    [ObservableProperty] private bool _hasTmdbKey;
    [ObservableProperty] private string _tmdbKeyHint = "Not configured";

    partial void OnSearchQueryChanged(string value) => ScheduleReload();
    partial void OnSelectedSortChanged(string value) => ScheduleReload();
    partial void OnSelectedRatingChanged(string value) => ScheduleReload();
    partial void OnSelectedLanguageChanged(string value) => ScheduleReload();
    partial void OnYearFromTextChanged(string value) => ScheduleReload();
    partial void OnYearToTextChanged(string value) => ScheduleReload();

    public override async Task OnNavigatedToAsync()
    {
        if (Cards.Count == 0) await LoadLanguagesAsync();
        RefreshTmdbState();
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
            Logger.Log($"Movie language list failed: {ex.Message}");
        }
    }

    private void RefreshTmdbState()
    {
        HasTmdbKey = _tmdb.HasKey;
        TmdbKeyHint = _tmdb.KeyHint;
    }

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
            var stateTask = _userState.LoadLibrarySnapshotAsync(cts.Token);
            var progressTask = _progress.GetContinueWatchingAsync(300, cts.Token);
            var movieTask = _movies.SearchAsync(BuildFilter(), cts.Token);
            await Task.WhenAll(stateTask, progressTask, movieTask);
            if (cts.IsCancellationRequested) return;

            var state = await stateTask;
            var progressByMovie = (await progressTask)
                .GroupBy(p => p.Movie.Id)
                .ToDictionary(g => g.Key, g => g.First().Progress);

            Cards.Clear();
            foreach (var movie in await movieTask)
            {
                progressByMovie.TryGetValue(movie.Id, out var watching);
                Cards.Add(_cards.CreateMovie(movie, state, watching));
            }

            HasResults = Cards.Count > 0;
            ResultText = Cards.Count == 1 ? LocalizationService.Instance.T("movies.oneFilm") : string.Format(LocalizationService.Instance.T("movies.films"), Cards.Count);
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
            Logger.Log($"Movies page load failed: {ex}");
            ErrorMessage = LocalizationService.Instance.T("movies.loadFailed");
            Cards.Clear();
            HasResults = false;
            ResultText = LocalizationService.Instance.T("books.unavailable");
        }
        finally
        {
            if (ReferenceEquals(_loadCts, cts)) IsBusy = false;
        }
    }

    private MovieFilter BuildFilter()
    {
        var filter = new MovieFilter
        {
            Query = string.IsNullOrWhiteSpace(SearchQuery) ? null : SearchQuery.Trim(),
            Sort = SelectedSort
        };
        foreach (var genre in Genres.Where(g => g.IsSelected)) filter.Genres.Add(genre.Name);
        filter.MinRating = SelectedRating switch
        {
            "3.0+" => 3.0,
            "4.0+" => 4.0,
            "4.5+" => 4.5,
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
        RefreshTmdbState();
        if (IsOnlinePanelOpen && string.IsNullOrWhiteSpace(OnlineQuery) && !string.IsNullOrWhiteSpace(SearchQuery))
            OnlineQuery = SearchQuery;
        if (IsOnlinePanelOpen && HasTmdbKey && OnlineResults.Count == 0 && !string.IsNullOrWhiteSpace(OnlineQuery))
            await SearchOnlineAsync();
    }

    [RelayCommand]
    private Task OpenSettingsAsync()
    {
        IsOnlinePanelOpen = false;
        return _navigation.NavigateAsync(PageKey.Settings);
    }

    [RelayCommand]
    private async Task SearchOnlineAsync()
    {
        if (IsOnlineBusy) return;
        RefreshTmdbState();
        if (!HasTmdbKey)
        {
            OnlineStatus = LocalizationService.Instance.T("movies.addKey");
            return;
        }

        string query = OnlineQuery.Trim();
        if (query.Length < 2)
        {
            OnlineStatus = LocalizationService.Instance.T("movies.offlineSearch");
            return;
        }

        IsOnlineBusy = true;
        OnlineStatus = LocalizationService.Instance.T("movies.searching");
        try
        {
            var results = await _tmdb.SearchAsync(query);
            OnlineResults.Clear();
            foreach (var result in results)
                OnlineResults.Add(new OnlineMovieItemViewModel(result, AddOnlineMovieAsync));
            HasOnlineResults = OnlineResults.Count > 0;
            OnlineStatus = results.Count == 0
                ? LocalizationService.Instance.T("movies.noFilms")
                : string.Format(LocalizationService.Instance.T("movies.filmsFound"), results.Count);
        }
        catch (ExternalCatalogException ex)
        {
            OnlineResults.Clear();
            HasOnlineResults = false;
            OnlineStatus = ex.Message;
        }
        catch (Exception ex)
        {
            Logger.Log($"TMDB search failed: {ex}");
            OnlineResults.Clear();
            HasOnlineResults = false;
            OnlineStatus = LocalizationService.Instance.T("movies.onlineUnavailable");
        }
        finally
        {
            IsOnlineBusy = false;
        }
    }

    private async Task AddOnlineMovieAsync(OnlineMovieItemViewModel item)
    {
        if (item.IsImporting || item.IsImported) return;
        item.IsImporting = true;
        try
        {
            var result = await _tmdb.ImportAsync(item.Result.Id);
            item.IsImported = true;
            _toast.Show(result.Message, result.Created ? ToastKind.Success : ToastKind.Info);
            if (result.Created)
            {
                RefreshTmdbState();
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
            Logger.Log($"TMDB import failed: {ex}");
            _toast.Show(LocalizationService.Instance.T("movies.addFailed"), ToastKind.Error);
        }
        finally
        {
            item.IsImporting = false;
        }
    }
}
