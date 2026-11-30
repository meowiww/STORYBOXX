using System.Net.NetworkInformation;

namespace StoryBox.Services;

public interface INetworkService
{
    bool IsOnline { get; }
    event EventHandler? StatusChanged;
}

public sealed class NetworkService : INetworkService, IDisposable
{
    public NetworkService()
    {
        NetworkChange.NetworkAvailabilityChanged += OnAvailabilityChanged;
    }

    public bool IsOnline
    {
        get
        {
            try { return NetworkInterface.GetIsNetworkAvailable(); }
            catch { return false; }
        }
    }

    public event EventHandler? StatusChanged;

    private void OnAvailabilityChanged(object? sender, NetworkAvailabilityEventArgs e)
        => StatusChanged?.Invoke(this, EventArgs.Empty);

    public void Dispose()
        => NetworkChange.NetworkAvailabilityChanged -= OnAvailabilityChanged;
}
