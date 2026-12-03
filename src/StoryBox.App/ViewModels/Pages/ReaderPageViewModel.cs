using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StoryBox.Data;
using StoryBox.Localization;
using StoryBox.Models;
using StoryBox.Repositories;
using StoryBox.Services;

namespace StoryBox.ViewModels.Pages;

public sealed partial class ReaderPageViewModel : PageViewModel
{
    private readonly int _bookId;
    private readonly int? _startPage;
    private readonly IBookRepository _books;
    private readonly IBookContentService _content;
    private readonly IProgressRepository _progress;
    private readonly INoteRepository _notes;
    private readonly IBookmarkRepository _bookmarks;
    private readonly ISettingsService _settings;
    private readonly INavigationService _navigation;
    private readonly IDialogService _dialogs;
    private readonly IToastService _toast;
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private bool _settingSlider;
    private bool _loaded;

    public ReaderPageViewModel(
        int bookId,
        int? startPage,
        IBookRepository books,
        IBookContentService content,
        IProgressRepository progress,
        INoteRepository notes,
        IBookmarkRepository bookmarks,
        ISettingsService settings,
        INavigationService navigation,
        IDialogService dialogs,
        IToastService toast,
        IAppLogger logger) : base(logger)
    {
        _bookId = bookId;
        _startPage = startPage;
        _books = books;
        _content = content;
        _progress = progress;
        _notes = notes;
        _bookmarks = bookmarks;
        _settings = settings;
        _navigation = navigation;
        _dialogs = dialogs;
        _toast = toast;

        _readerFontSize = Math.Clamp(_settings.Current.ReaderFontSize, 14, 30);
        _readerTextWidth = Math.Clamp(_settings.Current.ReaderTextWidth, 560, 900);
        _selectedReaderTheme = _settings.Current.ReaderTheme is "Sepia" or "Night" ? _settings.Current.ReaderTheme : "Light";
        ApplyReaderTheme();
        _saveTimer.Tick += async (_, _) =>
        {
            _saveTimer.Stop();
            await SaveProgressAsync();
        };
    }

    public override string Title => Book?.Title ?? "Reading Room";

    [ObservableProperty] private Book? _book;
    [ObservableProperty] private BookContent? _contentSource;
    [ObservableProperty] private string _chapterTitle = string.Empty;
    [ObservableProperty] private string _chapterLabel = string.Empty;
    [ObservableProperty] private int _currentPageNumber = 1;
    [ObservableProperty] private int _totalPages;
    [ObservableProperty] private double _pageSlider = 1;
    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private string _pageLabel = "Page 1";
    [ObservableProperty] private double _readerFontSize = 19;
    [ObservableProperty] private double _readerTextWidth = 720;
    [ObservableProperty] private string _selectedReaderTheme = "Light";
    [ObservableProperty] private IBrush _pageBrush = Brushes.White;
    [ObservableProperty] private IBrush _textBrush = Brushes.Black;
    [ObservableProperty] private IBrush _panelBrush = Brushes.White;
    [ObservableProperty] private IBrush _mutedBrush = Brushes.Gray;
    [ObservableProperty] private bool _isTocOpen;
    [ObservableProperty] private bool _isSearchOpen;
    [ObservableProperty] private bool _isNotesOpen;
    [ObservableProperty] private bool _isBookmarksOpen;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private string _searchStatus = string.Empty;
    [ObservableProperty] private bool _hasSearchResults;
    [ObservableProperty] private bool _isLightTheme;
    [ObservableProperty] private bool _isSepiaTheme;
    [ObservableProperty] private bool _isNightTheme;

    public ObservableCollection<string> Paragraphs { get; } = [];
    public ObservableCollection<TocEntry> Toc { get; } = [];
    public ObservableCollection<BookSearchHit> SearchHits { get; } = [];
    public ObservableCollection<NoteItemViewModel> Notes { get; } = [];
    public ObservableCollection<BookmarkItemViewModel> Bookmarks { get; } = [];

