using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace StoryBox.Services;

/// <summary>Thin wrapper around Avalonia's storage provider and small modal dialogs.</summary>
public interface IDialogService
{
    void Attach(TopLevel topLevel);
    Task<string?> PickBookFileAsync();
    Task<string?> PickImageAsync();
    Task<string?> PickVideoAsync();
    Task<string?> PickBackupAsync();
    Task<string?> PickFolderAsync(string title);
    Task<string?> SaveFileAsync(string title, string suggestedName, FilePickerFileType type);
    Task<bool> ConfirmAsync(string title, string message, string confirmLabel = "Confirm", bool danger = false);
    Task<string?> PromptAsync(string title, string message, string? initial = null,
        string? watermark = null, int maxLength = 200, bool multiline = false);
    Task ShowMessageAsync(string title, string message);
    Task<bool> ChangePasswordAsync();
    FilePickerFileType BackupFileType { get; }
}

public sealed class DialogService(IAuthService auth) : IDialogService
{
    private TopLevel? _topLevel;

    public FilePickerFileType BackupFileType { get; } = new("STORYBOX backup")
    {
        Patterns = ["*.storybox.zip", "*.zip"]
    };

    public void Attach(TopLevel topLevel) => _topLevel = topLevel;

    public Task<string?> PickBookFileAsync() => PickAsync("Choose a book file", new FilePickerFileType("Books")
    {
        Patterns = ["*.txt", "*.epub"],
        MimeTypes = ["text/plain", "application/epub+zip"]
    });

    public Task<string?> PickImageAsync() => PickAsync("Choose an avatar image", FilePickerFileTypes.ImageAll);

    public Task<string?> PickVideoAsync() => PickAsync("Choose a video file", new FilePickerFileType("Video")
    {
        Patterns = ["*.mp4", "*.mkv", "*.webm", "*.avi", "*.mov", "*.m4v", "*.ogv", "*.wmv", "*.flv"],
        MimeTypes = ["video/*"]
    });

    public Task<string?> PickBackupAsync() => PickAsync("Choose a STORYBOX backup", BackupFileType, allowAny: true);

