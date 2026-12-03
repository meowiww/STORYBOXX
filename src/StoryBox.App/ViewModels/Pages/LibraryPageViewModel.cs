using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StoryBox.Data;
using StoryBox.Localization;
using StoryBox.Models;
using StoryBox.Repositories;
using StoryBox.Services;

namespace StoryBox.ViewModels.Pages;

public sealed class StatusOption
{
    public StatusOption(string value) => Value = value;

    public string Value { get; }
    public string Label => LibraryStatuses.Label(Value);
}

public sealed partial class LibraryCategory : ObservableObject
{
    public LibraryCategory(string key, string locKey)
    {
        Key = key;
        LocKey = locKey;
        _label = LocalizationService.Instance.T(locKey);
    }

    public string Key { get; }
    public string LocKey { get; }

    [ObservableProperty] private string _label;
    [ObservableProperty] private bool _isSelected;

    public void RefreshLabel() => Label = LocalizationService.Instance.T(LocKey);
}

public sealed partial class LibraryRowViewModel : ObservableObject
{
    private readonly Func<LibraryRowViewModel, string, Task> _statusChanged;

    public LibraryRowViewModel(
        LibraryItem item, ContentType type, int contentId, string title, string creator,
        string meta, string? coverPath, Bitmap? cover, double progressPercent, string progressLine,
        IReadOnlyList<StatusOption> statusOptions, bool isFavorite, Func<LibraryRowViewModel, string, Task> statusChanged)
    {
        Item = item;
        Type = type;
        ContentId = contentId;
        Title = title;
        Creator = creator;
        Meta = meta;
        CoverPath = coverPath;
        CoverImage = cover;
        ProgressPercent = progressPercent;
        ProgressLine = progressLine;
        HasProgress = progressPercent > 0;
        StatusOptions = statusOptions;
        IsFavorite = isFavorite;
        _status = item.Status;
        _selectedStatus = statusOptions.FirstOrDefault(o =>
            string.Equals(o.Value, item.Status, StringComparison.OrdinalIgnoreCase));
        _statusChanged = statusChanged;
    }

    public LibraryItem Item { get; }
    public ContentType Type { get; }
    public int ContentId { get; }
    public string Title { get; }
    public string Creator { get; }
    public string Meta { get; }
    public string? CoverPath { get; }
    public Bitmap? CoverImage { get; }
    public bool HasCover => CoverImage is not null;
    public double ProgressPercent { get; }
    public string ProgressLine { get; }
    public bool HasProgress { get; }
    public IReadOnlyList<StatusOption> StatusOptions { get; }
    public bool IsFavorite { get; }
    public bool IsBook => Type == ContentType.Book;
    public bool IsMovie => Type == ContentType.Movie;
    public bool IsSeries => Type == ContentType.Series;
    public string TypeLabel => IsBook
        ? LocalizationService.Instance.T("library.typeBook")
        : IsSeries
            ? LocalizationService.Instance.T("library.typeSeries")
            : LocalizationService.Instance.T("library.typeFilm");
    public string Initial => Title.Length > 0 ? Title[..1].ToUpperInvariant() : "S";
    public string AddedText => string.Format(
        LocalizationService.Instance.T("library.addedOn"),
        Item.DateAdded.ToLocalTime().ToString("dd MMM yyyy"));

    [ObservableProperty] private string _status;
    [ObservableProperty] private StatusOption? _selectedStatus;

    partial void OnSelectedStatusChanged(StatusOption? value)
    {
        if (value is null || string.Equals(value.Value, _status, StringComparison.Ordinal)) return;
        _status = value.Value;
        OnPropertyChanged(nameof(Status));
        _ = _statusChanged(this, value.Value);
    }
}

public sealed partial class LibraryPageViewModel : PageViewModel, IContextSearchPage
{
    private static readonly (string Key, string LocKey)[] CategoryDefinitions =
    [
        ("All", "library.catAll"),
        ("Reading", "library.catReading"),
        ("CompletedBooks", "library.catCompletedBooks"),
        ("WantToRead", "library.catWantToRead"),
        ("Watching", "library.catWatching"),
        ("CompletedMovies", "library.catCompletedMovies"),
        ("Favorites", "library.catFavorites")
    ];

