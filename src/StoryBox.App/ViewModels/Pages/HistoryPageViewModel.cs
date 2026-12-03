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

public sealed class HistoryRowViewModel
{
    public HistoryRowViewModel(Book book, ReadingHistory history, Bitmap? cover)
    {
        Type = ContentType.Book;
        ContentId = book.Id;
        Title = book.Title;
        Creator = string.Format(LocalizationService.Instance.T("history.by"), book.Author);
        Meta = $"{book.YearText} · {book.Genre}";
        Cover = cover;
        ProgressPercent = Math.Clamp(history.ProgressPercent, 0, 100);
        ProgressLine = string.Format(LocalizationService.Instance.T("history.pageOf"),
            history.LastPage, Math.Max(1, history.TotalPages), history.ProgressPercent.ToString("0"));
        LastOpened = history.LastOpened;
        CoverPath = book.CoverPath;
    }

    public HistoryRowViewModel(Movie movie, WatchingHistory history, Bitmap? cover)
    {
        Type = movie.IsSeries ? ContentType.Series : ContentType.Movie;
        ContentId = movie.Id;
        Title = movie.Title;
        Creator = string.Format(LocalizationService.Instance.T("history.directedBy"), movie.Director);
        Meta = $"{movie.YearText} · {movie.Genre} · {movie.RuntimeText}";
        Cover = cover;
        ProgressPercent = Math.Clamp(history.ProgressPercent, 0, 100);
        ProgressLine = string.Format(LocalizationService.Instance.T("history.watchedAmount"),
            TimeSpan.FromSeconds(history.LastPosition).ToString(@"hh\:mm\:ss"),
            history.ProgressPercent.ToString("0"));
        LastOpened = history.LastWatched;
        CoverPath = movie.PosterPath;
    }

    public ContentType Type { get; }
    public int ContentId { get; }
    public string Title { get; }
    public string Creator { get; }
    public string Meta { get; }
    public Bitmap? Cover { get; }
    public string? CoverPath { get; }
    public bool HasCover => Cover is not null;
    public double ProgressPercent { get; }
    public string ProgressLine { get; }
    public DateTime LastOpened { get; }
    public bool IsBook => Type == ContentType.Book;
    public bool IsSeries => Type == ContentType.Series;
    public string TypeLabel => IsBook
        ? LocalizationService.Instance.T("history.typeBook")
        : LocalizationService.Instance.T("history.typeFilm");
    public string Initial => Title.Length > 0 ? Title[..1].ToUpperInvariant() : "H";
    public string LastOpenedText => LastOpened.ToLocalTime().ToString("dd MMM yyyy · HH:mm");
    public string ActionLabel => IsBook
        ? LocalizationService.Instance.T("history.continueReading")
        : LocalizationService.Instance.T("history.continueWatching");
    public string SearchText => $"{Title} {Creator} {Meta}";
}

