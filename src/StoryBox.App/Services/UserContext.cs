namespace StoryBox.Services;

/// <summary>
/// Holds the account whose data is currently visible. The DbContext applies this value
/// through global query filters, so every user-owned table is isolated per account.
/// </summary>
public interface IUserContext
{
    int? UserId { get; }
    void SetUser(int? accountId);
}

public sealed class UserContext : IUserContext
{
    /// <summary>
    /// A process-wide instance is used by the DbContext so the filters stay correct even
    /// when contexts are created by EF's pooled factory.
    /// </summary>
    public static UserContext Current { get; } = new();

    public int? UserId { get; private set; }

    public void SetUser(int? accountId) => UserId = accountId;
}
