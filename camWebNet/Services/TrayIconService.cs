using System.Drawing;
using camWebNet.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace camWebNet.Services;

public class TrayIconService : IDisposable
{
    private readonly ILogger<TrayIconService> _logger;
    private readonly ServerSettings _serverSettings;
    private readonly ICameraService _cameraService;
    private NotifyIcon? _notifyIcon;
    private ContextMenuStrip? _contextMenu;
    private Icon? _greenIcon;
    private Icon? _redIcon;

    public TrayIconService(
        ILogger<TrayIconService> logger,
        IOptions<ServerSettings> serverSettings,
        ICameraService cameraService)
    {
        _logger = logger;
        _serverSettings = serverSettings.Value;
        _cameraService = cameraService;
    }

    public void Initialize()
    {
        _greenIcon = CreateIcon(Color.Lime);
        _redIcon = CreateIcon(Color.Red);

        _contextMenu = new ContextMenuStrip();
        var statusItem = new ToolStripMenuItem("Показать статус");
        statusItem.Click += (_, _) => ShowStatus();
        var restartItem = new ToolStripMenuItem("Перезапустить");
        restartItem.Click += (_, _) => OnRestart?.Invoke();
        var settingsItem = new ToolStripMenuItem("Открыть настройки");
        settingsItem.Click += (_, _) => OnOpenSettings?.Invoke();
        var exitItem = new ToolStripMenuItem("Выход");
        exitItem.Click += (_, _) => OnExit?.Invoke();

        _contextMenu.Items.AddRange([statusItem, restartItem, settingsItem, exitItem]);

        _notifyIcon = new NotifyIcon
        {
            Icon = _greenIcon,
            Text = $"IP Camera Stream\nhttp://localhost:{_serverSettings.Port}",
            ContextMenuStrip = _contextMenu,
            Visible = true
        };

        _cameraService.ConnectionStateChanged += OnConnectionStateChanged;
        UpdateIcon(_cameraService.IsConnected);
    }

    public event Action? OnRestart;
    public event Action? OnOpenSettings;
    public event Action? OnExit;

    private void OnConnectionStateChanged(bool connected)
    {
        UpdateIcon(connected);
        if (!connected)
        {
            _notifyIcon!.ShowBalloonTip(3000, "IP Camera", "Camera disconnected!", ToolTipIcon.Warning);
        }
        else
        {
            _notifyIcon!.ShowBalloonTip(3000, "IP Camera", "Camera connected", ToolTipIcon.Info);
        }
    }

    private void UpdateIcon(bool connected)
    {
        _notifyIcon!.Icon = connected ? _greenIcon : _redIcon;
    }

    private void ShowStatus()
    {
        var ip = GetLocalIpAddress();
        var status = _cameraService.IsConnected ? "Connected" : "Disconnected";
        _notifyIcon!.ShowBalloonTip(5000, "IP Camera Status",
            $"Status: {status}\nURL: http://{ip}:{_serverSettings.Port}\nConnections: active",
            ToolTipIcon.Info);
    }

    private static string GetLocalIpAddress()
    {
        try
        {
            var host = System.Net.Dns.GetHostEntry(System.Net.Dns.GetHostName());
            var ip = host.AddressList.FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork);
            return ip?.ToString() ?? "localhost";
        }
        catch
        {
            return "localhost";
        }
    }

    private static Icon CreateIcon(Color color)
    {
        using var bitmap = new Bitmap(16, 16);
        using var g = Graphics.FromImage(bitmap);
        g.Clear(color);
        var hIcon = bitmap.GetHicon();
        return Icon.FromHandle(hIcon);
    }

    public void Dispose()
    {
        _cameraService.ConnectionStateChanged -= OnConnectionStateChanged;
        if (_notifyIcon != null) _notifyIcon.Visible = false;
        _notifyIcon?.Dispose();
        _contextMenu?.Dispose();
        _greenIcon?.Dispose();
        _redIcon?.Dispose();
    }
}
