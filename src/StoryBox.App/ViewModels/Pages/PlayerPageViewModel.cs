using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LibVLCSharp.Shared;
using StoryBox.Data;
using StoryBox.Models;
using StoryBox.Repositories;
using StoryBox.Services;

namespace StoryBox.ViewModels.Pages;

/// <summary>
/// Owns a real LibVLC media player. Playback state, resume position and errors are surfaced to the
/// view; all user progress is saved locally. The player is stopped and released on navigation.
/// </summary>
public sealed partial class PlayerPageViewModel : PageViewModel, IDisposable
{
    private readonly int _movieId;
    private readonly double? _startSeconds;
    private readonly IMovieRepository _movies;
    private readonly IProgressRepository _progress;
    private readonly IBookmarkRepository _bookmarks;
    private readonly ISettingsService _settings;
    private readonly INavigationService _navigation;
    private readonly IToastService _toast;
    private readonly AppPaths _paths;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(450) };

    private LibVLC? _libVlc;
    private Media? _media;
    private bool _updating;
    private bool _disposed;
    private double _savedPosition;
    private DateTime _lastSaveUtc = DateTime.MinValue;

    public PlayerPageViewModel(
        int movieId,
        double? startSeconds,
        IMovieRepository movies,
        IProgressRepository progress,
        IBookmarkRepository bookmarks,
        ISettingsService settings,
        INavigationService navigation,
        IToastService toast,
        AppPaths paths,
        IAppLogger logger) : base(logger)
    {
        _movieId = movieId;
        _startSeconds = startSeconds;
        _movies = movies;
        _progress = progress;
        _bookmarks = bookmarks;
        _settings = settings;
        _navigation = navigation;
        _toast = toast;
        _paths = paths;

        _volume = Math.Clamp(_settings.Current.DefaultVolume, 0, 100);
        _timer.Tick += (_, _) => Tick();
    }

    public override string Title => Movie?.Title ?? "Video Player";

    [ObservableProperty] private Movie? _movie;
    [ObservableProperty] private MediaPlayer? _mediaPlayer;
    [ObservableProperty] private bool _isPlaying;
    [ObservableProperty] private bool _isMuted;
    [ObservableProperty] private int _volume = 80;
    [ObservableProperty] private double _seekSeconds;
    [ObservableProperty] private double _durationSeconds;
    [ObservableProperty] private string _currentTimeText = "00:00";
    [ObservableProperty] private string _durationText = "00:00";
    [ObservableProperty] private double _positionPercent;
    [ObservableProperty] private bool _isReady;
    [ObservableProperty] private bool _isBuffering;
    [ObservableProperty] private string _bookmarkFeedback = string.Empty;
    [ObservableProperty] private string _playbackError = string.Empty;
    [ObservableProperty] private bool _hasPlaybackError;
    [ObservableProperty] private string _videoNote = string.Empty;

    public bool HasVideo => !string.IsNullOrWhiteSpace(Movie?.VideoPath);
    public string PlayPauseIcon => IsPlaying ? "Pause" : "Play";
    public bool HasBookmarkFeedback => !string.IsNullOrWhiteSpace(BookmarkFeedback);

    partial void OnIsPlayingChanged(bool value) => OnPropertyChanged(nameof(PlayPauseIcon));

    partial void OnBookmarkFeedbackChanged(string value) => OnPropertyChanged(nameof(HasBookmarkFeedback));

    partial void OnVolumeChanged(int value)
    {
        if (_updating) return;
        try { if (MediaPlayer is not null) MediaPlayer.Volume = Math.Clamp(value, 0, 100); }
        catch (Exception ex) { Logger.Log($"Volume change failed: {ex.Message}"); }
    }

    partial void OnSeekSecondsChanged(double value)
    {
        if (_updating || MediaPlayer is null || DurationSeconds <= 0) return;
        try { MediaPlayer.Time = (long)(Math.Clamp(value, 0, DurationSeconds) * 1000); }
        catch (Exception ex) { Logger.Log($"Seek failed: {ex.Message}"); }
    }

    public override async Task OnNavigatedToAsync() => await LoadAsync();

    public override async Task OnNavigatedFromAsync()
    {
        _timer.Stop();
        await SaveProgressAsync(force: true);
        StopPlayback();
    }

    private async Task LoadAsync()
    {
        IsBusy = true;
        ClearError();
        try
        {
            Movie = await _movies.GetByIdAsync(_movieId);
            if (Movie is null)
            {
                SetPlaybackError("This film is no longer in the catalogue.");
                return;
            }

            string? path = _paths.ResolveReadableFile(Movie.VideoPath);
            if (path is null)
            {
                SetPlaybackError("The video file is missing. Attach a local video file from the film details page.");
                return;
            }

            string extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension is not (".mp4" or ".mkv" or ".webm" or ".avi" or ".mov" or ".m4v" or ".ogv" or ".wmv" or ".flv"))
            {
                SetPlaybackError("This video format is not supported by the player.");
                return;
            }

            var saved = await _progress.GetWatchingAsync(Movie.Id);
            double startAt = _startSeconds ?? (_settings.Current.AutoResume ? saved?.PositionSeconds ?? 0 : 0);
            VideoNote = Movie.VideoNote ?? "Local playback";

            try
            {
                Core.Initialize();
                _libVlc = new LibVLC("--no-video-title-show", "--quiet");
                _libVlc.Log += (_, args) =>
                {
                    if (args.Level == LogLevel.Error) Logger.Log($"LibVLC: {args.Message}");
                };
                MediaPlayer = new MediaPlayer(_libVlc) { Volume = Volume, EnableHardwareDecoding = true };
                MediaPlayer.EncounteredError += (_, _) =>
                    Dispatcher.UIThread.Post(() => SetPlaybackError(
                        "This video could not be played. The file may be damaged, unsupported or missing."));
                MediaPlayer.EndReached += (_, _) => Dispatcher.UIThread.Post(async () =>
                {
                    IsPlaying = false;
                    IsBuffering = false;
                    await SaveProgressAsync(force: true, finished: true);
                });
                MediaPlayer.Playing += (_, _) => Dispatcher.UIThread.Post(() =>
                {
                    IsPlaying = true;
                    IsBuffering = false;
                    IsReady = true;
                });
                MediaPlayer.Paused += (_, _) => Dispatcher.UIThread.Post(() => IsPlaying = false);
                MediaPlayer.Stopped += (_, _) => Dispatcher.UIThread.Post(() => IsPlaying = false);
                MediaPlayer.Buffering += (_, args) => Dispatcher.UIThread.Post(() => IsBuffering = args.Cache < 100);

                _media = new Media(_libVlc, path, FromType.FromPath);
                bool started = MediaPlayer.Play(_media);
                if (!started)
                {
                    SetPlaybackError("The player could not start this file.");
                    return;
                }

                IsReady = true;
                _savedPosition = startAt;
                _timer.Start();

                if (startAt > 1)
                {
                    _ = SeekAfterStartAsync(startAt);
                }
            }
            catch (Exception ex)
            {
                Logger.Log($"LibVLC initialization failed: {ex}");
                SetPlaybackError("The video engine could not start. Reinstall STORYBOX so its native video files are present.");
            }
        }
        catch (Exception ex)
        {
            Logger.Log($"Player load failed: {ex}");
            SetPlaybackError("The player could not open this film.");
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(HasVideo));
        }
    }

    private async Task SeekAfterStartAsync(double seconds)
    {
        for (int attempt = 0; attempt < 20 && !_disposed; attempt++)
        {
            await Task.Delay(150);
            if (MediaPlayer is null) return;
            try
            {
                if (MediaPlayer.Length > 0)
                {
                    MediaPlayer.Time = (long)(Math.Clamp(seconds, 0, MediaPlayer.Length / 1000.0) * 1000);
                    return;
                }
            }
            catch
            {
                // The media may still be opening; retry briefly.
            }
        }
    }

    private void Tick()
    {
        if (MediaPlayer is null || _disposed) return;
        try
        {
            long length = MediaPlayer.Length;
            long time = MediaPlayer.Time;
            _updating = true;
            if (length > 0)
            {
                DurationSeconds = length / 1000.0;
                DurationText = FormatTime(DurationSeconds);
            }
            double seconds = Math.Max(0, time / 1000.0);
            SeekSeconds = seconds;
            CurrentTimeText = FormatTime(seconds);
            PositionPercent = DurationSeconds > 0 ? Math.Clamp(seconds / DurationSeconds * 100, 0, 100) : 0;
            IsPlaying = MediaPlayer.IsPlaying;
            _updating = false;

            if (IsPlaying && (DateTime.UtcNow - _lastSaveUtc).TotalSeconds >= 5)
                _ = SaveProgressAsync();
        }
        catch (Exception ex)
        {
            _updating = false;
            Logger.Log($"Player tick failed: {ex.Message}");
        }
    }

    private async Task SaveProgressAsync(bool force = false, bool finished = false)
    {
        if (Movie is null || MediaPlayer is null) return;
        try
        {
            double position = Math.Max(0, MediaPlayer.Time / 1000.0);
            if (finished && DurationSeconds > 0) position = DurationSeconds;
            if (DurationSeconds <= 0 && position <= 0) return;
            if (!force && Math.Abs(position - _savedPosition) < 1.5) return;

            await _progress.SaveWatchingAsync(Movie.Id, position, DurationSeconds);
            _savedPosition = position;
            _lastSaveUtc = DateTime.UtcNow;
        }
        catch (Exception ex)
        {
            Logger.Log($"Playback progress save failed: {ex.Message}");
        }
    }

    private void StopPlayback()
    {
        try
        {
            if (MediaPlayer is not null)
            {
                MediaPlayer.Stop();
                MediaPlayer.Dispose();
                MediaPlayer = null;
            }
            _media?.Dispose();
            _media = null;
            _libVlc?.Dispose();
            _libVlc = null;
        }
        catch (Exception ex)
        {
            Logger.Log($"Player shutdown failed: {ex.Message}");
        }
    }

    private void SetPlaybackError(string message)
    {
        PlaybackError = message;
        HasPlaybackError = true;
        IsBuffering = false;
        IsPlaying = false;
        _timer.Stop();
    }

    [RelayCommand]
    private void TogglePlay()
    {
        if (MediaPlayer is null) return;
        try
        {
            if (MediaPlayer.IsPlaying) MediaPlayer.Pause();
            else MediaPlayer.Play();
        }
        catch (Exception ex)
        {
            Logger.Log($"Play/pause failed: {ex.Message}");
        }
    }

    [RelayCommand]
    private void ToggleMute()
    {
        if (MediaPlayer is null) return;
        try
        {
            IsMuted = !IsMuted;
            MediaPlayer.Mute = IsMuted;
        }
        catch (Exception ex)
        {
            Logger.Log($"Mute toggle failed: {ex.Message}");
        }
    }

    [RelayCommand]
    private void SkipBackward()
    {
        if (MediaPlayer is null) return;
        try { MediaPlayer.Time = Math.Max(0, MediaPlayer.Time - 10_000); }
        catch (Exception ex) { Logger.Log($"Skip backward failed: {ex.Message}"); }
    }

    [RelayCommand]
    private void SkipForward()
    {
        if (MediaPlayer is null) return;
        try
        {
            long target = MediaPlayer.Time + 10_000;
            if (MediaPlayer.Length > 0) target = Math.Min(target, MediaPlayer.Length - 1000);
            MediaPlayer.Time = Math.Max(0, target);
        }
        catch (Exception ex) { Logger.Log($"Skip forward failed: {ex.Message}"); }
    }

    [RelayCommand]
    private async Task AddBookmarkAsync()
    {
        if (Movie is null) return;
        double position = Math.Max(0, SeekSeconds);
        try
        {
            string title = position > 0 ? FormatTime(position) : "Start";
            await _bookmarks.CreateAsync(ContentType.Movie, Movie.Id, position, title);
            BookmarkFeedback = $"Bookmark saved at {title}.";
            _toast.Show("Bookmark saved.", ToastKind.Success);
        }
        catch (Exception ex)
        {
            Logger.Log($"Player bookmark failed: {ex}");
            _toast.Show("The bookmark could not be saved.", ToastKind.Error);
        }
    }

    [RelayCommand]
    private Task BackAsync() => _navigation.GoBackAsync();

    [RelayCommand]
    private Task OpenDetailsAsync() => _navigation.OpenMovieAsync(_movieId);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Stop();
        StopPlayback();
    }

    private static string FormatTime(double seconds)
    {
        var value = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return value.TotalHours >= 1 ? value.ToString(@"h\:mm\:ss") : value.ToString(@"mm\:ss");
    }
}
