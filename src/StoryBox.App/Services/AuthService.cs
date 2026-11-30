using System.Net.Mail;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StoryBox.Data;
using StoryBox.Models;

namespace StoryBox.Services;

public enum AuthError
{
    None,
    EmptyFields,
    InvalidUsername,
    InvalidEmail,
    PasswordTooShort,
    PasswordMismatch,
    UsernameTaken,
    EmailTaken,
    InvalidCredentials,
    WrongPassword,
    SamePassword,
    NotSignedIn,
    Unexpected
}

public sealed record AuthResult(bool Success, AuthError Error, Account? Account)
{
    public static AuthResult Ok(Account account) => new(true, AuthError.None, account);
    public static AuthResult Fail(AuthError error) => new(false, error, null);
}

public interface IAuthService
{
    Account? CurrentAccount { get; }
    bool IsAuthenticated { get; }
    int? UserId { get; }
    event EventHandler? StateChanged;

    Task<AuthResult> RegisterAsync(string username, string email, string password, string confirmPassword,
        CancellationToken ct = default);
    Task<AuthResult> SignInAsync(string identity, string password, CancellationToken ct = default);
    Task<AuthResult> ChangePasswordAsync(string currentPassword, string newPassword, string confirmPassword,
        CancellationToken ct = default);
    Task LogoutAsync(CancellationToken ct = default);
    Task<bool> RestoreSessionAsync(CancellationToken ct = default);
    Task<Account?> GetCurrentAccountAsync(CancellationToken ct = default);
}

