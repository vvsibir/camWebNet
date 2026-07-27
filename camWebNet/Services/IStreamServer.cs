namespace camWebNet.Services;

public interface IStreamServer
{
    bool IsRunning { get; }
    Task StartAsync(CancellationToken cancellationToken);
    Task StopAsync();
}
