namespace camWebNet.Models;

public class AppSettings
{
    public CameraSettings Camera { get; set; } = new();
    public ServerSettings Server { get; set; } = new();
    public LoggingSettings Logging { get; set; } = new();
}
