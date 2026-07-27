namespace camWebNet.Models;

public class ServerSettings
{
    public int Port { get; set; } = 8080;
    public int MaxConnections { get; set; } = 5;
    public int MJPEGQuality { get; set; } = 70;
}
