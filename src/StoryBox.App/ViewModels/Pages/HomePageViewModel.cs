using System.Collections.ObjectModel;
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

public partial class HomePageViewModel(
    IBookRepository books,
    IMovieRepository movies,
    IProfileRepository profiles,
    IProfileService profileService,
    ILibraryRepository library,
    IUserStateService userState,
    ICardFactory cards,
    INavigationService navigation,
    IAppLogger logger) : PageViewModel(logger)
{
    private readonly List<object> _tasteBooks = [];
    private readonly List<object> _tasteFilms = [];
    private readonly List<object> _tasteSeries = [];
    private string _tasteFilter = "All";

    public override string Title => LocalizationService.Instance.T("page.home");

    [ObservableProperty] private string _greeting = LocalizationService.Instance.T("home.greeting.evening");
    [ObservableProperty] private string _catalogueNote = LocalizationService.Instance.T("home.catalogueNote");
    [ObservableProperty] private bool _isFreshProfile;
    [ObservableProperty] private int _popularBooksCount = 10;
    [ObservableProperty] private int _popularMoviesCount = 10;
    [ObservableProperty] private int _popularSeriesCount = 10;
    [ObservableProperty] private int _newMoviesCount = 10;
    [ObservableProperty] private int _newSeriesCount = 10;
    [ObservableProperty] private int _newBooksCount = 10;
    [ObservableProperty] private Bitmap? _heroImage;

    [ObservableProperty] private bool _hasMoreBooks;
    [ObservableProperty] private bool _hasMoreMovies;
    [ObservableProperty] private bool _hasMoreSeries;
    [ObservableProperty] private bool _hasMoreNewMovies;
    [ObservableProperty] private bool _hasMoreNewSeries;
    [ObservableProperty] private bool _hasMoreNewBooks;

    [ObservableProperty] private bool _hasPopularBooks;
    [ObservableProperty] private bool _hasPopularMovies;
    [ObservableProperty] private bool _hasPopularSeries;
    [ObservableProperty] private bool _hasNewBooks;
    [ObservableProperty] private bool _hasNewMovies;
    [ObservableProperty] private bool _hasNewSeries;
    [ObservableProperty] private bool _hasRecommended;

    public bool HasHeroImage => HeroImage is not null;

    public string ProfileName => string.IsNullOrWhiteSpace(profileService.Current.Name) ? LocalizationService.Instance.T("common.reader") : profileService.Current.Name;
    public string Initial => ProfileName.Length > 0 ? ProfileName[..1].ToUpperInvariant() : "R";
    public string GreetingLine => string.Format(LocalizationService.Instance.T("home.greetingLine"), Greeting, ProfileName);

    public ObservableCollection<BookCardViewModel> PopularBooks { get; } = [];
    public ObservableCollection<MovieCardViewModel> PopularMovies { get; } = [];
    public ObservableCollection<MovieCardViewModel> PopularSeries { get; } = [];
    public ObservableCollection<MovieCardViewModel> NewMovies { get; } = [];
    public ObservableCollection<MovieCardViewModel> NewSeries { get; } = [];
    public ObservableCollection<BookCardViewModel> NewBooks { get; } = [];
    public ObservableCollection<BookCardViewModel> RecommendedBooks { get; } = [];
    public ObservableCollection<MovieCardViewModel> RecommendedMovies { get; } = [];

    /// <summary>Mixed strip shown under “Your taste”; filtered by the pill buttons.</summary>
    public ObservableCollection<object> TasteItems { get; } = [];
    public bool HasTasteItems => TasteItems.Count > 0;
    public bool IsTasteEmpty => TasteItems.Count == 0;
    public bool IsTasteAll => _tasteFilter == "All";
    public bool IsTasteBooks => _tasteFilter == "Books";
    public bool IsTasteFilms => _tasteFilter == "Films";
    public bool IsTasteSeries => _tasteFilter == "Series";

    /// <summary>Shelf visibility follows the taste filter: "Все" shows every type shelf.</summary>
    public bool IsTasteAllOrBooks => _tasteFilter is "All" or "Books";
    public bool IsTasteAllOrFilms => _tasteFilter is "All" or "Films";
    public bool IsTasteAllOrSeries => _tasteFilter is "All" or "Series";

    partial void OnHeroImageChanged(Bitmap? value) => OnPropertyChanged(nameof(HasHeroImage));

    public override async Task OnNavigatedToAsync()
    {
        UpdateGreeting();
        CatalogueNote = LocalizationService.Instance.T("home.catalogueNote");
        await LoadAsync();
        RefreshProfile();
    }

    protected override void OnLocaleChanged()
    {
        UpdateGreeting();
        CatalogueNote = LocalizationService.Instance.T("home.catalogueNote");
        ErrorMessage = string.Empty;
        OnPropertyChanged(nameof(GreetingLine));
        OnPropertyChanged(nameof(ProfileName));
        OnPropertyChanged(nameof(Initial));
    }

    [RelayCommand]
    private Task BrowseBooksAsync() => navigation.NavigateAsync(PageKey.Books);

    [RelayCommand]
    private Task BrowseMoviesAsync() => navigation.NavigateAsync(PageKey.Movies);

    [RelayCommand]
    private Task BrowseSeriesAsync() => navigation.NavigateAsync(PageKey.Series);

    [RelayCommand]
    private Task OpenMyLibraryAsync() => navigation.NavigateAsync(PageKey.Library);

    [RelayCommand]
    private Task OpenSettingsAsync() => navigation.NavigateAsync(PageKey.Settings);

    [RelayCommand]
    private void SetTasteFilter(string? filter)
    {
        _tasteFilter = filter is "Books" or "Films" or "Series" ? filter : "All";
        OnPropertyChanged(nameof(IsTasteAll));
        OnPropertyChanged(nameof(IsTasteBooks));
        OnPropertyChanged(nameof(IsTasteFilms));
        OnPropertyChanged(nameof(IsTasteSeries));
        OnPropertyChanged(nameof(IsTasteAllOrBooks));
        OnPropertyChanged(nameof(IsTasteAllOrFilms));
        OnPropertyChanged(nameof(IsTasteAllOrSeries));
        RebuildTaste();
    }

    [RelayCommand]
    private Task BrowseAllTasteAsync() => navigation.NavigateAsync(PageKey.Books);

    public void RefreshProfile()
    {
        OnPropertyChanged(nameof(ProfileName));
        OnPropertyChanged(nameof(Initial));
        OnPropertyChanged(nameof(GreetingLine));
    }

    private void UpdateGreeting()
    {
        int hour = DateTime.Now.Hour;
        Greeting = hour < 12 ? LocalizationService.Instance.T("home.greeting.morning") : hour < 18 ? LocalizationService.Instance.T("home.greeting.afternoon") : LocalizationService.Instance.T("home.greeting.evening");
        OnPropertyChanged(nameof(GreetingLine));
    }

    private async Task LoadAsync()
    {
        IsBusy = true;
        ClearError();
        try
        {
            var stateTask = userState.LoadLibrarySnapshotAsync();
            var statsTask = profiles.GetStatisticsAsync();
            await Task.WhenAll(stateTask, statsTask);
            var state = await stateTask;
            var stats = await statsTask;

            PopularBooks.Clear();
            foreach (var book in await books.GetPopularAsync(PopularBooksCount))
                PopularBooks.Add(cards.CreateBook(book, state));

            PopularMovies.Clear();
            foreach (var movie in await movies.GetPopularAsync(PopularMoviesCount))
                PopularMovies.Add(cards.CreateMovie(movie, state));

            PopularSeries.Clear();
            foreach (var series in await movies.GetPopularSeriesAsync(PopularSeriesCount))
                PopularSeries.Add(cards.CreateMovie(series, state));

            NewMovies.Clear();
            foreach (var movie in await movies.GetRecentlyAddedAsync(NewMoviesCount))
                NewMovies.Add(cards.CreateMovie(movie, state));

            NewSeries.Clear();
            foreach (var series in await movies.GetNewSeriesAsync(NewSeriesCount))
                NewSeries.Add(cards.CreateMovie(series, state));

            NewBooks.Clear();
            foreach (var book in await books.GetRecentlyAddedAsync(NewBooksCount))
                NewBooks.Add(cards.CreateBook(book, state));

            RecommendedBooks.Clear();
            RecommendedMovies.Clear();
            var libraryBooks = await library.GetAllAsync(ContentType.Book);
            var libraryMovies = await library.GetAllAsync(ContentType.Movie);
            var excludedBookIds = libraryBooks.Select(l => l.ContentId)
                .Concat(PopularBooks.Select(c => c.Id)).ToHashSet();
            var excludedMovieIds = libraryMovies.Select(l => l.ContentId)
                .Concat(PopularMovies.Select(c => c.Id)).ToHashSet();

            var recommendedBooks = await books.GetRecommendationsAsync(stats.FavoriteGenres, excludedBookIds, 8);
            foreach (var book in recommendedBooks) RecommendedBooks.Add(cards.CreateBook(book, state));

            var recommendedMovies = await movies.GetRecommendationsAsync(stats.FavoriteGenres, excludedMovieIds, 8);
            foreach (var movie in recommendedMovies) RecommendedMovies.Add(cards.CreateMovie(movie, state));

            IsFreshProfile = stats.LibraryBooks + stats.LibraryMovies == 0;

            HasMoreBooks = PopularBooks.Count < PopularBooksCount;
            HasMoreMovies = PopularMovies.Count < PopularMoviesCount;
            HasMoreSeries = PopularSeries.Count < PopularSeriesCount;
            HasMoreNewMovies = NewMovies.Count < NewMoviesCount;
            HasMoreNewSeries = NewSeries.Count < NewSeriesCount;
            HasMoreNewBooks = NewBooks.Count < NewBooksCount;

            HasPopularBooks = PopularBooks.Count > 0;
            HasPopularMovies = PopularMovies.Count > 0;
            HasPopularSeries = PopularSeries.Count > 0;
            HasNewBooks = NewBooks.Count > 0;
            HasNewMovies = NewMovies.Count > 0;
            HasNewSeries = NewSeries.Count > 0;
            HasRecommended = RecommendedBooks.Count > 0;

            _tasteBooks.Clear();
            _tasteBooks.AddRange(RecommendedBooks.Count > 0 ? RecommendedBooks : PopularBooks);
            _tasteFilms.Clear();
            _tasteFilms.AddRange(RecommendedMovies.Count > 0 ? RecommendedMovies : PopularMovies);
            _tasteSeries.Clear();
            _tasteSeries.AddRange(PopularSeries.Count > 0 ? PopularSeries : NewSeries);
            RebuildTaste();

            HeroImage = PopularBooks.FirstOrDefault()?.CoverImage ?? PopularMovies.FirstOrDefault()?.PosterImage;
        }
        catch (Exception ex)
        {
            Logger.Log($"Home load failed: {ex}");
            ErrorMessage = LocalizationService.Instance.T("home.loadFailed");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void RebuildTaste()
    {
        TasteItems.Clear();
        IEnumerable<object> source = _tasteFilter switch
        {
            "Books" => _tasteBooks,
            "Films" => _tasteFilms,
            "Series" => _tasteSeries,
            _ => InterleaveTaste()
        };

        foreach (var item in source.Take(5))
            TasteItems.Add(item);

        OnPropertyChanged(nameof(HasTasteItems));
        OnPropertyChanged(nameof(IsTasteEmpty));
    }

    private IEnumerable<object> InterleaveTaste()
    {
        int max = Math.Max(_tasteBooks.Count, Math.Max(_tasteFilms.Count, _tasteSeries.Count));
        for (int i = 0; i < max; i++)
        {
            if (i < _tasteBooks.Count) yield return _tasteBooks[i];
            if (i < _tasteFilms.Count) yield return _tasteFilms[i];
            if (i < _tasteSeries.Count) yield return _tasteSeries[i];
        }
    }

    [RelayCommand]
    private async Task LoadMoreBooksAsync() { PopularBooksCount += 10; await LoadAsync(); }

    [RelayCommand]
    private async Task LoadMoreMoviesAsync() { PopularMoviesCount += 10; await LoadAsync(); }

    [RelayCommand]
    private async Task LoadMoreSeriesAsync() { PopularSeriesCount += 10; await LoadAsync(); }

    [RelayCommand]
    private async Task LoadMoreNewMoviesAsync() { NewMoviesCount += 10; await LoadAsync(); }

    [RelayCommand]
    private async Task LoadMoreNewSeriesAsync() { NewSeriesCount += 10; await LoadAsync(); }

    [RelayCommand]
    private async Task LoadMoreNewBooksAsync() { NewBooksCount += 10; await LoadAsync(); }
}
