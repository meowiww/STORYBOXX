using System.Collections.ObjectModel;
using System.Diagnostics;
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

public sealed class NoteItemViewModel(Note note)
{
    public Note Note { get; } = note;
    public string Text => Note.Text;
    public string PageText => string.Format(LocalizationService.Instance.T("bookDetails.pageText"), Note.PagePosition);
    public string DateText => Note.UpdatedAt.ToLocalTime().ToString("dd MMM yyyy");
}

public sealed class BookmarkItemViewModel(Bookmark bookmark, string bookTitle)
{
    public Bookmark Bookmark { get; } = bookmark;
    public string Title => Bookmark.Title;
    public string PositionText => Bookmark.ContentType == ContentType.Book
        ? string.Format(LocalizationService.Instance.T("bookDetails.pageText"), Bookmark.Position.ToString("0"))
        : TimeSpan.FromSeconds(Bookmark.Position).ToString(@"hh\:mm\:ss");
    public string DateText => Bookmark.CreatedAt.ToLocalTime().ToString("dd MMM yyyy");
    public string BookTitle => bookTitle;
}

public sealed partial class BookDetailsPageViewModel : PageViewModel
{
    private readonly int _bookId;
    private readonly IBookRepository _books;
    private readonly ILibraryRepository _library;
    private readonly IProgressRepository _progress;
    private readonly IReviewRepository _reviews;
    private readonly INoteRepository _notes;
    private readonly IBookmarkRepository _bookmarks;
    private readonly IUserStateService _userState;
    private readonly ICardFactory _cards;
    private readonly INavigationService _navigation;
    private readonly IDialogService _dialogs;
    private readonly IImageService _images;
    private readonly IToastService _toast;
    private bool _loading;

    public BookDetailsPageViewModel(
        int bookId,
        IBookRepository books,
        ILibraryRepository library,
        IProgressRepository progress,
        IReviewRepository reviews,
        INoteRepository notes,
        IBookmarkRepository bookmarks,
        IUserStateService userState,
        ICardFactory cards,
        INavigationService navigation,
        IDialogService dialogs,
        IImageService images,
        IToastService toast,
        IAppLogger logger) : base(logger)
    {
        _bookId = bookId;
        _books = books;
        _library = library;
        _progress = progress;
        _reviews = reviews;
        _notes = notes;
        _bookmarks = bookmarks;
        _userState = userState;
        _cards = cards;
        _navigation = navigation;
        _dialogs = dialogs;
        _images = images;
        _toast = toast;
    }

    public override string Title => Book?.Title ?? LocalizationService.Instance.T("bookDetails.book");

    [ObservableProperty] private Book? _book;
    [ObservableProperty] private Bitmap? _coverImage;
    [ObservableProperty] private bool _hasCover;
    [ObservableProperty] private bool _isInLibrary;
    [ObservableProperty] private bool _isFavorite;
    [ObservableProperty] private string _libraryStatus = LibraryStatuses.WantToRead;
    [ObservableProperty] private StatusOption? _selectedStatusOption;
    [ObservableProperty] private string? _statusMessage;
    [ObservableProperty] private bool _hasProgress;
    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private string _progressLine = string.Empty;
    [ObservableProperty] private int _resumePage = 1;
    [ObservableProperty] private int _reviewRating;
    [ObservableProperty] private string _reviewText = string.Empty;
    [ObservableProperty] private bool _hasReview;
    [ObservableProperty] private string _reviewStars = "☆☆☆☆☆";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _demoLabel = string.Empty;
    [ObservableProperty] private string _notesCountText = LocalizationService.Instance.T("bookDetails.noNotesYet");
    [ObservableProperty] private string _bookmarksCountText = LocalizationService.Instance.T("bookDetails.noBookmarksYet");

    public ObservableCollection<NoteItemViewModel> Notes { get; } = [];
    public ObservableCollection<BookmarkItemViewModel> Bookmarks { get; } = [];
    public ObservableCollection<BookCardViewModel> Related { get; } = [];
    public IReadOnlyList<StatusOption> StatusOptions { get; } =
        LibraryStatuses.ForBooks.Select(s => new StatusOption(s)).ToList();

