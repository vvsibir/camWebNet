using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace camWebNet.Services;

public class VideoStreamHostedService : IHostedService
{
    private readonly ICameraService _cameraService;
    private readonly IStreamServer _streamServer;
    private readonly ILogger<VideoStreamHostedService> _logger;

    public VideoStreamHostedService(
        ICameraService cameraService,
        IStreamServer streamServer,
        ILogger<VideoStreamHostedService> logger)
    {
        _cameraService = cameraService;
        _streamServer = streamServer;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Starting video stream service...");
        await _cameraService.StartAsync(cancellationToken);
        await _streamServer.StartAsync(cancellationToken);
        _logger.LogInformation("Video stream service started");
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Stopping video stream service...");
        await _streamServer.StopAsync();
        await _cameraService.StopAsync();
        _logger.LogInformation("Video stream service stopped");
    }
}