public sealed class AuthService(
    IDbContextFactory<StoryBoxDbContext> factory,
    IUserContext userContext,
    AppPaths paths,
    IAppLogger logger) : IAuthService
{
    private const int Iterations = 210_000;
    private const int SaltBytes = 16;
    private const int HashBytes = 32;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public Account? CurrentAccount { get; private set; }
    public bool IsAuthenticated => CurrentAccount is not null;
    public int? UserId => userContext.UserId;

    public event EventHandler? StateChanged;

    public async Task<AuthResult> RegisterAsync(string username, string email, string password,
        string confirmPassword, CancellationToken ct = default)
    {
        username = (username ?? string.Empty).Trim();
        email = (email ?? string.Empty).Trim();

        var validation = ValidateRegistration(username, email, password, confirmPassword);
        if (validation != AuthError.None) return AuthResult.Fail(validation);

        await _gate.WaitAsync(ct);
        try
        {
            await using var db = await factory.CreateDbContextAsync(ct);
            if (await db.Accounts.AnyAsync(a => a.Username == username, ct))
                return AuthResult.Fail(AuthError.UsernameTaken);
            if (await db.Accounts.AnyAsync(a => a.Email == email, ct))
                return AuthResult.Fail(AuthError.EmailTaken);

            bool firstAccount = !await db.Accounts.AnyAsync(ct);
            var (hash, salt) = HashPassword(password);
            var account = new Account
            {
                Username = username,
                Email = email,
                PasswordHash = hash,
                PasswordSalt = salt,
                PasswordIterations = Iterations,
                CreatedAt = DateTime.UtcNow,
                LastLoginAt = DateTime.UtcNow
            };

            // The very first account adopts data created before accounts existed.
            if (firstAccount) account.Id = 1;

            db.Accounts.Add(account);
            await db.SaveChangesAsync(ct);

            userContext.SetUser(account.Id);
            await EnsureUserDataAsync(db, account, ct);
            await db.SaveChangesAsync(ct);

            CurrentAccount = account;
            await WriteSessionAsync(account.Id, ct);
            StateChanged?.Invoke(this, EventArgs.Empty);
            return AuthResult.Ok(account);
        }
        catch (Exception ex)
        {
            logger.Log($"Registration failed: {ex}");
            return AuthResult.Fail(AuthError.Unexpected);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<AuthResult> SignInAsync(string identity, string password, CancellationToken ct = default)
    {
        identity = (identity ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(identity) || string.IsNullOrEmpty(password))
            return AuthResult.Fail(AuthError.EmptyFields);

        await _gate.WaitAsync(ct);
        try
        {
            await using var db = await factory.CreateDbContextAsync(ct);
            var account = await db.Accounts.FirstOrDefaultAsync(a => a.Username == identity || a.Email == identity, ct);
            if (account is null || !VerifyPassword(password, account))
                return AuthResult.Fail(AuthError.InvalidCredentials);

            account.LastLoginAt = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);

            userContext.SetUser(account.Id);
            await EnsureUserDataAsync(db, account, ct);
            await db.SaveChangesAsync(ct);

            CurrentAccount = account;
            await WriteSessionAsync(account.Id, ct);
            StateChanged?.Invoke(this, EventArgs.Empty);
            return AuthResult.Ok(account);
        }
        catch (Exception ex)
        {
            logger.Log($"Sign in failed: {ex}");
            return AuthResult.Fail(AuthError.Unexpected);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<AuthResult> ChangePasswordAsync(string currentPassword, string newPassword,
        string confirmPassword, CancellationToken ct = default)
    {
        if (CurrentAccount is null) return AuthResult.Fail(AuthError.NotSignedIn);
        if (string.IsNullOrEmpty(currentPassword) || string.IsNullOrEmpty(newPassword) ||
            string.IsNullOrEmpty(confirmPassword))
            return AuthResult.Fail(AuthError.EmptyFields);
        if (newPassword.Length < 8) return AuthResult.Fail(AuthError.PasswordTooShort);
        if (!string.Equals(newPassword, confirmPassword, StringComparison.Ordinal))
            return AuthResult.Fail(AuthError.PasswordMismatch);

        await _gate.WaitAsync(ct);
        try
        {
            await using var db = await factory.CreateDbContextAsync(ct);
            var account = await db.Accounts.FirstOrDefaultAsync(a => a.Id == CurrentAccount.Id, ct);
            if (account is null) return AuthResult.Fail(AuthError.NotSignedIn);
            if (!VerifyPassword(currentPassword, account)) return AuthResult.Fail(AuthError.WrongPassword);
            if (VerifyPassword(newPassword, account)) return AuthResult.Fail(AuthError.SamePassword);

            var (hash, salt) = HashPassword(newPassword);
            account.PasswordHash = hash;
            account.PasswordSalt = salt;
            account.PasswordIterations = Iterations;
            await db.SaveChangesAsync(ct);

            CurrentAccount = account;
            return AuthResult.Ok(account);
        }
        catch (Exception ex)
        {
            logger.Log($"Change password failed: {ex}");
            return AuthResult.Fail(AuthError.Unexpected);
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task LogoutAsync(CancellationToken ct = default)
    {
        CurrentAccount = null;
        userContext.SetUser(null);
        try
        {
            if (File.Exists(paths.SessionPath)) File.Delete(paths.SessionPath);
        }
        catch (Exception ex)
        {
            logger.Log($"Session cleanup failed: {ex.Message}");
        }
        StateChanged?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    public async Task<bool> RestoreSessionAsync(CancellationToken ct = default)
    {
        try
        {
            if (!File.Exists(paths.SessionPath)) return false;
            var json = await File.ReadAllTextAsync(paths.SessionPath, ct);
            var session = JsonSerializer.Deserialize<SessionFile>(json);
            if (session is null || session.AccountId <= 0) return false;

            await using var db = await factory.CreateDbContextAsync(ct);
            var account = await db.Accounts.FirstOrDefaultAsync(a => a.Id == session.AccountId, ct);
            if (account is null) return false;

            userContext.SetUser(account.Id);
            await EnsureUserDataAsync(db, account, ct);
            await db.SaveChangesAsync(ct);

            CurrentAccount = account;
            StateChanged?.Invoke(this, EventArgs.Empty);
            return true;
        }
        catch (Exception ex)
        {
            logger.Log($"Session restore failed: {ex.Message}");
            try { File.Delete(paths.SessionPath); } catch { /* ignore */ }
            return false;
        }
    }

    public async Task<Account?> GetCurrentAccountAsync(CancellationToken ct = default)
    {
        if (CurrentAccount is null) return null;
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == CurrentAccount.Id, ct);
    }

    private static AuthError ValidateRegistration(string username, string email, string password, string confirm)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(email) ||
            string.IsNullOrEmpty(password) || string.IsNullOrEmpty(confirm))
            return AuthError.EmptyFields;
        if (username.Length is < 3 or > 40 || !username.All(c => char.IsLetterOrDigit(c) || c is '.' or '_' or '-'))
            return AuthError.InvalidUsername;
        if (email.Length > 200 || !MailAddress.TryCreate(email, out var parsed) || parsed.Address != email)
            return AuthError.InvalidEmail;
        if (password.Length < 8) return AuthError.PasswordTooShort;
        if (!string.Equals(password, confirm, StringComparison.Ordinal)) return AuthError.PasswordMismatch;
        return AuthError.None;
    }

    private async Task EnsureUserDataAsync(StoryBoxDbContext db, Account account, CancellationToken ct)
    {
        if (!await db.UserProfiles.AnyAsync(ct))
        {
            db.UserProfiles.Add(new UserProfile
            {
                OwnerId = account.Id,
                Name = account.Username,
                CreatedAt = account.CreatedAt
            });
        }

        if (!await db.UserSettings.AnyAsync(ct))
        {
            db.UserSettings.Add(new UserSettings
            {
                OwnerId = account.Id,
                Language = "Russian",
                Theme = "Dark"
            });
        }
    }

    private static (string Hash, string Salt) HashPassword(string password)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(SaltBytes);
        byte[] hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, HashBytes);
        return (Convert.ToBase64String(hash), Convert.ToBase64String(salt));
    }

    private static bool VerifyPassword(string password, Account account)
    {
        try
        {
            byte[] salt = Convert.FromBase64String(account.PasswordSalt);
            byte[] expected = Convert.FromBase64String(account.PasswordHash);
            if (expected.Length == 0) return false;
            byte[] actual = Rfc2898DeriveBytes.Pbkdf2(password, salt,
                Math.Max(10_000, account.PasswordIterations), HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch
        {
            return false;
        }
    }

    private async Task WriteSessionAsync(int accountId, CancellationToken ct)
    {
        try
        {
            var json = JsonSerializer.Serialize(new SessionFile { AccountId = accountId });
            await File.WriteAllTextAsync(paths.SessionPath, json, ct);
        }
        catch (Exception ex)
        {
            logger.Log($"Session save failed: {ex.Message}");
        }
    }

    private sealed class SessionFile
    {
        public int AccountId { get; set; }
    }
}