    public bool HasNotes => Notes.Count > 0;
    public bool HasBookmarks => Bookmarks.Count > 0;
    public bool HasRelated => Related.Count > 0;
    public bool HasDescription => !string.IsNullOrWhiteSpace(Book?.Description);
    public bool HasSource => !string.IsNullOrWhiteSpace(Book?.SourceUrl);
    public string AuthorLine => Book is null ? string.Empty : string.Format(LocalizationService.Instance.T("bookDetails.by"), Book.Author);
    public string GenreLine => Book is null ? string.Empty : string.Join(" · ", Book.GenreList.DefaultIfEmpty(Book.Genre));
    public string YearLine => Book?.YearText ?? string.Empty;
    public string PagesLine => Book?.PageCount is { } pages
        ? string.Format(LocalizationService.Instance.T("bookDetails.pages"), pages)
        : LocalizationService.Instance.T("bookDetails.unknownPages");
    public string RatingLine => Book is null || Book.Rating <= 0
        ? LocalizationService.Instance.T("bookDetails.noRating")
        : string.Format(LocalizationService.Instance.T("bookDetails.rating"), Book.Rating.ToString("0.0"));
    public string ReadLabel => HasReadableText
        ? LocalizationService.Instance.T("bookDetails.startReading")
        : LocalizationService.Instance.T("bookDetails.readUnavailable");
    public bool HasReadableText => !string.IsNullOrWhiteSpace(Book?.TextPath);
    public string TextFormatLine => Book is null
        ? string.Empty
        : string.Format(LocalizationService.Instance.T("bookDetails.edition"), Book.TextFormat);

    private static string NoteCountText(int count) => count switch
    {
        0 => LocalizationService.Instance.T("bookDetails.noNotesYet"),
        1 => LocalizationService.Instance.T("bookDetails.noteOne"),
        _ => string.Format(LocalizationService.Instance.T("bookDetails.noteMany"), count)
    };

    private static string BookmarkCountText(int count) => count switch
    {
        0 => LocalizationService.Instance.T("bookDetails.noBookmarksYet"),
        1 => LocalizationService.Instance.T("bookDetails.bookmarkOne"),
        _ => string.Format(LocalizationService.Instance.T("bookDetails.bookmarkMany"), count)
    };