    public bool HasToc => Toc.Count > 0;
    public bool HasNotes => Notes.Count > 0;
    public bool HasBookmarks => Bookmarks.Count > 0;
    public bool HasContent => ContentSource is not null;
    public bool HasErrorState => HasError || ContentSource is null;
    public double LineHeightPixels => Math.Round(ReaderFontSize * Math.Clamp(_settings.Current.ReaderLineHeight, 1.2, 2.4), 1);
    public string ReaderFontLabel => $"{ReaderFontSize:0} px";
    public string ThemeLabel => SelectedReaderTheme;

    partial void OnReaderFontSizeChanged(double value)
    {
        OnPropertyChanged(nameof(LineHeightPixels));
        OnPropertyChanged(nameof(ReaderFontLabel));
    }

    partial void OnSelectedReaderThemeChanged(string value)
    {
        ApplyReaderTheme();
        _settings.Current.ReaderTheme = value;
        _ = SaveReaderSettingsAsync();
    }

    partial void OnPageSliderChanged(double value)
    {
        if (_settingSlider || !_loaded) return;
        SetPage((int)Math.Round(value), scheduleSave: true);
    }

    public override async Task OnNavigatedToAsync() => await LoadAsync();

    public override async Task OnNavigatedFromAsync()
    {
        _saveTimer.Stop();
        await SaveProgressAsync();
    }

