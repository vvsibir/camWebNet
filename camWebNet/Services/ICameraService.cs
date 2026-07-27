namespace camWebNet.Services;

public interface ICameraService
{
    bool IsRunning { get; }
    bool IsConnected { get; }
    event Action<bool> ConnectionStateChanged;
    byte[]? GetLastFrame();
    Task StartAsync(CancellationToken cancellationToken);
    Task StopAsync();
}