public sealed partial class HistoryPageViewModel : PageViewModel, IContextSearchPage
{
    private readonly IProgressRepository _progress;
    private readonly IImageService _images;
    private readonly INavigationService _navigation;
    private readonly IDialogService _dialogs;
    private readonly IToastService _toast;
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(320) };
    private CancellationTokenSource? _loadCts;

    public HistoryPageViewModel(
        IProgressRepository progress,
        IImageService images,
        INavigationService navigation,
        IDialogService dialogs,
        IToastService toast,
        IAppLogger logger) : base(logger)
    {
        _progress = progress;
        _images = images;
        _navigation = navigation;
        _dialogs = dialogs;
        _toast = toast;
        KindOptions =
        [
            new LocalizedOption("All", "common.all"),
            new LocalizedOption("Books", "common.books"),
            new LocalizedOption("Films", "common.films")
        ];
        RangeOptions =
        [
            new LocalizedOption("All", "history.allTime"),
            new LocalizedOption("7", "history.last7"),
            new LocalizedOption("30", "history.last30"),
            new LocalizedOption("90", "history.last90")
        ];
        _selectedKind = KindOptions[0];
        _selectedRange = RangeOptions[0];
        _debounce.Tick += async (_, _) =>
        {
            _debounce.Stop();
            await LoadAsync();
        };
    }

    public override string Title => LocalizationService.Instance.T("page.history");

    public ObservableCollection<HistoryRowViewModel> Items { get; } = [];
    public IReadOnlyList<LocalizedOption> KindOptions { get; }
    public IReadOnlyList<LocalizedOption> RangeOptions { get; }

    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private LocalizedOption? _selectedKind;
    [ObservableProperty] private LocalizedOption? _selectedRange;
    [ObservableProperty] private bool _hasItems;
    [ObservableProperty] private int _bookCount;
    [ObservableProperty] private int _movieCount;
    [ObservableProperty] private string _resultText = string.Empty;
    [ObservableProperty] private bool _isFilterOpen;

    partial void OnSearchQueryChanged(string value)
    {
        _debounce.Stop();
        _debounce.Start();
    }
    partial void OnSelectedKindChanged(LocalizedOption? value) => _ = LoadAsync();
    partial void OnSelectedRangeChanged(LocalizedOption? value) => _ = LoadAsync();

    protected override void OnLocaleChanged()
    {
        foreach (var option in KindOptions) option.RefreshLabel();
        foreach (var option in RangeOptions) option.RefreshLabel();
        _ = LoadAsync();
    }

    public override async Task OnNavigatedToAsync() => await LoadAsync();

    public override Task OnNavigatedFromAsync()
    {
        _loadCts?.Cancel();
        _debounce.Stop();
        return Task.CompletedTask;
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
            DateTime? since = SelectedRange?.Value switch
            {
                "7" => DateTime.UtcNow.AddDays(-7),
                "30" => DateTime.UtcNow.AddDays(-30),
                "90" => DateTime.UtcNow.AddDays(-90),
                _ => null
            };

            var readingTask = _progress.GetReadingHistoryAsync(since, cts.Token);
            var watchingTask = _progress.GetWatchingHistoryAsync(since, cts.Token);
            await Task.WhenAll(readingTask, watchingTask);
            if (cts.IsCancellationRequested) return;

            var rows = new List<HistoryRowViewModel>();
            foreach (var display in await readingTask)
                rows.Add(new HistoryRowViewModel(display.Book, display.History, _images.Load(display.Book.CoverPath)));
            foreach (var display in await watchingTask)
                if (!display.Movie.IsSeries && display.Movie.SeriesId is null)
                    rows.Add(new HistoryRowViewModel(display.Movie, display.History, _images.Load(display.Movie.PosterPath)));

            BookCount = rows.Count(r => r.IsBook);
            MovieCount = rows.Count(r => !r.IsBook);

            IEnumerable<HistoryRowViewModel> filtered = rows.OrderByDescending(r => r.LastOpened);
            string kind = SelectedKind?.Value ?? "All";
            if (kind == "Books") filtered = filtered.Where(r => r.IsBook);
            else if (kind == "Films") filtered = filtered.Where(r => !r.IsBook);
            string query = SearchQuery.Trim();
            if (query.Length > 0)
                filtered = filtered.Where(r => r.SearchText.Contains(query, StringComparison.OrdinalIgnoreCase));

            Items.Clear();
            foreach (var row in filtered) Items.Add(row);
            HasItems = Items.Count > 0;
            ResultText = Items.Count == 1
                ? LocalizationService.Instance.T("history.resultOne")
                : string.Format(LocalizationService.Instance.T("history.resultMany"), Items.Count);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Logger.Log($"History load failed: {ex}");
            ErrorMessage = LocalizationService.Instance.T("history.loadFailed");
            Items.Clear();
            HasItems = false;
        }
        finally
        {
            if (ReferenceEquals(_loadCts, cts)) IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task OpenAsync(HistoryRowViewModel? row)
    {
        if (row is null) return;
        if (row.IsBook) await _navigation.OpenReaderAsync(row.ContentId);
        else await _navigation.OpenMovieAsync(row.ContentId);
    }

    [RelayCommand]
    private async Task ClearHistoryAsync()
    {
        if (!await _dialogs.ConfirmAsync(
                LocalizationService.Instance.T("history.clearTitle"),
                LocalizationService.Instance.T("history.clearConfirm"),
                LocalizationService.Instance.T("history.clear"), danger: true)) return;
        try
        {
            await _progress.ClearAllHistoryAsync();
            Items.Clear();
            HasItems = false;
            BookCount = 0;
            MovieCount = 0;
            ResultText = LocalizationService.Instance.T("history.cleared");
            _toast.Show(LocalizationService.Instance.T("history.cleared"), ToastKind.Info);
        }
        catch (Exception ex)
        {
            Logger.Log($"History clear failed: {ex}");
            _toast.Show(LocalizationService.Instance.T("history.clearFailed"), ToastKind.Error);
        }
    }

    [RelayCommand]
    private void ToggleFilters() => IsFilterOpen = !IsFilterOpen;

    [RelayCommand]
    private async Task ClearFiltersAsync()
    {
        SearchQuery = string.Empty;
        SelectedKind = KindOptions[0];
        SelectedRange = RangeOptions[0];
        await LoadAsync();
    }

    [RelayCommand]
    private Task BrowseBooksAsync() => _navigation.NavigateAsync(PageKey.Books);

    [RelayCommand]
    private Task BrowseMoviesAsync() => _navigation.NavigateAsync(PageKey.Movies);
}