    partial void OnBookChanged(Book? value)
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(AuthorLine));
        OnPropertyChanged(nameof(GenreLine));
        OnPropertyChanged(nameof(YearLine));
        OnPropertyChanged(nameof(PagesLine));
        OnPropertyChanged(nameof(RatingLine));
        OnPropertyChanged(nameof(HasReadableText));
        OnPropertyChanged(nameof(ReadLabel));
        OnPropertyChanged(nameof(HasDescription));
        OnPropertyChanged(nameof(HasSource));
        OnPropertyChanged(nameof(TextFormatLine));
    }

    partial void OnCoverImageChanged(Bitmap? value) => HasCover = value is not null;

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName == nameof(Notes)) OnPropertyChanged(nameof(HasNotes));
    }

    partial void OnReviewRatingChanged(int value) =>
        ReviewStars = new string('★', Math.Clamp(value, 0, 5)) + new string('☆', 5 - Math.Clamp(value, 0, 5));

    partial void OnLibraryStatusChanged(string value)
    {
        if (_loading || !IsInLibrary) return;
        _ = SaveStatusAsync(value);
    }

    partial void OnSelectedStatusOptionChanged(StatusOption? value)
    {
        if (value is null) return;
        LibraryStatus = value.Value;
    }

    protected override void OnLocaleChanged()
    {
        OnPropertyChanged(nameof(AuthorLine));
        OnPropertyChanged(nameof(PagesLine));
        OnPropertyChanged(nameof(RatingLine));
        OnPropertyChanged(nameof(ReadLabel));
        OnPropertyChanged(nameof(TextFormatLine));
        OnPropertyChanged(nameof(DemoLabel));
        _ = LoadAsync();
    }

    public override async Task OnNavigatedToAsync() => await LoadAsync();

    private async Task LoadAsync()
    {
        IsBusy = true;
        ClearError();
        try
        {
            var book = await _books.GetByIdAsync(_bookId);
            if (book is null)
            {
                ErrorMessage = LocalizationService.Instance.T("bookDetails.notFound");
                return;
            }

            Book = book;
            CoverImage = _images.Load(book.CoverPath);
            DemoLabel = book.IsDemo
                ? LocalizationService.Instance.T("bookDetails.demo")
                : LocalizationService.Instance.T("bookDetails.catalogue");

            var state = await _userState.LoadLibrarySnapshotAsync();
            _loading = true;
            IsInLibrary = state.BookLibraryIds.Contains(book.Id);
            IsFavorite = state.BookFavoriteIds.Contains(book.Id);
            var item = IsInLibrary ? await _library.GetAsync(ContentType.Book, book.Id) : null;
            LibraryStatus = item?.Status ?? LibraryStatuses.WantToRead;
            SelectedStatusOption = StatusOptions.FirstOrDefault(o => o.Value == LibraryStatus);
            _loading = false;

            var progress = await _progress.GetReadingAsync(book.Id);
            if (progress is not null && progress.CurrentPage > 0 && progress.TotalPages > 0)
            {
                HasProgress = true;
                ResumePage = progress.CurrentPage;
                ProgressPercent = Math.Clamp(progress.ProgressPercent, 0, 100);
                ProgressLine = string.Format(LocalizationService.Instance.T("history.pageOf"),
                    progress.CurrentPage, progress.TotalPages, progress.ProgressPercent.ToString("0"));
            }
            else
            {
                HasProgress = false;
                ResumePage = 1;
            }

            var review = await _reviews.GetForContentAsync(ContentType.Book, book.Id);
            HasReview = review is not null;
            ReviewRating = review?.Rating ?? 0;
            ReviewText = review?.Text ?? string.Empty;

            Notes.Clear();
            foreach (var note in await _notes.GetForBookAsync(book.Id))
                Notes.Add(new NoteItemViewModel(note));
            NotesCountText = NoteCountText(Notes.Count);
            OnPropertyChanged(nameof(HasNotes));

            Bookmarks.Clear();
            foreach (var bookmark in await _bookmarks.GetForContentAsync(ContentType.Book, book.Id))
                Bookmarks.Add(new BookmarkItemViewModel(bookmark, book.Title));
            BookmarksCountText = BookmarkCountText(Bookmarks.Count);
            OnPropertyChanged(nameof(HasBookmarks));

            Related.Clear();
            var related = await _books.GetRecommendationsAsync(book.GenreList, [book.Id], 6);
            var relatedState = await _userState.LoadLibrarySnapshotAsync();
            foreach (var other in related) Related.Add(_cards.CreateBook(other, relatedState));
            OnPropertyChanged(nameof(HasRelated));
        }
        catch (Exception ex)
        {
            Logger.Log($"Book details load failed: {ex}");
            ErrorMessage = LocalizationService.Instance.T("bookDetails.loadFailed");
        }
        finally
        {
            _loading = false;
            IsBusy = false;
        }
    }

    [RelayCommand]
    private Task BackAsync() => _navigation.GoBackAsync();

    [RelayCommand]
    private async Task ReadAsync()
    {
        if (Book is null) return;
        if (!HasReadableText)
        {
            _toast.Show(LocalizationService.Instance.T("bookDetails.noReadable"), ToastKind.Info);
            return;
        }
        await _navigation.OpenReaderAsync(Book.Id, HasProgress ? ResumePage : 1);
    }

    [RelayCommand]
    private async Task ToggleFavoriteAsync()
    {
        if (Book is null) return;
        try
        {
            IsFavorite = await _library.ToggleFavoriteAsync(ContentType.Book, Book.Id);
            _toast.Show(IsFavorite
                    ? LocalizationService.Instance.T("toast.favAdded")
                    : LocalizationService.Instance.T("toast.favRemoved"),
                IsFavorite ? ToastKind.Success : ToastKind.Info);
        }
        catch (Exception ex)
        {
            Logger.Log($"Favourite toggle failed: {ex}");
            _toast.Show(LocalizationService.Instance.T("toast.favFailed"), ToastKind.Error);
        }
    }

    [RelayCommand]
    private async Task AddToLibraryAsync()
    {
        if (Book is null || IsInLibrary) return;
        try
        {
            var (item, created) = await _library.AddAsync(ContentType.Book, Book.Id);
            _loading = true;
            IsInLibrary = true;
            LibraryStatus = item.Status;
            SelectedStatusOption = StatusOptions.FirstOrDefault(o => o.Value == LibraryStatus);
            _loading = false;
            _toast.Show(created
                    ? LocalizationService.Instance.T("bookDetails.addedLibrary")
                    : LocalizationService.Instance.T("bookDetails.alreadyLibrary"),
                created ? ToastKind.Success : ToastKind.Info);
        }
        catch (Exception ex)
        {
            Logger.Log($"Add to library failed: {ex}");
            _toast.Show(LocalizationService.Instance.T("bookDetails.addFailed"), ToastKind.Error);
        }
    }

    private async Task SaveStatusAsync(string status)
    {
        if (Book is null || !LibraryStatuses.IsValid(ContentType.Book, status)) return;
        try
        {
            var item = await _library.GetAsync(ContentType.Book, Book.Id);
            if (item is null) return;
            await _library.SetStatusAsync(item.Id, status);
            StatusMessage = string.Format(LocalizationService.Instance.T("bookDetails.statusUpdated"),
                LibraryStatuses.Label(status));
        }
        catch (Exception ex)
        {
            Logger.Log($"Library status update failed: {ex}");
            StatusMessage = LocalizationService.Instance.T("bookDetails.statusFailed");
        }
    }

    [RelayCommand]
    private void SetRating(string value)
    {
        if (int.TryParse(value, out int rating)) ReviewRating = Math.Clamp(rating, 1, 5);
    }

    [RelayCommand]
    private async Task SaveReviewAsync()
    {
        if (Book is null) return;
        if (ReviewRating is < 1 or > 5)
        {
            _toast.Show(LocalizationService.Instance.T("bookDetails.ratingRequired"), ToastKind.Info);
            return;
        }
        if (ReviewText.Length > 2000)
        {
            _toast.Show(LocalizationService.Instance.T("bookDetails.reviewTooLong"), ToastKind.Info);
            return;
        }

        try
        {
            var (review, created) = await _reviews.UpsertAsync(ContentType.Book, Book.Id, ReviewRating, ReviewText);
            ReviewRating = review.Rating;
            ReviewText = review.Text;
            HasReview = true;
            _toast.Show(created
                    ? LocalizationService.Instance.T("bookDetails.reviewSaved")
                    : LocalizationService.Instance.T("bookDetails.reviewUpdated"),
                ToastKind.Success);
        }
        catch (Exception ex)
        {
            Logger.Log($"Review save failed: {ex}");
            _toast.Show(LocalizationService.Instance.T("bookDetails.reviewSaveFailed"), ToastKind.Error);
        }
    }

    [RelayCommand]
    private async Task DeleteReviewAsync()
    {
        if (Book is null || !HasReview) return;
        if (!await _dialogs.ConfirmAsync(
                LocalizationService.Instance.T("bookDetails.deleteReviewTitle"),
                LocalizationService.Instance.T("bookDetails.deleteReviewConfirm"),
                LocalizationService.Instance.T("bookDetails.deleteReviewButton"), danger: true)) return;
        try
        {
            await _reviews.DeleteForContentAsync(ContentType.Book, Book.Id);
            HasReview = false;
            ReviewRating = 0;
            ReviewText = string.Empty;
            _toast.Show(LocalizationService.Instance.T("bookDetails.reviewRemoved"), ToastKind.Info);
        }
        catch (Exception ex)
        {
            Logger.Log($"Review delete failed: {ex}");
            _toast.Show(LocalizationService.Instance.T("bookDetails.reviewRemoveFailed"), ToastKind.Error);
        }
    }

    [RelayCommand]
    private async Task AddNoteAsync()
    {
        if (Book is null) return;
        int page = HasProgress ? ResumePage : 1;
        string? text = await _dialogs.PromptAsync(
            LocalizationService.Instance.T("bookDetails.newNote"),
            string.Format(LocalizationService.Instance.T("bookDetails.noteOnPage"), page),
            watermark: LocalizationService.Instance.T("bookDetails.noteWatermark"), maxLength: 4000, multiline: true);
        if (string.IsNullOrWhiteSpace(text)) return;

        try
        {
            var note = await _notes.CreateAsync(Book.Id, page, text);
            Notes.Insert(0, new NoteItemViewModel(note));
            NotesCountText = NoteCountText(Notes.Count);
            OnPropertyChanged(nameof(HasNotes));
            _toast.Show(LocalizationService.Instance.T("bookDetails.noteSaved"), ToastKind.Success);
        }
        catch (Exception ex)
        {
            Logger.Log($"Note save failed: {ex}");
            _toast.Show(LocalizationService.Instance.T("bookDetails.noteSaveFailed"), ToastKind.Error);
        }
    }

    [RelayCommand]
    private async Task DeleteNoteAsync(NoteItemViewModel? item)
    {
        if (item is null) return;
        if (!await _dialogs.ConfirmAsync(
                LocalizationService.Instance.T("bookDetails.deleteNote"),
                LocalizationService.Instance.T("bookDetails.deleteNoteConfirm"),
                LocalizationService.Instance.T("common.delete"), danger: true)) return;
        try
        {
            await _notes.DeleteAsync(item.Note.Id);
            Notes.Remove(item);
            NotesCountText = NoteCountText(Notes.Count);
            OnPropertyChanged(nameof(HasNotes));
            _toast.Show(LocalizationService.Instance.T("bookDetails.noteDeleted"), ToastKind.Info);
        }
        catch (Exception ex)
        {
            Logger.Log($"Note delete failed: {ex}");
            _toast.Show(LocalizationService.Instance.T("bookDetails.noteDeleteFailed"), ToastKind.Error);
        }
    }

    [RelayCommand]
    private async Task AddBookmarkAsync()
    {
        if (Book is null) return;
        int page = HasProgress ? ResumePage : 1;
        try
        {
            var bookmark = await _bookmarks.CreateAsync(ContentType.Book, Book.Id, page,
                string.Format(LocalizationService.Instance.T("bookDetails.pageText"), page));
            Bookmarks.Insert(0, new BookmarkItemViewModel(bookmark, Book.Title));
            BookmarksCountText = BookmarkCountText(Bookmarks.Count);
            OnPropertyChanged(nameof(HasBookmarks));
            _toast.Show(LocalizationService.Instance.T("bookDetails.bookmarkAdded"), ToastKind.Success);
        }
        catch (Exception ex)
        {
            Logger.Log($"Bookmark add failed: {ex}");
            _toast.Show(LocalizationService.Instance.T("bookDetails.bookmarkSaveFailed"), ToastKind.Error);
        }
    }

    [RelayCommand]
    private async Task OpenBookmarkAsync(BookmarkItemViewModel? item)
    {
        if (item is null || Book is null) return;
        await _navigation.OpenReaderAsync(Book.Id, (int)Math.Round(item.Bookmark.Position));
    }

    [RelayCommand]
    private async Task DeleteBookmarkAsync(BookmarkItemViewModel? item)
    {
        if (item is null) return;
        try
        {
            await _bookmarks.DeleteAsync(item.Bookmark.Id);
            Bookmarks.Remove(item);
            BookmarksCountText = BookmarkCountText(Bookmarks.Count);
            OnPropertyChanged(nameof(HasBookmarks));
            _toast.Show(LocalizationService.Instance.T("bookDetails.bookmarkDeleted"), ToastKind.Info);
        }
        catch (Exception ex)
        {
            Logger.Log($"Bookmark delete failed: {ex}");
            _toast.Show(LocalizationService.Instance.T("bookDetails.bookmarkDeleteFailed"), ToastKind.Error);
        }
    }

    [RelayCommand]
    private void OpenSource()
    {
        string? url = Book?.SourceUrl;
        if (string.IsNullOrWhiteSpace(url)) return;
        try
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            {
                _toast.Show(LocalizationService.Instance.T("bookDetails.sourceInvalid"), ToastKind.Error);
                return;
            }
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Logger.Log($"Open source failed: {ex.Message}");
            _toast.Show(LocalizationService.Instance.T("bookDetails.sourceFailed"), ToastKind.Error);
        }
    }
}