    private async Task<string?> PickAsync(string title, FilePickerFileType type, bool allowAny = false)
    {
        if (_topLevel?.StorageProvider is not { CanOpen: true } storage) return null;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = allowAny ? [type, FilePickerFileTypes.All] : [type]
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    public async Task<string?> PickFolderAsync(string title)
    {
        if (_topLevel?.StorageProvider is not { CanPickFolder: true } storage) return null;
        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false
        });
        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }

    public async Task<string?> SaveFileAsync(string title, string suggestedName, FilePickerFileType type)
    {
        if (_topLevel?.StorageProvider is not { CanSave: true } storage) return null;
        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedName,
            DefaultExtension = "zip",
            FileTypeChoices = [type],
            ShowOverwritePrompt = true
        });
        return file?.TryGetLocalPath();
    }

    public async Task<bool> ConfirmAsync(string title, string message, string confirmLabel = "Confirm", bool danger = false)
    {
        if (_topLevel is not Window owner) return false;

        var result = false;
        var dialog = CreateDialog(title, 440);

        var stack = new StackPanel { Spacing = 18 };
        stack.Children.Add(new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 13,
            LineHeight = 21,
            Foreground = Brush("TextSecondary")
        });

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 10
        };
        var cancel = new Button { Content = "Cancel", Classes = { "secondary" } };
        cancel.Click += (_, _) => dialog.Close(false);
        var confirm = new Button
        {
            Content = confirmLabel,
            Classes = { danger ? "danger" : "primary" }
        };
        confirm.Click += (_, _) => { result = true; dialog.Close(true); };
        buttons.Children.Add(cancel);
        buttons.Children.Add(confirm);

        stack.Children.Add(buttons);
        dialog.Content = new Border { Padding = new Thickness(26), Child = stack };
        await dialog.ShowDialog(owner);
        return result;
    }

    public async Task<string?> PromptAsync(string title, string message, string? initial = null,
        string? watermark = null, int maxLength = 200, bool multiline = false)
    {
        if (_topLevel is not Window owner) return null;

        var dialog = CreateDialog(title, 480);
        var input = new TextBox
        {
            Text = initial ?? string.Empty,
            Watermark = watermark,
            MaxLength = Math.Clamp(maxLength, 1, 12000),
            AcceptsReturn = multiline,
            TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
            MinHeight = multiline ? 116 : 38,
            VerticalContentAlignment = multiline ? VerticalAlignment.Top : VerticalAlignment.Center
        };

        string? result = null;
        var stack = new StackPanel { Spacing = 14 };
        stack.Children.Add(new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 13,
            LineHeight = 20,
            Foreground = Brush("TextSecondary")
        });
        stack.Children.Add(input);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 10
        };
        var cancel = new Button { Content = "Cancel", Classes = { "secondary" } };
        cancel.Click += (_, _) => dialog.Close(null);
        var save = new Button { Content = "Save", Classes = { "primary" } };
        save.Click += (_, _) =>
        {
            result = input.Text?.Trim() ?? string.Empty;
            dialog.Close(result);
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);

        stack.Children.Add(buttons);
        dialog.Content = new Border { Padding = new Thickness(26), Child = stack };

        input.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && !multiline)
            {
                result = input.Text?.Trim() ?? string.Empty;
                dialog.Close(result);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                dialog.Close(null);
                e.Handled = true;
            }
        };

        dialog.Opened += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            input.Focus();
            input.CaretIndex = input.Text?.Length ?? 0;
        });

        await dialog.ShowDialog(owner);
        return result;
    }

    public async Task ShowMessageAsync(string title, string message)
    {
        if (_topLevel is not Window owner) return;

        var dialog = CreateDialog(title, 440);
        var stack = new StackPanel { Spacing = 18 };
        stack.Children.Add(new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 13,
            LineHeight = 21,
            Foreground = Brush("TextSecondary")
        });
        var close = new Button
        {
            Content = "Close",
            Classes = { "primary" },
            HorizontalAlignment = HorizontalAlignment.Right
        };
        close.Click += (_, _) => dialog.Close();
        stack.Children.Add(close);
        dialog.Content = new Border { Padding = new Thickness(26), Child = stack };
        await dialog.ShowDialog(owner);
    }

    public async Task<bool> ChangePasswordAsync()
    {
        if (_topLevel is not Window owner) return false;

        var dialog = CreateDialog("Change password", 460);
        var stack = new StackPanel { Spacing = 12 };

        TextBox PasswordBox(string watermark) => new()
        {
            Watermark = watermark,
            PasswordChar = '●',
            MinHeight = 40,
            Padding = new Thickness(10, 8)
        };

        var current = PasswordBox("Current password");
        var next = PasswordBox("New password (at least 8 characters)");
        var confirm = PasswordBox("Repeat the new password");
        var error = new TextBlock
        {
            Foreground = Brush("Danger"),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            IsVisible = false
        };

        stack.Children.Add(new TextBlock
        {
            Text = "Your password protects this local account. It is stored only as a salted PBKDF2 hash.",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12.5,
            LineHeight = 20,
            Foreground = Brush("TextSecondary")
        });
        stack.Children.Add(current);
        stack.Children.Add(next);
        stack.Children.Add(confirm);
        stack.Children.Add(error);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 10
        };
        var cancel = new Button { Content = "Cancel", Classes = { "secondary" } };
        cancel.Click += (_, _) => dialog.Close(false);
        var save = new Button { Content = "Update password", Classes = { "primary" } };
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        stack.Children.Add(buttons);

        bool success = false;
        save.Click += async (_, _) =>
        {
            error.IsVisible = false;
            save.IsEnabled = false;
            try
            {
                var result = await auth.ChangePasswordAsync(current.Text ?? string.Empty,
                    next.Text ?? string.Empty, confirm.Text ?? string.Empty);
                if (!result.Success)
                {
                    error.Text = result.Error switch
                    {
                        AuthError.EmptyFields => "Fill in all three fields.",
                        AuthError.PasswordTooShort => "The new password must contain at least 8 characters.",
                        AuthError.PasswordMismatch => "The new passwords do not match.",
                        AuthError.WrongPassword => "The current password is incorrect.",
                        AuthError.SamePassword => "Choose a password different from the current one.",
                        AuthError.NotSignedIn => "Sign in again to change the password.",
                        _ => "The password could not be changed. Please try again."
                    };
                    error.IsVisible = true;
                    return;
                }

                success = true;
                dialog.Close(true);
            }
            finally
            {
                save.IsEnabled = true;
            }
        };

        dialog.Content = new Border { Padding = new Thickness(26), Child = stack };
        dialog.Opened += (_, _) => Dispatcher.UIThread.Post(() => current.Focus());
        await dialog.ShowDialog(owner);
        return success;
    }

    private static Window CreateDialog(string title, double width) => new()
    {
        Title = title,
        Width = width,
        SizeToContent = SizeToContent.Height,
        CanResize = false,
        ShowInTaskbar = false,
        WindowStartupLocation = WindowStartupLocation.CenterOwner,
        Background = Brush("AppBackground") ?? Brushes.White,
        Content = new Border()
    };

    private static IBrush? Brush(string key)
    {
        try
        {
            if (Application.Current is { } app && app.Resources.TryGetResource(key, null, out var value)
                && value is IBrush brush) return brush;
        }
        catch
        {
            // The default brush is a safe fallback.
        }
        return null;
    }
}
