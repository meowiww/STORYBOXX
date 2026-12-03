using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StoryBox.Data;
using StoryBox.Localization;
using StoryBox.Models;
using StoryBox.Repositories;
using StoryBox.Services;
using StoryBox.ViewModels.Pages;
using StoryBox.ViewModels.Shared;

namespace StoryBox.ViewModels;

public sealed partial class NavItemViewModel : ObservableObject
{
    public NavItemViewModel(PageKey key, Geometry icon, Func<PageKey, Task> navigate)
    {
        Key = key;
        Icon = icon;
        Command = new AsyncRelayCommand(() => navigate(key));
    }

    public PageKey Key { get; }
    public string Label => PageKeyInfo.Label(Key);
    public Geometry Icon { get; }
    public IAsyncRelayCommand Command { get; }
    [ObservableProperty] private bool _isActive;
    [ObservableProperty] private bool _isLabelVisible = true;

    public void RefreshLabel() => OnPropertyChanged(nameof(Label));
}

public sealed partial class SearchPreviewItemViewModel : ObservableObject
{
    public SearchPreviewItemViewModel(string title, string subtitle, string type, Bitmap? cover, Func<Task> open)
    {
        Title = title;
        Subtitle = subtitle;
        TypeLabel = type;
        Cover = cover;
        OpenCommand = new AsyncRelayCommand(open);
    }

    public string Title { get; }
    public string Subtitle { get; }
    public string TypeLabel { get; }
    public Bitmap? Cover { get; }
    public bool HasCover => Cover is not null;
    public IAsyncRelayCommand OpenCommand { get; }
}

public interface IPageFactory
{
    PageViewModel GetSection(PageKey key);
    PageViewModel CreateBookDetails(int bookId);
    PageViewModel CreateMovieDetails(int movieId);
    PageViewModel CreateReader(int bookId, int? startPage);
    PageViewModel CreatePlayer(int movieId, double? startSeconds);
    PageViewModel CreateSearch(string? query);
}

public interface ILocaleAware
{
    void NotifyLocaleChanged();
}

/// <summary>Pages that own their own in-page search box and can be driven by the shell search field.</summary>
public interface IContextSearchPage
{
    string SearchQuery { get; set; }
}

public sealed partial class MainWindowViewModel : ObservableObject, INavigationService, ILocaleAware
{
    private readonly IPageFactory _pages;
    private readonly IBookRepository _books;
    private readonly IMovieRepository _movies;
    private readonly IProfileService _profile;
    private readonly ISettingsService _settings;
    private readonly IImageService _images;
    private readonly INetworkService _network;
    private readonly IAppLogger _logger;
    private readonly Dictionary<PageKey, PageViewModel> _sectionCache = new();
    private readonly Stack<PageViewModel> _backStack = new();
    private readonly DispatcherTimer _searchTimer = new() { Interval = TimeSpan.FromMilliseconds(360) };
    private readonly DispatcherTimer _networkTimer = new() { Interval = TimeSpan.FromSeconds(20) };
    private CancellationTokenSource? _searchCts;
    private PageKey _activeSection = PageKey.Home;
    private PageViewModel? _contextSearchPage;

