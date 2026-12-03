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

public sealed partial class BooksPageViewModel : PageViewModel, IContextSearchPage
{
    private readonly IBookRepository _books;
    private readonly IProgressRepository _progress;
    private readonly IUserStateService _userState;
    private readonly ICardFactory _cards;
    private readonly INavigationService _navigation;
    private readonly IBookImportService _import;
    private readonly IOpenLibraryService _openLibrary;
    private readonly IDialogService _dialogs;
    private readonly INetworkService _network;
    private readonly IToastService _toast;
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(340) };
    private CancellationTokenSource? _loadCts;
    private bool _suppressReload;

    public BooksPageViewModel(
        IBookRepository books,
        IProgressRepository progress,
        IUserStateService userState,
        ICardFactory cards,
        INavigationService navigation,
        IBookImportService import,
        IOpenLibraryService openLibrary,
        IDialogService dialogs,
        INetworkService network,
        IToastService toast,
        IAppLogger logger) : base(logger)
    {
        _books = books;
        _progress = progress;
        _userState = userState;
        _cards = cards;
        _navigation = navigation;
        _import = import;
        _openLibrary = openLibrary;
        _dialogs = dialogs;
        _network = network;
        _toast = toast;

        _selectedSort = SortOptions[0];
        _selectedStatus = StatusOptions[0];
        StatusOptions[0].IsSelected = true;

        foreach (string genre in GenreCatalog.Books)
            Genres.Add(new GenreOptionViewModel(genre, ScheduleReload));

        Languages.Add(LocalizationService.Instance.T("books.anyLanguage"));
        _selectedLanguage = LocalizationService.Instance.T("books.anyLanguage");
        RebuildRatingOptions();
        _debounce.Tick += async (_, _) =>
        {
            _debounce.Stop();
            await LoadAsync();
        };
    }

    public override string Title => LocalizationService.Instance.T("books.page");

    protected override void OnLocaleChanged()
    {
        string anyLanguage = LocalizationService.Instance.T("books.anyLanguage");
        var realLanguages = Languages.Skip(1).ToList();

        _suppressReload = true;
        try
        {
            Languages.Clear();
            Languages.Add(anyLanguage);
            foreach (var language in realLanguages) Languages.Add(language);
            SelectedLanguage = anyLanguage;
            RebuildRatingOptions();
        }
        finally
        {
            _suppressReload = false;
        }

        foreach (var option in SortOptions) option.RefreshLabel();
        foreach (var option in StatusOptions) option.RefreshLabel();
        foreach (var genre in Genres) genre.RefreshLabel();
        if (!IsOnlineBusy) OnlineStatus = LocalizationService.Instance.T("books.onlineStatus");
    }

    private void RebuildRatingOptions()
    {
        string current = SelectedRating;
        string any = LocalizationService.Instance.T("books.anyRating");
        RatingOptions.Clear();
        RatingOptions.Add(any);
        RatingOptions.Add("3.0+");
        RatingOptions.Add("4.0+");
        RatingOptions.Add("4.5+");
        SelectedRating = RatingOptions.Contains(current) ? current : any;
    }

    public ObservableCollection<BookCardViewModel> Cards { get; } = [];
    public ObservableCollection<GenreOptionViewModel> Genres { get; } = [];
    public ObservableCollection<string> Languages { get; } = [];
    public ObservableCollection<OnlineBookItemViewModel> OnlineResults { get; } = [];
    public IReadOnlyList<LocalizedOption> SortOptions { get; } =
    [
        new(BookSort.Popularity, "sort.popularity"),
        new(BookSort.Rating, "sort.rating"),
        new(BookSort.TitleAsc, "sort.titleAsc"),
        new(BookSort.TitleDesc, "sort.titleDesc"),
        new(BookSort.Newest, "sort.newest"),
        new(BookSort.Oldest, "sort.oldest")
    ];
    public IReadOnlyList<LocalizedOption> StatusOptions { get; } =
    [
        new("All", "catalog.statusAll"),
        new(LibraryStatuses.CurrentlyReading, "catalog.statusReading"),
        new(LibraryStatuses.Finished, "catalog.statusFinished"),
        new(LibraryStatuses.WantToRead, "catalog.statusWantToRead"),
        new("Favorites", "common.favorites")
    ];
    public ObservableCollection<string> RatingOptions { get; } = [];

    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private LocalizedOption _selectedSort;
    [ObservableProperty] private LocalizedOption _selectedStatus;
    [ObservableProperty] private string _selectedRating = LocalizationService.Instance.T("books.anyRating");
    [ObservableProperty] private string _selectedLanguage = LocalizationService.Instance.T("books.anyLanguage");
    [ObservableProperty] private string _yearFromText = string.Empty;
    [ObservableProperty] private string _yearToText = string.Empty;
    [ObservableProperty] private bool _isFilterOpen;
    [ObservableProperty] private bool _hasResults;
    [ObservableProperty] private string _resultText = string.Empty;
    [ObservableProperty] private string _activeFilterText = string.Empty;
    [ObservableProperty] private string _catalogueNote = LocalizationService.Instance.T("books.catalogueNote");
    [ObservableProperty] private string _catalogueSummary = string.Empty;

    [ObservableProperty] private bool _isOnlinePanelOpen;
    [ObservableProperty] private string _onlineQuery = string.Empty;
    [ObservableProperty] private string _onlineStatus = LocalizationService.Instance.T("books.onlineStatus");
    [ObservableProperty] private bool _isOnlineBusy;
    [ObservableProperty] private bool _hasOnlineResults;
    [ObservableProperty] private bool _isOffline;

    partial void OnSearchQueryChanged(string value) => ScheduleReload();
    partial void OnSelectedSortChanged(LocalizedOption value) => ScheduleReload();
    partial void OnSelectedStatusChanged(LocalizedOption value)
    {
        foreach (var option in StatusOptions) option.IsSelected = ReferenceEquals(option, value);
        ScheduleReload();
    }
    partial void OnSelectedRatingChanged(string value)
    {
        OnPropertyChanged(nameof(IsRatingAny));
        OnPropertyChanged(nameof(IsRating3));
        OnPropertyChanged(nameof(IsRating4));
        OnPropertyChanged(nameof(IsRating45));
        ScheduleReload();
    }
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
            var languages = await _books.GetLanguagesAsync();
            foreach (var language in languages.Where(l => !string.IsNullOrWhiteSpace(l)).Take(30))
                if (!Languages.Contains(language)) Languages.Add(language);
        }
        catch (Exception ex)
        {
            Logger.Log($"Book language list failed: {ex.Message}");
        }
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
            var progressTask = _progress.GetContinueReadingAsync(300, cts.Token);
            var booksTask = _books.SearchAsync(BuildFilter(), cts.Token);
            await Task.WhenAll(stateTask, progressTask, booksTask);
            if (cts.IsCancellationRequested) return;

            var state = await stateTask;
            var progressByBook = (await progressTask)
                .GroupBy(p => p.Book.Id)
                .ToDictionary(g => g.Key, g => g.First().Progress);

            Cards.Clear();
            bool favoritesOnly = SelectedStatus?.Value == "Favorites";
            foreach (var book in await booksTask)
            {
                if (favoritesOnly && !state.BookFavoriteIds.Contains(book.Id)) continue;
                progressByBook.TryGetValue(book.Id, out var reading);
                Cards.Add(_cards.CreateBook(book, state, reading));
            }

            HasResults = Cards.Count > 0;
            ResultText = Cards.Count == 1 ? LocalizationService.Instance.T("books.oneTitle") : string.Format(LocalizationService.Instance.T("books.titles"), Cards.Count);
            int filters = Genres.Count(g => g.IsSelected) +
                          (SelectedStatus?.Value == "All" ? 0 : 1) +
                          (SelectedRating == LocalizationService.Instance.T("books.anyRating") ? 0 : 1) +
                          (SelectedLanguage == LocalizationService.Instance.T("books.anyLanguage") ? 0 : 1) +
                          (string.IsNullOrWhiteSpace(YearFromText) ? 0 : 1) +
                          (string.IsNullOrWhiteSpace(YearToText) ? 0 : 1);
            ActiveFilterText = filters == 0 ? LocalizationService.Instance.T("common.filters") : $"{LocalizationService.Instance.T("common.filters")} {filters}";
            CatalogueSummary = $"{string.Format(LocalizationService.Instance.T("common.countMany"), Cards.Count)} · {LocalizationService.Instance.T("catalog.booksNote")}";
            IsOffline = !_network.IsOnline;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Logger.Log($"Books page load failed: {ex}");
            ErrorMessage = LocalizationService.Instance.T("books.loadFailed");
            Cards.Clear();
            HasResults = false;
            ResultText = LocalizationService.Instance.T("books.unavailable");
        }
        finally
        {
            if (ReferenceEquals(_loadCts, cts)) IsBusy = false;
        }
    }

    private BookFilter BuildFilter()
    {
        var filter = new BookFilter
        {
            Query = string.IsNullOrWhiteSpace(SearchQuery) ? null : SearchQuery.Trim(),
            Sort = SelectedSort?.Value ?? BookSort.Popularity
        };

        foreach (var genre in Genres.Where(g => g.IsSelected)) filter.Genres.Add(genre.Name);

        string status = SelectedStatus?.Value ?? "All";
        if (status is not ("All" or "Favorites")) filter.ReadingStatus = status;

        filter.MinRating = SelectedRating switch
        {
            "3.0+" => 3.0,
            "4.0+" => 4.0,
            "4.5+" => 4.5,
            _ => null
        };

        if (SelectedLanguage != LocalizationService.Instance.T("books.anyLanguage")) filter.Language = SelectedLanguage;
        if (int.TryParse(YearFromText.Trim(), out int from) && from is > 0 and < 3000) filter.YearFrom = from;
        if (int.TryParse(YearToText.Trim(), out int to) && to is > 0 and < 3000) filter.YearTo = to;
        return filter;
    }

    [RelayCommand]
    private void ToggleFilters() => IsFilterOpen = !IsFilterOpen;

    [RelayCommand]
    private void SetStatus(LocalizedOption? option)
    {
        if (option is not null) SelectedStatus = option;
    }

    [RelayCommand]
    private void SetRating(string? value) =>
        SelectedRating = string.IsNullOrWhiteSpace(value)
            ? LocalizationService.Instance.T("books.anyRating")
            : value;

    public bool IsRatingAny => SelectedRating == LocalizationService.Instance.T("books.anyRating");
    public bool IsRating3 => SelectedRating == "3.0+";
    public bool IsRating4 => SelectedRating == "4.0+";
    public bool IsRating45 => SelectedRating == "4.5+";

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
            SelectedSort = SortOptions[0];
            SelectedStatus = StatusOptions[0];
            SelectedRating = LocalizationService.Instance.T("books.anyRating");
            SelectedLanguage = LocalizationService.Instance.T("books.anyLanguage");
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
    private async Task ImportBookAsync()
    {
        try
        {
            string? path = await _dialogs.PickBookFileAsync();
            if (string.IsNullOrWhiteSpace(path)) return;

            IsBusy = true;
            ClearError();
            var result = await _import.ImportAsync(path);
            _toast.Show(result.Message, result.Created ? ToastKind.Success : ToastKind.Info);
            if (result.Created)
            {
                await LoadLanguagesAsync();
                await LoadAsync();
                await _navigation.OpenBookAsync(result.Book.Id);
            }
        }
        catch (BookImportException ex)
        {
            ErrorMessage = ex.Message;
            _toast.Show(LocalizationService.Instance.T("books.importFailedToast"), ToastKind.Error);
        }
        catch (Exception ex)
        {
            Logger.Log($"Book import failed: {ex}");
            ErrorMessage = LocalizationService.Instance.T("books.importFailed");
            _toast.Show(LocalizationService.Instance.T("books.importFailedToast"), ToastKind.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ToggleOnlinePanelAsync()
    {
        IsOnlinePanelOpen = !IsOnlinePanelOpen;
        if (IsOnlinePanelOpen && string.IsNullOrWhiteSpace(OnlineQuery) && !string.IsNullOrWhiteSpace(SearchQuery))
            OnlineQuery = SearchQuery;
        if (IsOnlinePanelOpen && OnlineResults.Count == 0 && !string.IsNullOrWhiteSpace(OnlineQuery))
            await SearchOnlineAsync();
    }

    [RelayCommand]
    private async Task SearchOnlineAsync()
    {
        if (IsOnlineBusy) return;
        string query = OnlineQuery.Trim();
        if (query.Length < 2)
        {
            OnlineStatus = LocalizationService.Instance.T("books.offlineSearch");
            return;
        }

        IsOnlineBusy = true;
        OnlineStatus = LocalizationService.Instance.T("books.searching");
        try
        {
            var results = await _openLibrary.SearchAsync(query);
            OnlineResults.Clear();
            foreach (var result in results)
                OnlineResults.Add(new OnlineBookItemViewModel(result, AddOnlineBookAsync));
            HasOnlineResults = OnlineResults.Count > 0;
            OnlineStatus = results.Count == 0
                ? LocalizationService.Instance.T("books.noWorks")
                : string.Format(LocalizationService.Instance.T("books.worksFound"), results.Count);
        }
        catch (ExternalCatalogException ex)
        {
            OnlineResults.Clear();
            HasOnlineResults = false;
            OnlineStatus = ex.Message;
        }
        catch (Exception ex)
        {
            Logger.Log($"Open Library search failed: {ex}");
            OnlineResults.Clear();
            HasOnlineResults = false;
            OnlineStatus = LocalizationService.Instance.T("books.onlineUnavailable");
        }
        finally
        {
            IsOnlineBusy = false;
        }
    }

    private async Task AddOnlineBookAsync(OnlineBookItemViewModel item)
    {
        if (item.IsImporting || item.IsImported) return;
        item.IsImporting = true;
        try
        {
            var result = await _openLibrary.ImportAsync(item.Result);
            item.IsImported = true;
            _toast.Show(result.Message, result.Created ? ToastKind.Success : ToastKind.Info);
            if (result.Created) await LoadAsync();
        }
        catch (ExternalCatalogException ex)
        {
            _toast.Show(ex.Message, ToastKind.Error);
            OnlineStatus = ex.Message;
        }
        catch (Exception ex)
        {
            Logger.Log($"Open Library import failed: {ex}");
            _toast.Show(LocalizationService.Instance.T("books.addFailed"), ToastKind.Error);
        }
        finally
        {
            item.IsImporting = false;
        }
    }

    [RelayCommand]
    private void CloseOnlinePanel() => IsOnlinePanelOpen = false;
}