    private readonly ILibraryRepository _library;
    private readonly IBookRepository _books;
    private readonly IMovieRepository _movies;
    private readonly INoteRepository _notesRepo;
    private readonly IProgressRepository _progress;
    private readonly INavigationService _navigation;
    private readonly IDialogService _dialogs;
    private readonly IImageService _images;
    private readonly IToastService _toast;
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(340) };
    private CancellationTokenSource? _loadCts;
    private bool _suppressReload;

    public LibraryPageViewModel(
        ILibraryRepository library,
        IBookRepository books,
        IMovieRepository movies,
        INoteRepository notesRepo,
        IProgressRepository progress,
        INavigationService navigation,
        IDialogService dialogs,
        IImageService images,
        IToastService toast,
        IAppLogger logger) : base(logger)
    {
        _library = library;
        _books = books;
        _movies = movies;
        _notesRepo = notesRepo;
        _progress = progress;
        _navigation = navigation;
        _dialogs = dialogs;
        _images = images;
        _toast = toast;

        foreach (var (key, locKey) in CategoryDefinitions)
            Categories.Add(new LibraryCategory(key, locKey));
        _selectedCategory = Categories[0];
        _selectedCategory.IsSelected = true;
        RebuildSortOptions();

        _debounce.Tick += async (_, _) =>
        {
            _debounce.Stop();
            await LoadAsync();
        };
    }

    public override string Title => LocalizationService.Instance.T("page.library");

    public ObservableCollection<LibraryRowViewModel> Items { get; } = [];
    public ObservableCollection<NoteDisplay> Notes { get; } = [];
    public ObservableCollection<LibraryCategory> Categories { get; } = [];

    private static readonly string[] SortKeys =
    [
        "library.sortRecently",
        "library.sortTitle",
        "library.sortStatus",
        "library.sortProgress"
    ];

    public ObservableCollection<string> SortOptions { get; } = [];

    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private LibraryCategory? _selectedCategory;
    [ObservableProperty] private string _selectedSort = LocalizationService.Instance.T("library.sortRecently");
    [ObservableProperty] private bool _hasItems;
    [ObservableProperty] private bool _hasNotes;
    [ObservableProperty] private int _bookCount;
    [ObservableProperty] private int _movieCount;
    [ObservableProperty] private int _seriesCount;
    [ObservableProperty] private int _noteCount;
    [ObservableProperty] private string _resultText = string.Empty;
    [ObservableProperty] private bool _isFilterOpen;
    [ObservableProperty] private bool _showNotesOnly;
    [ObservableProperty] private string _notesStatus = string.Empty;

    partial void OnSearchQueryChanged(string value) => ScheduleReload();
    partial void OnSelectedCategoryChanged(LibraryCategory? value)
    {
        foreach (var category in Categories) category.IsSelected = ReferenceEquals(category, value);
        ScheduleReload();
    }
    partial void OnSelectedSortChanged(string value) => ScheduleReload();

    public override async Task OnNavigatedToAsync() => await LoadAsync();

    public override Task OnNavigatedFromAsync()
    {
        _loadCts?.Cancel();
        _debounce.Stop();
        return Task.CompletedTask;
    }

    protected override void OnLocaleChanged()
    {
        foreach (var category in Categories) category.RefreshLabel();
        RebuildSortOptions();
        _ = LoadAsync();
    }

    private void RebuildSortOptions()
    {
        int index = Math.Max(0, SortOptions.IndexOf(SelectedSort));
        _suppressReload = true;
        try
        {
            SortOptions.Clear();
            foreach (var key in SortKeys) SortOptions.Add(LocalizationService.Instance.T(key));
            SelectedSort = SortOptions[Math.Min(index, SortOptions.Count - 1)];
        }
        finally
        {
            _suppressReload = false;
        }
    }

    private void ScheduleReload()
    {
        if (_suppressReload) return;
        _debounce.Stop();
        _debounce.Start();
    }

    private static bool MatchesCategory(LibraryRowViewModel row, string key) => key switch
    {
        "Reading" => row.IsBook && row.Status == LibraryStatuses.CurrentlyReading,
        "CompletedBooks" => row.IsBook && row.Status == LibraryStatuses.Finished,
        "WantToRead" => row.IsBook && row.Status == LibraryStatuses.WantToRead,
        "Watching" => row.IsMovie && row.Status == LibraryStatuses.CurrentlyWatching,
        "CompletedMovies" => row.IsMovie && row.Status == LibraryStatuses.Watched,
        "Favorites" => row.IsFavorite,
        _ => true
    };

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
            var libraryTask = _library.GetAllAsync(cts.Token);
            var notesTask = _notesRepo.GetAllAsync(string.IsNullOrWhiteSpace(SearchQuery) ? null : SearchQuery.Trim(), cts.Token);
            var booksProgressTask = _progress.GetReadingHistoryAsync(null, cts.Token);
            var moviesProgressTask = _progress.GetWatchingHistoryAsync(null, cts.Token);
            await Task.WhenAll(libraryTask, notesTask, booksProgressTask, moviesProgressTask);
            if (cts.IsCancellationRequested) return;

            var library = (await libraryTask).Where(l => l.ContentType != ContentType.Series).ToList();
            var bookProgress = (await booksProgressTask)
                .GroupBy(p => p.Book.Id).ToDictionary(g => g.Key, g => g.First().History);
            var movieProgress = (await moviesProgressTask)
                .GroupBy(p => p.Movie.Id).ToDictionary(g => g.Key, g => g.First().History);

            var bookIds = library.Where(l => l.ContentType == ContentType.Book).Select(l => l.ContentId).ToList();
            var movieIds = library.Where(l => l.ContentType == ContentType.Movie).Select(l => l.ContentId).ToList();
            var booksTask = _books.GetByIdsAsync(bookIds, cts.Token);
            var moviesTask = _movies.GetByIdsAsync(movieIds.Distinct(), cts.Token);
            var bookFavTask = _library.GetFavoriteIdsAsync(ContentType.Book, cts.Token);
            var movieFavTask = _library.GetFavoriteIdsAsync(ContentType.Movie, cts.Token);
            await Task.WhenAll(booksTask, moviesTask, bookFavTask, movieFavTask);

            var books = (await booksTask).ToDictionary(b => b.Id);
            var movies = (await moviesTask).ToDictionary(m => m.Id);
            var bookFavorites = await bookFavTask;
            var movieFavorites = await movieFavTask;

            var rows = new List<LibraryRowViewModel>();
            foreach (var item in library)
            {
                if (item.ContentType == ContentType.Book && books.TryGetValue(item.ContentId, out var book))
                {
                    bookProgress.TryGetValue(book.Id, out var history);
                    rows.Add(new LibraryRowViewModel(item, ContentType.Book, book.Id, book.Title,
                        string.Format(LocalizationService.Instance.T("library.by"), book.Author),
                        $"{book.YearText} · {book.Genre} · {book.TextFormat}",
                        book.CoverPath, _images.Load(book.CoverPath),
                        history?.ProgressPercent ?? 0,
                        history is null ? string.Empty : string.Format(LocalizationService.Instance.T("library.pageOf"),
                            history.LastPage, Math.Max(1, history.TotalPages), history.ProgressPercent.ToString("0")),
                        LibraryStatuses.ForDisplay(ContentType.Book, item.Status)
                            .Select(s => new StatusOption(s)).ToList(),
                        bookFavorites.Contains(book.Id), SaveStatusAsync));
                }
                else if (item.ContentType == ContentType.Movie
                         && movies.TryGetValue(item.ContentId, out var movie)
                         && !movie.IsSeries && movie.SeriesId is null)
                {
                    movieProgress.TryGetValue(movie.Id, out var history);
                    string meta = $"{movie.YearText} · {movie.Genre} · {movie.RuntimeText}";
                    rows.Add(new LibraryRowViewModel(item, ContentType.Movie, movie.Id, movie.Title,
                        string.Format(LocalizationService.Instance.T("library.directedBy"), movie.Director),
                        meta,
                        movie.PosterPath, _images.Load(movie.PosterPath),
                        history?.ProgressPercent ?? 0,
                        history is null ? string.Empty : string.Format(LocalizationService.Instance.T("library.watchedAmount"),
                            TimeSpan.FromSeconds(history.LastPosition).ToString(@"hh\:mm\:ss"),
                            history.ProgressPercent.ToString("0")),
                        LibraryStatuses.ForDisplay(ContentType.Movie, item.Status)
                            .Select(s => new StatusOption(s)).ToList(),
                        movieFavorites.Contains(movie.Id), SaveStatusAsync));
                }
            }

            string query = SearchQuery.Trim();
            string category = SelectedCategory?.Key ?? "All";
            if (category != "All")
                rows = rows.Where(r => MatchesCategory(r, category)).ToList();
            if (query.Length > 0)
                rows = rows.Where(r =>
                    r.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    r.Creator.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    r.Meta.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();

            string sortTitle = LocalizationService.Instance.T("library.sortTitle");
            string sortStatus = LocalizationService.Instance.T("library.sortStatus");
            string sortProgress = LocalizationService.Instance.T("library.sortProgress");
            rows = SelectedSort switch
            {
                var s when s == sortTitle => rows.OrderBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase).ToList(),
                var s when s == sortStatus => rows.OrderBy(r => r.Status).ThenBy(r => r.Title).ToList(),
                var s when s == sortProgress => rows.OrderByDescending(r => r.ProgressPercent).ToList(),
                _ => rows.OrderByDescending(r => r.Item.DateAdded).ToList()
            };

            Items.Clear();
            foreach (var row in rows) Items.Add(row);
            HasItems = Items.Count > 0;
            ResultText = Items.Count == 1
                ? LocalizationService.Instance.T("library.resultOne")
                : string.Format(LocalizationService.Instance.T("library.resultMany"), Items.Count);
            BookCount = library.Count(l => l.ContentType == ContentType.Book);
            MovieCount = library.Count(l => l.ContentType == ContentType.Movie
                && movies.TryGetValue(l.ContentId, out var countedMovie)
                && !countedMovie.IsSeries && countedMovie.SeriesId is null);
            SeriesCount = 0;

            Notes.Clear();
            foreach (var note in await notesTask) Notes.Add(note);
            NoteCount = Notes.Count;
            HasNotes = Notes.Count > 0;
            NotesStatus = Notes.Count == 0
                ? LocalizationService.Instance.T("library.notesEmpty")
                : Notes.Count == 1
                    ? LocalizationService.Instance.T("library.noteOne")
                    : string.Format(LocalizationService.Instance.T("library.noteMany"), Notes.Count);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Logger.Log($"Library load failed: {ex}");
            ErrorMessage = LocalizationService.Instance.T("library.loadFailed");
            Items.Clear();
            HasItems = false;
        }
        finally
        {
            if (ReferenceEquals(_loadCts, cts)) IsBusy = false;
        }
    }

    private async Task SaveStatusAsync(LibraryRowViewModel row, string status)
    {
        if (!LibraryStatuses.IsValid(row.Type, status)) return;
        try
        {
            await _library.SetStatusAsync(row.Item.Id, status);
            row.Item.Status = status;
            if (SelectedCategory?.Key is not ("All" or null) && !MatchesCategory(row, SelectedCategory.Key))
            {
                Items.Remove(row);
                HasItems = Items.Count > 0;
            }
        }
        catch (Exception ex)
        {
            Logger.Log($"Library status save failed: {ex}");
            _toast.Show(LocalizationService.Instance.T("library.statusFailed"), ToastKind.Error);
        }
    }

    [RelayCommand]
    private async Task OpenItemAsync(LibraryRowViewModel? row)
    {
        if (row is null) return;
        if (row.IsBook) await _navigation.OpenBookAsync(row.ContentId);
        else await _navigation.OpenMovieAsync(row.ContentId);
    }

    [RelayCommand]
    private async Task RemoveItemAsync(LibraryRowViewModel? row)
    {
        if (row is null) return;
        if (!await _dialogs.ConfirmAsync(
                LocalizationService.Instance.T("library.removeTitle"),
                string.Format(LocalizationService.Instance.T("library.removeConfirm"), row.Title),
                LocalizationService.Instance.T("library.remove"), danger: true)) return;
        try
        {
            await _library.RemoveAsync(row.Item.Id);
            Items.Remove(row);
            HasItems = Items.Count > 0;
            ResultText = Items.Count == 1
                ? LocalizationService.Instance.T("library.resultOne")
                : string.Format(LocalizationService.Instance.T("library.resultMany"), Items.Count);
            if (row.IsBook) BookCount = Math.Max(0, BookCount - 1);
            else if (row.IsSeries) SeriesCount = Math.Max(0, SeriesCount - 1);
            else MovieCount = Math.Max(0, MovieCount - 1);
            _toast.Show(LocalizationService.Instance.T("library.removed"), ToastKind.Info);
        }
        catch (Exception ex)
        {
            Logger.Log($"Library remove failed: {ex}");
            _toast.Show(LocalizationService.Instance.T("library.removeFailed"), ToastKind.Error);
        }
    }

    [RelayCommand]
    private async Task OpenNoteAsync(NoteDisplay? note)
    {
        if (note is null) return;
        await _navigation.OpenReaderAsync(note.Note.BookId, note.Note.PagePosition);
    }

    [RelayCommand]
    private async Task DeleteNoteAsync(NoteDisplay? note)
    {
        if (note is null) return;
        if (!await _dialogs.ConfirmAsync(
                LocalizationService.Instance.T("library.deleteNote"),
                LocalizationService.Instance.T("library.deleteNoteConfirm"),
                LocalizationService.Instance.T("common.delete"), danger: true)) return;
        try
        {
            await _notesRepo.DeleteAsync(note.Note.Id);
            Notes.Remove(note);
            NoteCount = Notes.Count;
            HasNotes = Notes.Count > 0;
            NotesStatus = Notes.Count == 0
                ? LocalizationService.Instance.T("library.notesEmpty")
                : Notes.Count == 1
                    ? LocalizationService.Instance.T("library.noteOne")
                    : string.Format(LocalizationService.Instance.T("library.noteMany"), Notes.Count);
            _toast.Show(LocalizationService.Instance.T("library.noteDeleted"), ToastKind.Info);
        }
        catch (Exception ex)
        {
            Logger.Log($"Note delete failed: {ex}");
            _toast.Show(LocalizationService.Instance.T("library.noteDeleteFailed"), ToastKind.Error);
        }
    }

    [RelayCommand]
    private void ToggleFilters() => IsFilterOpen = !IsFilterOpen;

    [RelayCommand]
    private void SelectCategory(LibraryCategory? category)
    {
        if (category is not null) SelectedCategory = category;
    }

    [RelayCommand]
    private void ShowNotes() => ShowNotesOnly = true;

    [RelayCommand]
    private void ShowShelf() => ShowNotesOnly = false;

    [RelayCommand]
    private async Task ClearFiltersAsync()
    {
        _suppressReload = true;
        try
        {
            SearchQuery = string.Empty;
            SelectedCategory = Categories.FirstOrDefault();
            SelectedSort = LocalizationService.Instance.T("library.sortRecently");
        }
        finally
        {
            _suppressReload = false;
        }
        await LoadAsync();
    }

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync();

    [RelayCommand]
    private Task BrowseBooksAsync() => _navigation.NavigateAsync(PageKey.Books);

    [RelayCommand]
    private Task BrowseMoviesAsync() => _navigation.NavigateAsync(PageKey.Movies);
}
