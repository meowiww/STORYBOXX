namespace StoryBox.Services;

/// <summary>
/// Central place for resolving writable application data. STORYBOX keeps user data next to the
/// application when that folder is writable (portable mode), otherwise in %LOCALAPPDATA%.
/// All relative user-provided paths are resolved and validated against this root.
/// </summary>
public sealed class AppPaths
{
    public const string AppFolderName = "STORYBOX";

    public AppPaths(string root)
    {
        Root = Path.GetFullPath(root);
        Covers = Path.Combine(Root, "Covers");
        Books = Path.Combine(Root, "Books");
        Videos = Path.Combine(Root, "Videos");
        Avatars = Path.Combine(Root, "Avatars");
        Backups = Path.Combine(Root, "Backups");
        Logs = Path.Combine(Root, "Logs");
        Temp = Path.Combine(Root, "Temp");
        DbPath = Path.Combine(Root, "storybox.db");
        SessionPath = Path.Combine(Root, "session.json");
        EnsureDirectories();
    }

    public string Root { get; }
    public string Covers { get; }
    public string Books { get; }
    public string Videos { get; }
    public string Avatars { get; }
    public string Backups { get; }
    public string Logs { get; }
    public string Temp { get; }
    public string DbPath { get; }
    public string SessionPath { get; }
    public string ConnectionString => $"Data Source={DbPath};Cache=Shared";

    public static AppPaths CreateDefault()
    {
        var env = Environment.GetEnvironmentVariable("STORYBOX_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(env))
        {
            try { return new AppPaths(env); }
            catch (Exception) { /* fall through */ }
        }

        var local = Path.Combine(AppContext.BaseDirectory, "Data");
        try
        {
            var paths = new AppPaths(local);
            var probe = Path.Combine(paths.Root, ".write-test");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return paths;
        }
        catch
        {
            var fallback = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                AppFolderName);
            return new AppPaths(fallback);
        }
    }

    public static string DemoBooksDirectory => Path.Combine(AppContext.BaseDirectory, "Assets", "DemoBooks");
    public static string DemoVideoDirectory => Path.Combine(AppContext.BaseDirectory, "Assets", "DemoVideo");

    public void EnsureDirectories()
    {
        foreach (var dir in new[] { Root, Covers, Books, Videos, Avatars, Backups, Logs, Temp })
        {
            Directory.CreateDirectory(dir);
        }
    }

    /// <summary>Resolves a relative path inside the data root. Returns null when the path escapes the root.</summary>
    public string? ResolveInside(string? relativeOrAbsolute)
    {
        if (string.IsNullOrWhiteSpace(relativeOrAbsolute)) return null;

        string full;
        try
        {
            full = Path.IsPathRooted(relativeOrAbsolute)
                ? Path.GetFullPath(relativeOrAbsolute)
                : Path.GetFullPath(Path.Combine(Root, relativeOrAbsolute));
        }
        catch
        {
            return null;
        }

        return IsInsideRoot(full) ? full : null;
    }

    public string? ResolveReadableFile(string? storedPath)
    {
        if (string.IsNullOrWhiteSpace(storedPath)) return null;

        // User-selected video files may live outside the data root. They are still validated on use.
        if (Path.IsPathRooted(storedPath))
        {
            var full = Path.GetFullPath(storedPath);
            return File.Exists(full) ? full : null;
        }

        var resolved = ResolveInside(storedPath);
        return resolved is not null && File.Exists(resolved) ? resolved : null;
    }

    /// <summary>Stores a path relative to the data root when possible, so backups remain portable.</summary>
    public string ToStoredPath(string absolutePath)
    {
        var full = Path.GetFullPath(absolutePath);
        if (!IsInsideRoot(full)) return full;

        return Path.GetRelativePath(Root, full).Replace('\\', '/');
    }

    public bool IsInsideRoot(string fullPath)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var normalizedRoot = Root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                             + Path.DirectorySeparatorChar;
        return fullPath.StartsWith(normalizedRoot, comparison);
    }

    public static string SafeFileName(string name, string fallback = "file")
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(c => invalid.Contains(c) || c is '\r' or '\n' ? '_' : c).ToArray()).Trim();
        if (string.IsNullOrWhiteSpace(cleaned)) cleaned = fallback;
        if (cleaned.Length > 120) cleaned = cleaned[..120];
        return cleaned;
    }

    public string LogPath => Path.Combine(Logs, "storybox.log");

    public void Log(string message)
    {
        try
        {
            Directory.CreateDirectory(Logs);
            File.AppendAllText(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {message}{Environment.NewLine}");
        }
        catch
        {
            // Logging must never take the application down.
        }
    }
}
