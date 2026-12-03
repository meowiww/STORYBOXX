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

public sealed class BookmarkRowViewModel
{
    public BookmarkRowViewModel(BookmarkDisplay display, Bitmap? cover)
    {
        Display = display;
        Cover = cover;
    }

    public BookmarkDisplay Display { get; }
    public Bookmark Bookmark => Display.Bookmark;
    public string Title => Display.ContentTitle;
    public string Subtitle => Display.Subtitle;
    public Bitmap? Cover { get; }
    public bool HasCover => Cover is not null;
    public bool IsBook => Bookmark.ContentType == ContentType.Book;
    public bool IsMovie => Bookmark.ContentType == ContentType.Movie;
    public bool IsSeries => Bookmark.ContentType == ContentType.Series;
    public string TypeLabel => IsBook
        ? LocalizationService.Instance.T("bookmarks.typeBook")
        : LocalizationService.Instance.T("bookmarks.typeFilm");
    public string Initial => Display.ContentTitle.Length > 0 ? Display.ContentTitle[..1].ToUpperInvariant() : "B";
    public string PositionText => IsBook
        ? string.Format(LocalizationService.Instance.T("bookmarks.pagePosition"), Bookmark.Position.ToString("0"))
        : TimeSpan.FromSeconds(Math.Max(0, Bookmark.Position)).ToString(@"hh\:mm\:ss");
    public string DateText => Bookmark.CreatedAt.ToLocalTime().ToString("dd MMM yyyy · HH:mm");
    public string SearchText => $"{Display.ContentTitle} {Display.Subtitle} {Bookmark.Title}";
}

public sealed partial class BookmarksPageViewModel : PageViewModel, IContextSearchPage
{
    private readonly IBookmarkRepository _bookmarks;
    private readonly IImageService _images;
    private readonly INavigationService _navigation;
    private readonly IDialogService _dialogs;
    private readonly IToastService _toast;
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(320) };
    private CancellationTokenSource? _loadCts;

    public BookmarksPageViewModel(
        IBookmarkRepository bookmarks,
        IImageService images,
        INavigationService navigation,
        IDialogService dialogs,
        IToastService toast,
        IAppLogger logger) : base(logger)
    {
        _bookmarks = bookmarks;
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
        _selectedKind = KindOptions[0];
        _debounce.Tick += async (_, _) =>
        {
            _debounce.Stop();
            await LoadAsync();
        };
    }

    public override string Title => LocalizationService.Instance.T("page.bookmarks");

    public ObservableCollection<BookmarkRowViewModel> Items { get; } = [];
    public IReadOnlyList<LocalizedOption> KindOptions { get; }

    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private LocalizedOption? _selectedKind;
    [ObservableProperty] private bool _hasItems;
    [ObservableProperty] private int _bookmarkCount;
    [ObservableProperty] private int _bookCount;
    [ObservableProperty] private int _movieCount;
    [ObservableProperty] private string _resultText = string.Empty;
    [ObservableProperty] private bool _isFilterOpen;

    partial void OnSearchQueryChanged(string value) => RestartDebounce();
    partial void OnSelectedKindChanged(LocalizedOption? value) => _ = LoadAsync();

    protected override void OnLocaleChanged()
    {
        foreach (var option in KindOptions) option.RefreshLabel();
        _ = LoadAsync();
    }

    private void RestartDebounce()
    {
        _debounce.Stop();
        _debounce.Start();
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
            var bookTask = _bookmarks.GetDisplayAsync(ContentType.Book, cts.Token);
            var movieTask = _bookmarks.GetDisplayAsync(ContentType.Movie, cts.Token);
            await Task.WhenAll(bookTask, movieTask);
            if (cts.IsCancellationRequested) return;

            var all = (await bookTask).Concat(await movieTask)
                .OrderByDescending(d => d.Bookmark.CreatedAt)
                .ToList();
            BookCount = all.Count(d => d.Bookmark.ContentType == ContentType.Book);
            MovieCount = all.Count(d => d.Bookmark.ContentType == ContentType.Movie);
            BookmarkCount = all.Count;

            string query = SearchQuery.Trim();
            IEnumerable<BookmarkDisplay> filtered = all;
            string kind = SelectedKind?.Value ?? "All";
            if (kind == "Books") filtered = filtered.Where(d => d.Bookmark.ContentType == ContentType.Book);
            else if (kind == "Films") filtered = filtered.Where(d => d.Bookmark.ContentType != ContentType.Book);
            if (query.Length > 0)
                filtered = filtered.Where(d =>
                    d.ContentTitle.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    d.Subtitle.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    d.Bookmark.Title.Contains(query, StringComparison.OrdinalIgnoreCase));

            Items.Clear();
            foreach (var display in filtered)
                Items.Add(new BookmarkRowViewModel(display, _images.Load(display.CoverPath)));
            HasItems = Items.Count > 0;
            ResultText = Items.Count == 1
                ? LocalizationService.Instance.T("bookmarks.resultOne")
                : string.Format(LocalizationService.Instance.T("bookmarks.resultMany"), Items.Count);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Logger.Log($"Bookmarks load failed: {ex}");
            ErrorMessage = LocalizationService.Instance.T("bookmarks.loadFailed");
            Items.Clear();
            HasItems = false;
        }
        finally
        {
            if (ReferenceEquals(_loadCts, cts)) IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task OpenAsync(BookmarkRowViewModel? row)
    {
        if (row is null) return;
        if (row.IsBook)
            await _navigation.OpenReaderAsync(row.Bookmark.ContentId, Math.Max(1, (int)Math.Round(row.Bookmark.Position)));
        else
            await _navigation.OpenPlayerAsync(row.Bookmark.ContentId, Math.Max(0, row.Bookmark.Position));
    }

    [RelayCommand]
    private async Task DeleteAsync(BookmarkRowViewModel? row)
    {
        if (row is null) return;
        if (!await _dialogs.ConfirmAsync(
                LocalizationService.Instance.T("bookmarks.deleteTitle"),
                string.Format(LocalizationService.Instance.T("bookmarks.deleteConfirm"), row.Bookmark.Title, row.Title),
                LocalizationService.Instance.T("common.delete"), danger: true)) return;
        try
        {
            await _bookmarks.DeleteAsync(row.Bookmark.Id);
            Items.Remove(row);
            BookmarkCount = Math.Max(0, BookmarkCount - 1);
            if (row.IsBook) BookCount = Math.Max(0, BookCount - 1);
            else MovieCount = Math.Max(0, MovieCount - 1);
            HasItems = Items.Count > 0;
            ResultText = Items.Count == 1
                ? LocalizationService.Instance.T("bookmarks.resultOne")
                : string.Format(LocalizationService.Instance.T("bookmarks.resultMany"), Items.Count);
            _toast.Show(LocalizationService.Instance.T("bookmarks.deleted"), ToastKind.Info);
        }
        catch (Exception ex)
        {
            Logger.Log($"Bookmark delete failed: {ex}");
            _toast.Show(LocalizationService.Instance.T("bookmarks.deleteFailed"), ToastKind.Error);
        }
    }

    [RelayCommand]
    private void ToggleFilters() => IsFilterOpen = !IsFilterOpen;

    [RelayCommand]
    private async Task ClearFiltersAsync()
    {
        SearchQuery = string.Empty;
        SelectedKind = KindOptions[0];
        await LoadAsync();
    }

    [RelayCommand]
    private Task BrowseBooksAsync() => _navigation.NavigateAsync(PageKey.Books);

    [RelayCommand]
    private Task BrowseMoviesAsync() => _navigation.NavigateAsync(PageKey.Movies);
}