    public MainWindowViewModel(
        IPageFactory pages,
        IBookRepository books,
        IMovieRepository movies,
        IProfileService profile,
        ISettingsService settings,
        IImageService images,
        ToastService toastService,
        INetworkService network,
        IAppLogger logger)
    {
        _pages = pages;
        _books = books;
        _movies = movies;
        _profile = profile;
        _settings = settings;
        _images = images;
        _network = network;
        _logger = logger;

        Toast = toastService;

        var iconMap = new Dictionary<PageKey, string>
        {
            [PageKey.Home] = "IconHome",
            [PageKey.Books] = "IconBooks",
            [PageKey.Movies] = "IconMovies",
            [PageKey.Series] = "IconTv",
            [PageKey.Library] = "IconLibrary",
            [PageKey.Bookmarks] = "IconBookmark",
            [PageKey.History] = "IconHistory",
            [PageKey.Profile] = "IconProfile",
            [PageKey.Settings] = "IconSettings"
        };

        foreach (var key in PageKeyInfo.SidebarOrder)
        {
            Geometry icon;
            try
            {
                var lookup = Application.Current!.Resources.TryGetResource(iconMap[key], null, out var value);
                icon = lookup && value is Geometry geometry ? geometry : Geometry.Parse("M4 4h16v16H4z");
            }
            catch { icon = Geometry.Parse("M4 4h16v16H4z"); }
            var item = new NavItemViewModel(key, icon, NavigateAsync);
            NavigationItems.Add(item);

            if (key is PageKey.Home or PageKey.Books or PageKey.Movies or PageKey.Series)
                PrimaryNavigation.Add(item);
            else if (key is PageKey.Library or PageKey.Bookmarks or PageKey.History)
                LibraryNavigation.Add(item);
            else
                AccountNavigation.Add(item);
        }

        _searchTimer.Tick += async (_, _) =>
        {
            _searchTimer.Stop();
            await RunSearchPreviewAsync();
        };
        _networkTimer.Tick += (_, _) => RefreshConnectionState();
        _network.StatusChanged += (_, _) => Dispatcher.UIThread.Post(RefreshConnectionState);
        LocalizationService.Instance.LanguageChanged += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            foreach (var item in NavigationItems) item.RefreshLabel();
            OnPropertyChanged(nameof(CurrentPage));
            OnPropertyChanged(string.Empty);

            // Cached sections keep their own option lists, so refresh every one of them,
            // not just the visible page. Otherwise a tab visited earlier would keep stale labels.
            var notified = new HashSet<ILocaleAware>();
            foreach (var page in _sectionCache.Values)
                if (page is ILocaleAware aware && notified.Add(aware))
                    aware.NotifyLocaleChanged();
            if (CurrentPage is ILocaleAware current && notified.Add(current))
                current.NotifyLocaleChanged();
        });

        RefreshProfile();
        RefreshConnectionState();
    }

    public ObservableCollection<NavItemViewModel> NavigationItems { get; } = [];
    public ObservableCollection<NavItemViewModel> PrimaryNavigation { get; } = [];
    public ObservableCollection<NavItemViewModel> LibraryNavigation { get; } = [];
    public ObservableCollection<NavItemViewModel> AccountNavigation { get; } = [];
    public ObservableCollection<SearchPreviewItemViewModel> SearchPreviewItems { get; } = [];
    public ToastService Toast { get; }

    [ObservableProperty] private PageViewModel? _currentPage;
    [ObservableProperty] private bool _isSidebarExpanded = true;
    [ObservableProperty] private double _sidebarWidth = 268;
    [ObservableProperty] private bool _isNotificationsOpen;
    [ObservableProperty] private string _profileName = "Reader";
    [ObservableProperty] private string _profileInitial = "R";
    [ObservableProperty] private Bitmap? _avatarImage;
    [ObservableProperty] private bool _isOnline = true;
    [ObservableProperty] private bool _isSearchPanelOpen;
    [ObservableProperty] private string _searchPreviewStatus = string.Empty;
    [ObservableProperty] private string _searchStatus = string.Empty;
    [ObservableProperty] private double _baseFontSize = 14;
    [ObservableProperty] private double _uiScale = 1.0;
    [ObservableProperty] private bool _isImmersive;

    /// <summary>Context-sensitive watermark of the shell search box (changes with the active tab).</summary>
    public string SearchPlaceholder => _activeSection switch
    {
        PageKey.Books => LocalizationService.Instance.T("shell.search.books"),
        PageKey.Movies => LocalizationService.Instance.T("shell.search.movies"),
        PageKey.Series => LocalizationService.Instance.T("shell.search.series"),
        PageKey.Library => LocalizationService.Instance.T("shell.search.library"),
        PageKey.Bookmarks => LocalizationService.Instance.T("shell.search.bookmarks"),
        PageKey.History => LocalizationService.Instance.T("shell.search.history"),
        PageKey.Home => LocalizationService.Instance.T("shell.search.home"),
        _ => LocalizationService.Instance.T("shell.searchPlaceholder")
    };

    public bool HasAvatar => AvatarImage is not null;
    public bool ShowInitial => AvatarImage is null;
    public bool IsOffline => !IsOnline;
    public bool HasSearchText => !string.IsNullOrWhiteSpace(GlobalSearchQuery);
    public bool HasSearchPreviewItems => SearchPreviewItems.Count > 0;

    /// <summary>The shared search belongs to the catalogue and personal-shelf pages only.</summary>
    public bool IsSearchVisible => _activeSection is not (PageKey.Profile or PageKey.Settings);

    partial void OnProfileNameChanged(string value)
    {
        ProfileInitial = string.IsNullOrWhiteSpace(value) ? "R" : value[..1].ToUpperInvariant();
        if (CurrentPage is HomePageViewModel home) home.RefreshProfile();
    }

    partial void OnAvatarImageChanged(Bitmap? value)
    {
        OnPropertyChanged(nameof(HasAvatar));
        OnPropertyChanged(nameof(ShowInitial));
    }

    partial void OnIsOnlineChanged(bool value) => OnPropertyChanged(nameof(IsOffline));

    [ObservableProperty] private string _globalSearchQuery = string.Empty;

    partial void OnGlobalSearchQueryChanged(string value)
    {
        _searchCts?.Cancel();
        OnPropertyChanged(nameof(HasSearchText));

        // Sections with their own catalogue drive their in-page search instead of the global preview,
        // so the shell field always combines with that section's filters and sort order.
        if (CurrentPage is IContextSearchPage contextual)
        {
            _searchTimer.Stop();
            IsSearchPanelOpen = false;
            SearchPreviewItems.Clear();
            OnPropertyChanged(nameof(HasSearchPreviewItems));
            SearchPreviewStatus = string.Empty;
            if (!string.Equals(contextual.SearchQuery, value, StringComparison.Ordinal))
                contextual.SearchQuery = value;
            return;
        }

        if (string.IsNullOrWhiteSpace(value))
        {
            IsSearchPanelOpen = false;
            SearchPreviewItems.Clear();
            OnPropertyChanged(nameof(HasSearchPreviewItems));
            SearchPreviewStatus = string.Empty;
            _searchTimer.Stop();
            return;
        }

        if (value.Trim().Length < 2)
        {
            IsSearchPanelOpen = false;
            SearchPreviewItems.Clear();
            OnPropertyChanged(nameof(HasSearchPreviewItems));
            return;
        }

        _searchTimer.Stop();
        _searchTimer.Start();
    }

    [RelayCommand]
    private void ToggleSidebar()
    {
        IsSidebarExpanded = !IsSidebarExpanded;
        SidebarWidth = IsSidebarExpanded ? 268 : 88;
        foreach (var item in NavigationItems) item.IsLabelVisible = IsSidebarExpanded;
    }

    [RelayCommand]
    private void ToggleNotifications() => IsNotificationsOpen = !IsNotificationsOpen;

    [RelayCommand]
    private void CloseNotifications() => IsNotificationsOpen = false;

    [RelayCommand]
    public void CloseSearchPanel()
    {
        IsSearchPanelOpen = false;
    }

    [RelayCommand]
    private void ClearSearch()
    {
        GlobalSearchQuery = string.Empty;
        CloseSearchPanel();
    }

    [RelayCommand]
    private async Task SubmitSearchAsync()
    {
        IsSearchPanelOpen = false;
        // Section pages already run the query in place (with their own filters and sort).
        if (CurrentPage is IContextSearchPage) return;
        await OpenSearchAsync(GlobalSearchQuery);
    }

    [RelayCommand]
    private Task OpenProfileAsync() => NavigateAsync(PageKey.Profile);

    [RelayCommand]
    private Task OpenSettingsAsync() => NavigateAsync(PageKey.Settings);

    private async Task RunSearchPreviewAsync()
    {
        string query = GlobalSearchQuery.Trim();
        if (query.Length < 2) return;

        _searchCts?.Cancel();
        var cts = new CancellationTokenSource();
        _searchCts = cts;
        try
        {
            await Task.Delay(120, cts.Token);
            var bookTask = _books.SearchAsync(new BookFilter { Query = query, Sort = BookSort.Popularity }, cts.Token);
            var movieTask = _movies.SearchAsync(new MovieFilter { Query = query, Sort = MovieSort.Popularity }, cts.Token);
            await Task.WhenAll(bookTask, movieTask);
            if (cts.IsCancellationRequested) return;

            var bookResults = (await bookTask).Take(5).ToList();
            var movieResults = (await movieTask).Take(4).ToList();

            var items = new List<SearchPreviewItemViewModel>();
            var loc = LocalizationService.Instance;
            foreach (var book in bookResults)
            {
                items.Add(new SearchPreviewItemViewModel(book.Title, $"{book.Author} · {book.YearText}", loc.T("player.book"),
                    _images.Load(book.CoverPath), () => OpenBookAsync(book.Id)));
            }
            foreach (var movie in movieResults)
            {
                items.Add(new SearchPreviewItemViewModel(movie.Title, $"{movie.Director} · {movie.YearText}", loc.T("player.film"),
                    _images.Load(movie.PosterPath), () => OpenMovieAsync(movie.Id)));
            }

            SearchPreviewItems.Clear();
            foreach (var item in items) SearchPreviewItems.Add(item);
            OnPropertyChanged(nameof(HasSearchPreviewItems));
            SearchPreviewStatus = items.Count == 0
                ? loc.T("shell.noResults")
                : LocalizationService.Format(loc.T("shell.quickCount"), bookResults.Count + movieResults.Count);
            IsSearchPanelOpen = true;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger.Log($"Quick search failed: {ex.Message}");
            SearchPreviewStatus = LocalizationService.Instance.T("shell.searchUnavailable");
            IsSearchPanelOpen = true;
        }
    }

    public async Task InitializeAsync()
    {
        await NavigateAsync(PageKey.Home);
        RefreshProfile();
        RefreshConnectionState();
        _networkTimer.Start();
    }

    public async Task NavigateAsync(PageKey key)
    {
        try
        {
            IsNotificationsOpen = false;
            if (!_sectionCache.TryGetValue(key, out var page))
            {
                page = _pages.GetSection(key);
                _sectionCache[key] = page;
            }

            // Switching tabs always drops the previous query and its results.
            if (page is IContextSearchPage incoming && incoming.SearchQuery.Length > 0)
                incoming.SearchQuery = string.Empty;
            if (GlobalSearchQuery.Length > 0) GlobalSearchQuery = string.Empty;
            else
            {
                IsSearchPanelOpen = false;
                SearchPreviewItems.Clear();
                OnPropertyChanged(nameof(HasSearchPreviewItems));
                SearchPreviewStatus = string.Empty;
            }

            _activeSection = key;
            OnPropertyChanged(nameof(SearchPlaceholder));
            OnPropertyChanged(nameof(IsSearchVisible));
            _backStack.Clear();
            await ShowPageAsync(page, false);
        }
        catch (Exception ex)
        {
            _logger.Log($"Navigation to {key} failed: {ex}");
            Toast.Show(LocalizationService.Instance.T("shell.sectionFailed"), ToastKind.Error);
        }
    }

    public async Task OpenBookAsync(int bookId, int? startPage = null)
    {
        if (startPage is not null)
        {
            await OpenReaderAsync(bookId, startPage);
            return;
        }
        await ShowPageAsync(_pages.CreateBookDetails(bookId), true);
    }

    public async Task OpenMovieAsync(int movieId)
        => await ShowPageAsync(_pages.CreateMovieDetails(movieId), true);

    public async Task OpenReaderAsync(int bookId, int? startPage = null)
        => await ShowPageAsync(_pages.CreateReader(bookId, startPage), true);

    public async Task OpenPlayerAsync(int movieId, double? startSeconds = null)
        => await ShowPageAsync(_pages.CreatePlayer(movieId, startSeconds), true);

    public async Task OpenSearchAsync(string? query = null)
    {
        var page = _pages.CreateSearch(query);
        await ShowPageAsync(page, true);
    }

    public async Task GoBackAsync()
    {
        if (_backStack.Count == 0)
        {
            await NavigateAsync(_activeSection);
            return;
        }

        var target = _backStack.Pop();
        await ShowPageAsync(target, false);
    }

    private async Task ShowPageAsync(PageViewModel page, bool pushHistory)
    {
        if (ReferenceEquals(CurrentPage, page)) return;

        if (CurrentPage is { } previous)
        {
            await previous.OnNavigatedFromAsync();
            if (pushHistory) _backStack.Push(previous);
        }

        CurrentPage = page;
        if (page is not PlayerPageViewModel) IsImmersive = false;
        UpdateActiveNavigation();
        AttachContextSearch(page);
        if (page is IContextSearchPage contextual &&
            !string.Equals(GlobalSearchQuery, contextual.SearchQuery, StringComparison.Ordinal))
            GlobalSearchQuery = contextual.SearchQuery;
        await page.OnNavigatedToAsync();
    }

    private void UpdateActiveNavigation()
    {
        foreach (var item in NavigationItems)
            item.IsActive = item.Key == _activeSection;
    }

    /// <summary>
    /// Mirrors a contextual page's own search reset back into the single shell search field,
    /// so clearing filters never leaves stale text in the header.
    /// </summary>
    private void AttachContextSearch(PageViewModel? page)
    {
        if (_contextSearchPage is not null)
            _contextSearchPage.PropertyChanged -= OnContextSearchPagePropertyChanged;
        _contextSearchPage = page;
        if (page is not null)
            page.PropertyChanged += OnContextSearchPagePropertyChanged;
    }

    private void OnContextSearchPagePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not IContextSearchPage contextual) return;
        if (e.PropertyName != nameof(IContextSearchPage.SearchQuery)) return;
        if (!string.Equals(contextual.SearchQuery, GlobalSearchQuery, StringComparison.Ordinal))
            GlobalSearchQuery = contextual.SearchQuery;
    }

    /// <summary>Drops every cached page so a different local account never sees the previous shelf.</summary>
    public void ResetForUser()
    {
        _sectionCache.Clear();
        _backStack.Clear();
        CurrentPage = null;
        AttachContextSearch(null);
        SearchPreviewItems.Clear();
        OnPropertyChanged(nameof(HasSearchPreviewItems));
        GlobalSearchQuery = string.Empty;
        SearchPreviewStatus = string.Empty;
        IsSearchPanelOpen = false;
        RefreshProfile();
    }

    public void RefreshProfile()
    {
        ProfileName = string.IsNullOrWhiteSpace(_profile.Current.Name) ? LocalizationService.Instance.T("common.reader") : _profile.Current.Name;
        AvatarImage = _images.Load(_profile.Current.AvatarPath);
        BaseFontSize = _settings.Current.BaseFontSize;
        UiScale = _settings.Current.UiScale;
    }

    private void RefreshConnectionState()
    {
        IsOnline = _network.IsOnline;
    }

    public void NotifyLocaleChanged() => OnPropertyChanged(string.Empty);

    public void Shutdown()
    {
        try
        {
            _networkTimer.Stop();
            _searchTimer.Stop();
            _searchCts?.Cancel();
            (CurrentPage as IDisposable)?.Dispose();
        }
        catch (Exception ex)
        {
            _logger.Log($"Shutdown cleanup failed: {ex.Message}");
        }
    }
}
