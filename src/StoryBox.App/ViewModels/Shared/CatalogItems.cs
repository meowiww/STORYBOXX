using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace StoryBox.ViewModels.Shared;

public partial class GenreOptionViewModel : ObservableObject
{
    private readonly Action _changed;

    public GenreOptionViewModel(string name, Action changed)
    {
        Name = name;
        _changed = changed;
        _label = Localization.GenreText.For(name);
    }

    /// <summary>Stable English genre value used for filtering.</summary>
    public string Name { get; }

    [ObservableProperty] private string _label;
    [ObservableProperty] private bool _isSelected;

    public void RefreshLabel() => Label = Localization.GenreText.For(Name);

    partial void OnIsSelectedChanged(bool value) => _changed();

    [RelayCommand]
    private void Toggle() => IsSelected = !IsSelected;
}

public partial class OnlineBookItemViewModel : ObservableObject
{
    private readonly Func<OnlineBookItemViewModel, Task> _add;

    public OnlineBookItemViewModel(Services.OpenLibraryResult result, Func<OnlineBookItemViewModel, Task> add)
    {
        Result = result;
        _add = add;
    }

    public Services.OpenLibraryResult Result { get; }
    public string Title => Result.Title;
    public string Author => Result.Author;
    public string MetaLine => Result.Year is { } year
        ? $"{year} · {Result.Subject} · {Result.EditionCount} editions"
        : $"{Result.Subject} · {Result.EditionCount} editions";
    public string Initial => Title.Length > 0 ? Title[..1].ToUpperInvariant() : "B";
    public string CoverNote => "OPEN LIBRARY";

    [ObservableProperty] private bool _isImporting;
    [ObservableProperty] private bool _isImported;
    public bool CanImport => !IsImporting && !IsImported;

    partial void OnIsImportingChanged(bool value) => OnPropertyChanged(nameof(CanImport));
    partial void OnIsImportedChanged(bool value) => OnPropertyChanged(nameof(CanImport));

    [RelayCommand]
    private Task AddAsync() => _add(this);
}

public partial class OnlineMovieItemViewModel : ObservableObject
{
    private readonly Func<OnlineMovieItemViewModel, Task> _add;

    public OnlineMovieItemViewModel(Services.TmdbMovieResult result, Func<OnlineMovieItemViewModel, Task> add)
    {
        Result = result;
        _add = add;
    }

    public Services.TmdbMovieResult Result { get; }
    public string Title => Result.Title;
    public string Overview => string.IsNullOrWhiteSpace(Result.Overview)
        ? "TMDB does not provide a synopsis for this title."
        : Result.Overview;
    public string MetaLine => Result.Year is { } year ? $"{year} · TMDB" : "TMDB";
    public string RatingText => Result.Rating > 0 ? $"★ {Result.Rating:0.0}" : "★ —";
    public string Initial => Title.Length > 0 ? Title[..1].ToUpperInvariant() : "F";

    [ObservableProperty] private bool _isImporting;
    [ObservableProperty] private bool _isImported;
    public bool CanImport => !IsImporting && !IsImported;

    partial void OnIsImportingChanged(bool value) => OnPropertyChanged(nameof(CanImport));
    partial void OnIsImportedChanged(bool value) => OnPropertyChanged(nameof(CanImport));

    [RelayCommand]
    private Task AddAsync() => _add(this);
}
