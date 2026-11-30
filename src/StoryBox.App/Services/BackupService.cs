using System.IO.Compression;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using StoryBox.Data;

namespace StoryBox.Services;

public sealed record BackupInfo(string FullPath, string FileName, DateTime Created, long SizeBytes)
{
    public string SizeText => SizeBytes > 1024 * 1024
        ? $"{SizeBytes / 1024.0 / 1024.0:0.0} MB"
        : $"{Math.Max(1, SizeBytes / 1024)} KB";

    public string CreatedText => Created.ToString("dd MMM yyyy · HH:mm");
}

public interface IBackupService
{
    Task<BackupInfo> CreateAsync(CancellationToken ct = default);
    Task<IReadOnlyList<BackupInfo>> ListAsync();
    Task<string> RestoreAsync(string backupPath, CancellationToken ct = default);
    Task DeleteAsync(string backupPath);
}

/// <summary>
/// User-initiated backups of the SQLite database, covers, imported books and avatars.
/// Zip entries are validated on restore to prevent path traversal, and the current database is
/// copied aside before any restore.
/// </summary>
public sealed class BackupService(AppPaths paths, IAppLogger logger) : IBackupService
{
    private static readonly string[] DataFolders = ["Covers", "Books", "Avatars"];

    public async Task<BackupInfo> CreateAsync(CancellationToken ct = default)
    {
        Directory.CreateDirectory(paths.Backups);
        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        string fileName = $"storybox-backup-{stamp}.zip";
        string target = Path.Combine(paths.Backups, fileName);
        string staging = Path.Combine(Path.GetTempPath(), $"storybox-backup-{Guid.NewGuid():N}");

        try
        {
            Directory.CreateDirectory(staging);

            string dbCopy = Path.Combine(staging, "storybox.db");
            await using (var source = new SqliteConnection(paths.ConnectionString))
            await using (var destination = new SqliteConnection($"Data Source={dbCopy};Mode=ReadWriteCreate;Pooling=False"))
            {
                await source.OpenAsync(ct);
                await destination.OpenAsync(ct);
                source.BackupDatabase(destination);
            }

            foreach (string folder in DataFolders)
            {
                string sourceDir = Path.Combine(paths.Root, folder);
                if (!Directory.Exists(sourceDir)) continue;
                CopyDirectory(sourceDir, Path.Combine(staging, folder), ct);
            }

            var manifest = new
            {
                app = "STORYBOX",
                version = "1.0.0",
                createdAtUtc = DateTime.UtcNow,
                database = "storybox.db",
                note = "Local STORYBOX data backup. Restore only backups you created."
            };
            await File.WriteAllTextAsync(Path.Combine(staging, "manifest.json"),
                JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }), ct);

            if (File.Exists(target)) File.Delete(target);
            ZipFile.CreateFromDirectory(staging, target, CompressionLevel.Optimal, includeBaseDirectory: false);

