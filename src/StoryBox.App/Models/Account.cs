using System.ComponentModel.DataAnnotations;

namespace StoryBox.Models;

/// <summary>
/// A local STORYBOX account. Credentials never leave this computer; passwords are stored
/// only as PBKDF2-SHA256 hashes with an individual random salt.
/// </summary>
public class Account
{
    public int Id { get; set; }

    [Required, MaxLength(40)]
    public string Username { get; set; } = string.Empty;

    [Required, MaxLength(200)]
    public string Email { get; set; } = string.Empty;

    [Required, MaxLength(200)]
    public string PasswordHash { get; set; } = string.Empty;

    [Required, MaxLength(100)]
    public string PasswordSalt { get; set; } = string.Empty;

    public int PasswordIterations { get; set; } = 210_000;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime? LastLoginAt { get; set; }
}
