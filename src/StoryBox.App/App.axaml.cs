using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StoryBox.Data;
using StoryBox.Models;
using StoryBox.Repositories;
using StoryBox.Services;
using StoryBox.ViewModels;
using StoryBox.ViewModels.Pages;
using StoryBox.ViewModels.Shared;
using StoryBox.Views;

namespace StoryBox;

public partial class App : Application
{
    public static IServiceProvider Services { get; private set; } = null!;

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var paths = AppPaths.CreateDefault();
            Services = ConfigureServices(paths);

            var splash = new SplashWindow();
            desktop.MainWindow = splash;
            splash.Show();

            _ = StartAsync(paths, splash, desktop);
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static ServiceProvider ConfigureServices(AppPaths paths)
    {
        var services = new ServiceCollection();
        services.AddSingleton(paths);
        services.AddSingleton<IAppLogger, FileLogger>();
        services.AddSingleton<IUserContext>(UserContext.Current);
        services.AddSingleton<IAuthService, AuthService>();
        services.AddSingleton(Localization.LocalizationService.Instance);

        services.AddPooledDbContextFactory<StoryBoxDbContext>(options =>
            options.UseSqlite(paths.ConnectionString, sqlite =>
                sqlite.MigrationsAssembly(typeof(StoryBoxDbContext).Assembly.FullName)));

        services.AddSingleton<ICoverArtService, CoverArtService>();
        services.AddSingleton<IImageService, ImageService>();
        services.AddSingleton<IThemeService, ThemeService>();
        services.AddSingleton<HttpClient>(_ => Http.Client);
        services.AddSingleton<IDialogService, DialogService>();
        services.AddSingleton<IBackupService, BackupService>();
        services.AddSingleton<IDataMaintenanceService, DataMaintenanceService>();
        services.AddSingleton<IBookImportService, BookImportService>();
        services.AddSingleton<IOpenLibraryService, OpenLibraryService>();
        services.AddSingleton<IGutendexService, GutendexService>();
        services.AddSingleton<ITmdbService, TmdbService>();
        services.AddSingleton<IItunesMovieService, ItunesMovieService>();
        services.AddSingleton<ITvMazeService, TvMazeService>();
        services.AddSingleton<ISettingsRepository, SettingsRepository>();
        services.AddSingleton<ISettingsService, SettingsService>();
        services.AddSingleton<IProfileRepository, ProfileRepository>();
        services.AddSingleton<IProfileService, ProfileService>();
        services.AddSingleton<INetworkService, NetworkService>();
        services.AddSingleton<ToastService>();
        services.AddSingleton<IToastService>(sp => sp.GetRequiredService<ToastService>());

        services.AddSingleton<IBookRepository, BookRepository>();
        services.AddSingleton<IMovieRepository, MovieRepository>();
        services.AddSingleton<ILibraryRepository, LibraryRepository>();
        services.AddSingleton<IProgressRepository, ProgressRepository>();
        services.AddSingleton<IBookmarkRepository, BookmarkRepository>();
        services.AddSingleton<INoteRepository, NoteRepository>();
        services.AddSingleton<IReviewRepository, ReviewRepository>();
        services.AddSingleton<IUserStateService, UserStateService>();
        services.AddSingleton<ICardFactory, CardFactory>();
        services.AddSingleton<IBookContentService, BookContentService>();
        services.AddSingleton<IDatabaseInitializer, DatabaseInitializer>();

        services.AddSingleton<IPageFactory, PageFactory>();
        services.AddSingleton<MainWindowViewModel>();
        services.AddSingleton<INavigationService>(sp => sp.GetRequiredService<MainWindowViewModel>());

        services.AddTransient<HomePageViewModel>();

        return services.BuildServiceProvider();
    }

    private static IAuthService? _auth;
    private static MainWindowViewModel? _mainViewModel;
    private static MainWindow? _mainWindow;
    private static bool _mainShown;
    private static bool _authDialogOpen;

    private static async Task StartAsync(AppPaths paths, SplashWindow splash, IClassicDesktopStyleApplicationLifetime desktop)
    {
        var logger = Services.GetRequiredService<IAppLogger>();
        var minimumSplash = Task.Delay(1500);
        try
        {
            splash.ShowStatus("Preparing your library…");
            var initializer = Services.GetRequiredService<IDatabaseInitializer>();
            await Task.Run(() => initializer.InitializeAsync());

            _auth = Services.GetRequiredService<IAuthService>();
            splash.ShowStatus("Checking your session…");
            bool restored = await _auth.RestoreSessionAsync();
            if (!restored)
            {
                splash.ShowStatus("Sign in to continue…");
                bool signedIn = await ShowAuthDialogAsync(splash);
                if (!signedIn)
                {
                    Dispatcher.UIThread.Post(() => desktop.Shutdown());
                    return;
                }
            }

            splash.ShowStatus("Loading your preferences…");
            await LoadUserStateAsync();
            await minimumSplash;

            var vm = Services.GetRequiredService<MainWindowViewModel>();
            var main = new MainWindow { DataContext = vm };
            _mainViewModel = vm;
            _mainWindow = main;
            _auth.StateChanged += OnAuthStateChanged;

            Dispatcher.UIThread.Post(() =>
            {
                desktop.MainWindow = main;
                main.Show();
                splash.Close();
                _mainShown = true;
                _ = vm.InitializeAsync();
            });
        }
        catch (Exception ex)
        {
            logger.Log($"Startup failed: {ex}");
            await minimumSplash;
            Dispatcher.UIThread.Post(() =>
                splash.ShowError("STORYBOX could not open its local database. Please check folder permissions and the log in:\n" + paths.LogPath));
        }
    }

    private static async Task LoadUserStateAsync()
    {
        await Services.GetRequiredService<ISettingsService>().LoadAsync();
        await Services.GetRequiredService<IProfileService>().LoadAsync();
    }

    private static async Task<bool> ShowAuthDialogAsync(Window owner)
    {
        var viewModel = ActivatorUtilities.CreateInstance<AuthViewModel>(Services);
        var window = new AuthWindow { DataContext = viewModel };
        bool? result = await window.ShowDialog<bool?>(owner);
        return result == true && _auth?.IsAuthenticated == true;
    }

    private static async void OnAuthStateChanged(object? sender, EventArgs e)
    {
        if (_auth is null || _mainWindow is null || !_mainShown || _authDialogOpen || _auth.IsAuthenticated)
            return;

        _authDialogOpen = true;
        try
        {
            await Dispatcher.UIThread.InvokeAsync(async () =>
            {
                bool signedIn = await ShowAuthDialogAsync(_mainWindow);
                if (signedIn)
                {
                    await LoadUserStateAsync();
                    _mainViewModel?.ResetForUser();
                    if (_mainViewModel is not null)
                    {
                        _mainViewModel.RefreshProfile();
                        await _mainViewModel.InitializeAsync();
                    }
                }
                else
                {
                    _mainWindow.Close();
                }
            });
        }
        catch (Exception ex)
        {
            Services.GetRequiredService<IAppLogger>().Log($"Session change failed: {ex}");
        }
        finally
        {
            _authDialogOpen = false;
        }
    }
}