            var info = new FileInfo(target);
            logger.Log($"Backup created: {fileName} ({info.Length} bytes).");
            PruneOldBackups();
            return new BackupInfo(target, fileName, info.CreationTime, info.Length);
        }
        catch (Exception ex)
        {
            logger.Log($"Backup creation failed: {ex}");
            throw new BackupException("The backup could not be created. Check free disk space and folder permissions.");
        }
        finally
        {
            TryDeleteDirectory(staging);
        }
    }

    public Task<IReadOnlyList<BackupInfo>> ListAsync()
    {
        try
        {
            if (!Directory.Exists(paths.Backups)) return Task.FromResult<IReadOnlyList<BackupInfo>>([]);
            var list = Directory.EnumerateFiles(paths.Backups, "storybox-backup-*.zip")
                .Select(path => new FileInfo(path))
                .Where(f => f.Exists)
                .OrderByDescending(f => f.CreationTimeUtc)
                .Select(f => new BackupInfo(f.FullName, f.Name, f.CreationTime, f.Length))
                .ToList();
            return Task.FromResult<IReadOnlyList<BackupInfo>>(list);
        }
        catch (Exception ex)
        {
            logger.Log($"Backup listing failed: {ex.Message}");
            return Task.FromResult<IReadOnlyList<BackupInfo>>([]);
        }
    }

    public async Task<string> RestoreAsync(string backupPath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(backupPath) || !File.Exists(backupPath))
            throw new BackupException("The selected backup file does not exist.");
        if (!string.Equals(Path.GetExtension(backupPath), ".zip", StringComparison.OrdinalIgnoreCase))
            throw new BackupException("STORYBOX backups must be .zip files.");

        string staging = Path.Combine(Path.GetTempPath(), $"storybox-restore-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(staging);
            await Task.Run(() => ExtractSafely(backupPath, staging), ct);

            string restoredDb = Path.Combine(staging, "storybox.db");
            if (!File.Exists(restoredDb) || !LooksLikeSqlite(restoredDb))
                throw new BackupException("This archive does not contain a valid STORYBOX database.");

            string safetyCopy = Path.Combine(paths.Backups, $"pre-restore-{DateTime.Now:yyyyMMdd-HHmmss}.db");
            Directory.CreateDirectory(paths.Backups);
            if (File.Exists(paths.DbPath)) File.Copy(paths.DbPath, safetyCopy, overwrite: true);

            SqliteConnection.ClearAllPools();
            File.Copy(restoredDb, paths.DbPath, overwrite: true);

            foreach (string folder in DataFolders)
            {
                string sourceDir = Path.Combine(staging, folder);
                if (Directory.Exists(sourceDir))
                    CopyDirectory(sourceDir, Path.Combine(paths.Root, folder), ct);
            }

            logger.Log($"Backup restored from {Path.GetFileName(backupPath)}. Safety copy: {safetyCopy}");
            return "Restore completed. Close and reopen STORYBOX to reload the restored library.";
        }
        catch (BackupException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.Log($"Backup restore failed: {ex}");
            throw new BackupException("The backup could not be restored. The current library was preserved where possible.");
        }
        finally
        {
            TryDeleteDirectory(staging);
        }
    }

    public Task DeleteAsync(string backupPath)
    {
        try
        {
            var full = Path.GetFullPath(backupPath);
            if (!paths.IsInsideRoot(full) || !File.Exists(full))
                throw new BackupException("Only backups inside the STORYBOX data folder can be deleted.");
            File.Delete(full);
            return Task.CompletedTask;
        }
        catch (BackupException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.Log($"Backup deletion failed: {ex.Message}");
            throw new BackupException("The backup could not be deleted.");
        }
    }

    private static void ExtractSafely(string archivePath, string destination)
    {
        string root = Path.GetFullPath(destination).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        using var archive = ZipFile.OpenRead(archivePath);
        foreach (var entry in archive.Entries)
        {
            string name = entry.FullName.Replace('\\', '/');
            if (string.IsNullOrWhiteSpace(name)) continue;
            if (name.StartsWith('/') || name.Contains(':') || name.Split('/').Any(p => p == ".."))
                throw new BackupException("The backup contains an unsafe path and was not restored.");

            string target = Path.GetFullPath(Path.Combine(destination, name));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new BackupException("The backup contains an unsafe path and was not restored.");

            if (string.IsNullOrEmpty(entry.Name))
            {
                Directory.CreateDirectory(target);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);
        }
    }

    private static bool LooksLikeSqlite(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            Span<byte> header = stackalloc byte[16];
            if (stream.Read(header) < 16) return false;
            return System.Text.Encoding.ASCII.GetString(header) == "SQLite format 3\u0000";
        }
        catch
        {
            return false;
        }
    }

    private static void CopyDirectory(string source, string destination, CancellationToken ct)
    {
        Directory.CreateDirectory(destination);
        foreach (string file in Directory.EnumerateFiles(source))
        {
            ct.ThrowIfCancellationRequested();
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), overwrite: true);
        }
        foreach (string dir in Directory.EnumerateDirectories(source))
        {
            ct.ThrowIfCancellationRequested();
            CopyDirectory(dir, Path.Combine(destination, Path.GetFileName(dir)), ct);
        }
    }

    private void PruneOldBackups()
    {
        try
        {
            var old = Directory.EnumerateFiles(paths.Backups, "storybox-backup-*.zip")
                .Select(p => new FileInfo(p))
                .OrderByDescending(f => f.CreationTimeUtc)
                .Skip(10)
                .ToList();
            foreach (var file in old) file.Delete();
        }
        catch (Exception ex)
        {
            logger.Log($"Old backup pruning skipped: {ex.Message}");
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch { /* Best effort cleanup of the temporary folder. */ }
    }
}

public sealed class BackupException(string message) : Exception(message);

public interface IDataMaintenanceService
{
    Task ClearAllActivityAsync(CancellationToken ct = default);
    Task VacuumAsync(CancellationToken ct = default);
    long GetDatabaseSize();
}

public sealed class DataMaintenanceService(
    IDbContextFactory<StoryBoxDbContext> factory,
    AppPaths paths,
    IAppLogger logger) : IDataMaintenanceService
{
    public async Task ClearAllActivityAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Bookmarks.ExecuteDeleteAsync(ct);
        await db.Notes.ExecuteDeleteAsync(ct);
        await db.Reviews.ExecuteDeleteAsync(ct);
        await db.ReadingProgress.ExecuteDeleteAsync(ct);
        await db.WatchingProgress.ExecuteDeleteAsync(ct);
        await db.ReadingHistory.ExecuteDeleteAsync(ct);
        await db.WatchingHistory.ExecuteDeleteAsync(ct);
        await db.FavoriteItems.ExecuteDeleteAsync(ct);
        await db.LibraryItems.ExecuteDeleteAsync(ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        logger.Log("All local activity was cleared at the user's request.");
    }

    public async Task VacuumAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await db.Database.ExecuteSqlRawAsync("VACUUM;", ct);
        logger.Log("Database vacuum completed.");
    }

    public long GetDatabaseSize()
    {
        try { return new FileInfo(paths.DbPath).Length; }
        catch { return 0; }
    }
}
