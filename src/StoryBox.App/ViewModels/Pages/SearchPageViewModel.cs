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

public sealed partial class SearchPageViewModel : PageViewModel
{
    private readonly IBookRepository _books;
    private readonly IMovieRepository _movies;
    private readonly IUserStateService _userState;
    private readonly ICardFactory _cards;
    private readonly INavigationService _navigation;
    private readonly INetworkService _network;
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(360) };
    private CancellationTokenSource? _loadCts;
    private bool _initialized;

    public SearchPageViewModel(
        string? query,
        IBookRepository books,
        IMovieRepository movies,
        IUserStateService userState,
        ICardFactory cards,
        INavigationService navigation,
        INetworkService network,
        IAppLogger logger) : base(logger)
    {
        _books = books;
        _movies = movies;
        _userState = userState;
        _cards = cards;
        _navigation = navigation;
        _network = network;
        _query = (query ?? string.Empty).Trim();

        _debounce.Tick += async (_, _) =>
        {
            _debounce.Stop();
            await RunSearchAsync();
        };
    }

    public override string Title => LocalizationService.Instance.T("page.search");

    public ObservableCollection<BookCardViewModel> BookResults { get; } = [];
    public ObservableCollection<MovieCardViewModel> MovieResults { get; } = [];
    public ObservableCollection<string> Suggestions { get; } = [];

    public IReadOnlyList<string> KindOptions { get; } = ["All", "Books", "Films"];

    [ObservableProperty] private string _query = string.Empty;
    [ObservableProperty] private string _selectedKind = "All";
    [ObservableProperty] private bool _hasBookResults;
    [ObservableProperty] private bool _hasMovieResults;
    [ObservableProperty] private bool _hasAnyResults;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isOffline;
    [ObservableProperty] private string _resultSummary = string.Empty;
    [ObservableProperty] private string _lastQuery = string.Empty;
    [ObservableProperty] private bool _hasSearched;

    partial void OnQueryChanged(string value)
    {
        _debounce.Stop();
        _debounce.Start();
    }

    partial void OnSelectedKindChanged(string value)
    {
        OnPropertyChanged(nameof(IsAllKind));
        OnPropertyChanged(nameof(IsBooksKind));
        OnPropertyChanged(nameof(IsFilmsKind));
        UpdateVisibility();
    }

    public bool IsAllKind => SelectedKind == "All";
    public bool IsBooksKind => SelectedKind == "Books";
    public bool IsFilmsKind => SelectedKind == "Films";
    public string ResultsHeading => string.Format(LocalizationService.Instance.T("search.resultsFor"), LastQuery);

    partial void OnLastQueryChanged(string value) => OnPropertyChanged(nameof(ResultsHeading));

    protected override void OnLocaleChanged()
    {
        if (!HasSearched) ResultSummary = LocalizationService.Instance.T("search.typePrompt");
        OnPropertyChanged(nameof(ResultsHeading));
    }

    [RelayCommand]
    private void SetKind(string kind)
    {
        if (KindOptions.Contains(kind)) SelectedKind = kind;
    }

    public override async Task OnNavigatedToAsync()
    {
        if (!_initialized)
        {
            _initialized = true;
            Suggestions.Clear();
            foreach (string value in new[]
                     {
                         "Frankenstein", "Dracula", "Sherlock Holmes", "Pride and Prejudice",
                         "Metropolis", "Nosferatu", "Alice in Wonderland", "The Time Machine"
                     })
                Suggestions.Add(value);
        }

        IsOffline = !_network.IsOnline;
        if (!string.IsNullOrWhiteSpace(Query)) await RunSearchAsync();
        else UpdateVisibility();
    }

    public override Task OnNavigatedFromAsync()
    {
        _loadCts?.Cancel();
        _debounce.Stop();
        return Task.CompletedTask;
    }

    [RelayCommand]
    private async Task RunSearchAsync()
    {
        string query = Query.Trim();
        if (query.Length == 0)
        {
            BookResults.Clear();
            MovieResults.Clear();
            HasSearched = false;
            ResultSummary = LocalizationService.Instance.T("search.typePrompt");
            UpdateVisibility();
            return;
        }

        _loadCts?.Cancel();
        var cts = new CancellationTokenSource();
        _loadCts = cts;
        IsBusy = true;
        ClearError();
        try
        {
            var state = await _userState.LoadLibrarySnapshotAsync(cts.Token);
            var bookFilter = new BookFilter { Query = query, Sort = BookSort.Popularity };
            var movieFilter = new MovieFilter { Query = query, Sort = MovieSort.Popularity };
            var booksTask = _books.SearchAsync(bookFilter, cts.Token);
            var moviesTask = _movies.SearchAsync(movieFilter, cts.Token);
            await Task.WhenAll(booksTask, moviesTask);
            if (cts.IsCancellationRequested) return;

            BookResults.Clear();
            foreach (var book in await booksTask) BookResults.Add(_cards.CreateBook(book, state));
            MovieResults.Clear();
            foreach (var movie in await moviesTask) MovieResults.Add(_cards.CreateMovie(movie, state));

            LastQuery = query;
            HasSearched = true;
            int total = BookResults.Count + MovieResults.Count;
            ResultSummary = total switch
            {
                0 => string.Format(LocalizationService.Instance.T("search.noMatch"), query),
                1 => LocalizationService.Instance.T("search.resultOne"),
                _ => string.Format(LocalizationService.Instance.T("search.resultMany"), total)
            };
            UpdateVisibility();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Logger.Log($"Search failed: {ex}");
            ErrorMessage = LocalizationService.Instance.T("search.failed");
            BookResults.Clear();
            MovieResults.Clear();
            HasSearched = true;
            ResultSummary = LocalizationService.Instance.T("search.unavailableShort");
            UpdateVisibility();
        }
        finally
        {
            if (ReferenceEquals(_loadCts, cts)) IsBusy = false;
        }
    }

    private void UpdateVisibility()
    {
        HasBookResults = SelectedKind != "Films" && BookResults.Count > 0;
        HasMovieResults = SelectedKind != "Books" && MovieResults.Count > 0;
        HasAnyResults = BookResults.Count + MovieResults.Count > 0;
    }

    [RelayCommand]
    private async Task SearchSuggestionAsync(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        Query = value;
        _debounce.Stop();
        await RunSearchAsync();
    }

    [RelayCommand]
    private void UseQuery() => _ = RunSearchAsync();

    [RelayCommand]
    private Task OpenBooksAsync() => _navigation.NavigateAsync(PageKey.Books);

    [RelayCommand]
    private Task OpenMoviesAsync() => _navigation.NavigateAsync(PageKey.Movies);
}
