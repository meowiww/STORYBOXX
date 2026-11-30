using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StoryBox.Localization;
using StoryBox.Models;
using StoryBox.Repositories;
using StoryBox.Services;

namespace StoryBox.ViewModels.Shared;

public partial class BookCardViewModel : ObservableObject
{
    private readonly INavigationService _navigation;
    private readonly ILibraryRepository _library;
    private readonly IToastService _toast;
    private readonly ReadingProgress? _progress;

    public BookCardViewModel(
        Book book,
        INavigationService navigation,
        ILibraryRepository library,
        IToastService toast,
        IImageService images,
        HashSet<int> libraryIds,
        HashSet<int> favoriteIds,
        string? status = null,
        ReadingProgress? progress = null)
    {
        Book = book;
        _navigation = navigation;
        _library = library;
        _toast = toast;
        _progress = progress;
        CoverImage = images.Load(book.CoverPath);
        IsInLibrary = libraryIds.Contains(book.Id);
        IsFavorite = favoriteIds.Contains(book.Id);
        Status = status;

        if (progress is not null && progress.CurrentPage > 0)
        {
            ProgressPercent = Math.Clamp(progress.ProgressPercent, 0, 100);
            ProgressLine = LocalizationService.Format(
                LocalizationService.Instance.T("library.pageOf"),
                progress.CurrentPage,
                Math.Max(progress.TotalPages, progress.CurrentPage),
                progress.ProgressPercent.ToString("0"));
            HasProgress = true;
        }
    }

    public Book Book { get; }
    public int Id => Book.Id;
    public string Title => Book.Title;
    public string Author => Book.Author;
    public string MetaLine => $"{Book.YearText} · {GenreText.For(Book.Genre)}";
    public string GenreLine => GenreText.Line(Book.GenreList);
    public string TypeLabel => LocalizationService.Instance.T("card.book");
    public string RatingText => Book.Rating > 0 ? $"{Book.Rating:0.0}" : "—";
    public Bitmap? CoverImage { get; }
    public bool HasCover => CoverImage is not null;

    public string? Status { get; }
    public bool HasStatus => !string.IsNullOrWhiteSpace(Status);
    public string StatusLabel => LibraryStatuses.Label(Status).ToUpperInvariant();
    public bool StatusIsFinished => string.Equals(Status, LibraryStatuses.Finished, StringComparison.OrdinalIgnoreCase);

    [ObservableProperty] private bool _isInLibrary;
    [ObservableProperty] private bool _isFavorite;
    [ObservableProperty] private bool _hasProgress;
    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private string _progressLine = string.Empty;

    public bool CanContinue => _progress is not null;
    public bool CanAddToLibrary => !IsInLibrary;
    public string RatingBadge => $"★ {RatingText}";
    public string ContinueLabel => LocalizationService.Instance.T("history.continueReading");
    public string FavoriteTooltip => IsFavorite
        ? LocalizationService.Instance.T("common.favoriteRemove")
        : LocalizationService.Instance.T("common.favoriteAdd");
    public string LibraryTooltip => IsInLibrary
        ? LocalizationService.Instance.T("common.alreadyInLibrary")
        : LocalizationService.Instance.T("common.addToLibrary");

    partial void OnIsFavoriteChanged(bool value) => OnPropertyChanged(nameof(FavoriteTooltip));
    partial void OnIsInLibraryChanged(bool value)
    {
        OnPropertyChanged(nameof(CanAddToLibrary));
        OnPropertyChanged(nameof(LibraryTooltip));
    }

    [RelayCommand]
    private Task OpenAsync() => _navigation.OpenBookAsync(Book.Id);

    [RelayCommand]
    private Task ContinueAsync()
    {
        if (_progress is null) return _navigation.OpenBookAsync(Book.Id);
        return _navigation.OpenReaderAsync(Book.Id, _progress.CurrentPage);
    }

    [RelayCommand]
    private async Task ToggleFavoriteAsync()
    {
        try
        {
            IsFavorite = await _library.ToggleFavoriteAsync(ContentType.Book, Book.Id);
            _toast.Show(IsFavorite
                    ? LocalizationService.Instance.T("toast.favAdded")
                    : LocalizationService.Instance.T("toast.favRemoved"),
                IsFavorite ? ToastKind.Success : ToastKind.Info);
        }
        catch (Exception)
        {
            _toast.Show(LocalizationService.Instance.T("toast.favFailed"), ToastKind.Error);
        }
    }

    [RelayCommand]
    private async Task AddToLibraryAsync()
    {
        try
        {
            if (IsInLibrary)
            {
                _toast.Show(LocalizationService.Instance.T("toast.alreadyLibrary"), ToastKind.Info);
                return;
            }
            var (_, created) = await _library.AddAsync(ContentType.Book, Book.Id);
            IsInLibrary = true;
            _toast.Show(created
                    ? LocalizationService.Instance.T("toast.addedLibrary")
                    : LocalizationService.Instance.T("toast.alreadyLibrary"),
                ToastKind.Success);
        }
        catch (Exception)
        {
            _toast.Show(LocalizationService.Instance.T("toast.addFailed"), ToastKind.Error);
        }
    }
}