    private async Task LoadAsync()
    {
        IsBusy = true;
        ClearError();
        try
        {
            Book = await _books.GetByIdAsync(_bookId);
            if (Book is null)
            {
                ErrorMessage = LocalizationService.Instance.T("reader.bookNotFound");
                return;
            }

            BookContent loaded;
            try
            {
                loaded = await _content.LoadAsync(Book);
            }
            catch (BookContentException ex)
            {
                ErrorMessage = ex.Message;
                return;
            }

            ContentSource = loaded;
            OnPropertyChanged(nameof(HasContent));
            Toc.Clear();
            foreach (var entry in loaded.TableOfContents) Toc.Add(entry);
            OnPropertyChanged(nameof(HasToc));

            TotalPages = loaded.TotalPages;
            _loaded = true;
            int page = _startPage ?? 1;
            if (_startPage is null)
            {
                var saved = await _progress.GetReadingAsync(Book.Id);
                if (saved is not null && saved.CurrentPage > 0) page = saved.CurrentPage;
            }
            SetPage(page, scheduleSave: false);

            await LoadNotesAsync();
            await LoadBookmarksAsync();
        }
        catch (Exception ex)
        {
            Logger.Log($"Reader load failed: {ex}");
            ErrorMessage = LocalizationService.Instance.T("reader.openFailed");
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(HasErrorState));
        }
    }

    private void SetPage(int page, bool scheduleSave)
    {
        if (ContentSource is null) return;
        page = Math.Clamp(page, 1, Math.Max(1, ContentSource.TotalPages));
        var content = ContentSource.PageAt(page);
        if (content is null) return;

        _settingSlider = true;
        CurrentPageNumber = page;
        PageSlider = page;
        _settingSlider = false;

        Paragraphs.Clear();
        foreach (var paragraph in content.Paragraphs) Paragraphs.Add(paragraph);

        ChapterTitle = content.ChapterTitle;
        ChapterLabel = $"Chapter {content.ChapterIndex + 1}";
        PageLabel = $"Page {page} of {ContentSource.TotalPages}";
        ProgressPercent = Math.Round(page * 100.0 / Math.Max(1, ContentSource.TotalPages), 1);
        OnPropertyChanged(nameof(PageLabel));

        if (scheduleSave)
        {
            _saveTimer.Stop();
            _saveTimer.Start();
        }
    }

    private async Task SaveProgressAsync()
    {
        if (Book is null || ContentSource is null) return;
        try
        {
            await _progress.SaveReadingAsync(Book.Id, CurrentPageNumber, ContentSource.TotalPages);
        }
        catch (Exception ex)
        {
            Logger.Log($"Reading progress save failed: {ex.Message}");
        }
    }

    private async Task LoadNotesAsync()
    {
        if (Book is null) return;
        Notes.Clear();
        foreach (var note in await _notes.GetForBookAsync(Book.Id)) Notes.Add(new NoteItemViewModel(note));
        OnPropertyChanged(nameof(HasNotes));
    }

    private async Task LoadBookmarksAsync()
    {
        if (Book is null) return;
        Bookmarks.Clear();
        foreach (var bookmark in await _bookmarks.GetForContentAsync(ContentType.Book, Book.Id))
            Bookmarks.Add(new BookmarkItemViewModel(bookmark, Book.Title));
        OnPropertyChanged(nameof(HasBookmarks));
    }

    [RelayCommand]
    private Task BackAsync() => _navigation.GoBackAsync();

    [RelayCommand]
    private void PreviousPage() => SetPage(CurrentPageNumber - 1, true);

    [RelayCommand]
    private void NextPage() => SetPage(CurrentPageNumber + 1, true);

    [RelayCommand]
    private void ToggleToc()
    {
        IsTocOpen = !IsTocOpen;
        if (IsTocOpen)
        {
            IsSearchOpen = false;
            IsNotesOpen = false;
            IsBookmarksOpen = false;
        }
    }

    [RelayCommand]
    private void ToggleSearch()
    {
        IsSearchOpen = !IsSearchOpen;
        if (IsSearchOpen)
        {
            IsTocOpen = false;
            IsNotesOpen = false;
            IsBookmarksOpen = false;
        }
    }

    [RelayCommand]
    private void ToggleNotes()
    {
        IsNotesOpen = !IsNotesOpen;
        if (IsNotesOpen)
        {
            IsTocOpen = false;
            IsSearchOpen = false;
            IsBookmarksOpen = false;
        }
    }

    [RelayCommand]
    private void ToggleBookmarks()
    {
        IsBookmarksOpen = !IsBookmarksOpen;
        if (IsBookmarksOpen)
        {
            IsTocOpen = false;
            IsSearchOpen = false;
            IsNotesOpen = false;
        }
    }

    [RelayCommand]
    private void ClosePanels()
    {
        IsTocOpen = false;
        IsSearchOpen = false;
        IsNotesOpen = false;
        IsBookmarksOpen = false;
    }

    [RelayCommand]
    private void GoToToc(TocEntry? entry)
    {
        if (entry is null) return;
        SetPage(entry.Page, true);
        ClosePanels();
    }

    [RelayCommand]
    private void GoToHit(BookSearchHit? hit)
    {
        if (hit is null) return;
        SetPage(hit.PageNumber, true);
        ClosePanels();
    }

    [RelayCommand]
    private void GoToBookmark(BookmarkItemViewModel? item)
    {
        if (item is null) return;
        SetPage((int)Math.Round(item.Bookmark.Position), true);
        ClosePanels();
    }

    [RelayCommand]
    private async Task SearchInBookAsync()
    {
        if (ContentSource is null) return;
        string query = SearchQuery.Trim();
        if (query.Length < 2)
        {
            SearchStatus = "Enter at least two characters.";
            return;
        }

        SearchHits.Clear();
        foreach (var hit in ContentSource.Search(query, 80)) SearchHits.Add(hit);
        HasSearchResults = SearchHits.Count > 0;
        SearchStatus = SearchHits.Count == 0 ? "No matches in this book." : $"{SearchHits.Count} matches";
        await Task.CompletedTask;
    }

    [RelayCommand]
    private void IncreaseFont()
    {
        ReaderFontSize = Math.Min(30, ReaderFontSize + 1);
        _settings.Current.ReaderFontSize = ReaderFontSize;
        _ = SaveReaderSettingsAsync();
    }

    [RelayCommand]
    private void DecreaseFont()
    {
        ReaderFontSize = Math.Max(14, ReaderFontSize - 1);
        _settings.Current.ReaderFontSize = ReaderFontSize;
        _ = SaveReaderSettingsAsync();
    }

    [RelayCommand]
    private void SetReaderTheme(string theme)
    {
        SelectedReaderTheme = theme is "Sepia" or "Night" ? theme : "Light";
        _ = SaveReaderSettingsAsync();
    }

    [RelayCommand]
    private async Task AddBookmarkAsync()
    {
        if (Book is null) return;
        try
        {
            var bookmark = await _bookmarks.CreateAsync(ContentType.Book, Book.Id, CurrentPageNumber,
                LocalizationService.Format(LocalizationService.Instance.T("reader.pageLabel"), CurrentPageNumber));
            Bookmarks.Insert(0, new BookmarkItemViewModel(bookmark, Book.Title));
            OnPropertyChanged(nameof(HasBookmarks));
            IsBookmarksOpen = true;
            _toast.Show(LocalizationService.Instance.T("reader.bookmarkAdded"), ToastKind.Success);
        }
        catch (Exception ex)
        {
            Logger.Log($"Reader bookmark failed: {ex}");
            _toast.Show(LocalizationService.Instance.T("reader.bookmarkFailed"), ToastKind.Error);
        }
    }

    [RelayCommand]
    private async Task DeleteBookmarkAsync(BookmarkItemViewModel? item)
    {
        if (item is null) return;
        try
        {
            await _bookmarks.DeleteAsync(item.Bookmark.Id);
            Bookmarks.Remove(item);
            OnPropertyChanged(nameof(HasBookmarks));
        }
        catch (Exception ex)
        {
            Logger.Log($"Reader bookmark delete failed: {ex}");
        }
    }

    [RelayCommand]
    private async Task AddNoteAsync()
    {
        if (Book is null) return;
        string? text = await _dialogs.PromptAsync(
            LocalizationService.Instance.T("reader.addNote"),
            LocalizationService.Format(LocalizationService.Instance.T("reader.notePrompt"), CurrentPageNumber),
            watermark: LocalizationService.Instance.T("reader.noteWatermark"), maxLength: 4000, multiline: true);
        if (string.IsNullOrWhiteSpace(text)) return;

        try
        {
            var note = await _notes.CreateAsync(Book.Id, CurrentPageNumber, text);
            Notes.Insert(0, new NoteItemViewModel(note));
            OnPropertyChanged(nameof(HasNotes));
            IsNotesOpen = true;
            _toast.Show(LocalizationService.Instance.T("reader.noteSaved"), ToastKind.Success);
        }
        catch (Exception ex)
        {
            Logger.Log($"Reader note save failed: {ex}");
            _toast.Show(LocalizationService.Instance.T("reader.noteFailed"), ToastKind.Error);
        }
    }

    [RelayCommand]
    private async Task DeleteNoteAsync(NoteItemViewModel? item)
    {
        if (item is null) return;
        try
        {
            await _notes.DeleteAsync(item.Note.Id);
            Notes.Remove(item);
            OnPropertyChanged(nameof(HasNotes));
        }
        catch (Exception ex)
        {
            Logger.Log($"Reader note delete failed: {ex}");
        }
    }

    private void ApplyReaderTheme()
    {
        static IBrush B(string hex) => new SolidColorBrush(Color.Parse(hex));
        (PageBrush, TextBrush, PanelBrush, MutedBrush) = SelectedReaderTheme switch
        {
            "Sepia" => (B("#F2E7D1"), B("#3B2E22"), B("#E7D8BD"), B("#8A7359")),
            "Night" => (B("#211D19"), B("#E9DED0"), B("#171411"), B("#A89787")),
            _ => (B("#FBF7F0"), B("#332A24"), B("#F1E8DB"), B("#8B7A6C"))
        };

        IsLightTheme = SelectedReaderTheme == "Light";
        IsSepiaTheme = SelectedReaderTheme == "Sepia";
        IsNightTheme = SelectedReaderTheme == "Night";
    }

    private async Task SaveReaderSettingsAsync()
    {
        try { await _settings.SaveAsync(); }
        catch (Exception ex) { Logger.Log($"Reader settings save failed: {ex.Message}"); }
    }
}
