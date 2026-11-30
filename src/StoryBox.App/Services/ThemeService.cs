using Avalonia;
using Avalonia.Styling;
using Avalonia.Threading;

namespace StoryBox.Services;

public interface IThemeService
{
    string CurrentTheme { get; }
    bool IsDark { get; }
    void Apply(string theme);
    event EventHandler? ThemeChanged;
}

public sealed class ThemeService : IThemeService
{
    public string CurrentTheme { get; private set; } = "Dark";

    public bool IsDark => CurrentTheme == "Dark" ||
                          (CurrentTheme == "System" && Application.Current?.ActualThemeVariant == ThemeVariant.Dark);

    public event EventHandler? ThemeChanged;

    public void Apply(string theme)
    {
        CurrentTheme = theme is "Dark" or "Light" or "System" ? theme : "Dark";
        void ApplyCore()
        {
            if (Application.Current is { } app)
            {
                app.RequestedThemeVariant = CurrentTheme switch
                {
                    "Dark" => ThemeVariant.Dark,
                    "Light" => ThemeVariant.Light,
                    _ => ThemeVariant.Default
                };
            }
            ThemeChanged?.Invoke(this, EventArgs.Empty);
        }

        if (Dispatcher.UIThread.CheckAccess()) ApplyCore();
        else Dispatcher.UIThread.Post(ApplyCore);
    }
}
