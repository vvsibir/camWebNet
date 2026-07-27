using System.Net;
using System.Text;
using camWebNet.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace camWebNet.Services;

public class StreamServer : IStreamServer, IDisposable
{
    private readonly ILogger<StreamServer> _logger;
    private readonly ServerSettings _settings;
    private readonly ICameraService _cameraService;
    private HttpListener? _listener;
    private Thread? _serverThread;
    private volatile bool _running;
    private int _activeConnections;
    private readonly SemaphoreSlim _connectionSemaphore;

    private static readonly byte[] HtmlPage = Encoding.UTF8.GetBytes($"""
        <!DOCTYPE html>
        <html>
        <head><title>IP Camera Stream</title></head>
        <body style="margin:0;background:#000;display:flex;justify-content:center;align-items:center;height:100vh">
            <img src="/stream" style="max-width:100%;max-height:100%" />
        </body>
        </html>
        """);

    public bool IsRunning => _running;

    public StreamServer(
        ILogger<StreamServer> logger,
        IOptions<ServerSettings> settings,
        ICameraService cameraService)
    {
        _logger = logger;
        _settings = settings.Value;
        _cameraService = cameraService;
        _connectionSemaphore = new SemaphoreSlim(_settings.MaxConnections);
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _running = true;
        _listener = new HttpListener();
        _listener.Prefixes.Add($"http://+:{_settings.Port}/");
        try
        {
            _listener.Start();
            _logger.LogInformation("HTTP server started on port {Port}", _settings.Port);

            var ip = GetLocalIpAddress();
            _logger.LogInformation("Stream available at http://{Ip}:{Port}", ip, _settings.Port);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to start HTTP listener on port {Port}", _settings.Port);
            _listener = new HttpListener();
            _listener.Prefixes.Add($"http://localhost:{_settings.Port}/");
            _listener.Start();
            _logger.LogInformation("HTTP server started on http://localhost:{Port}", _settings.Port);
        }

        _serverThread = new Thread(AcceptLoop) { IsBackground = true, Name = "HttpServer" };
        _serverThread.Start();
        return Task.CompletedTask;
    }

    public Task StopAsync()
    {
        _running = false;
        try { _listener?.Stop(); } catch { }
        _serverThread?.Join(TimeSpan.FromSeconds(3));
        _connectionSemaphore.Dispose();
        return Task.CompletedTask;
    }

    private void AcceptLoop()
    {
        while (_running)
        {
            try
            {
                var context = _listener!.GetContext();
                ThreadPool.QueueUserWorkItem(HandleRequest!, context);
            }
            catch (HttpListenerException) when (!_running)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error accepting connection");
            }
        }
    }

    private void HandleRequest(object state)
    {
        var context = (HttpListenerContext)state;
        var request = context.Request;
        var response = context.Response;

        response.Headers.Add("Cache-Control", "no-cache");
        response.Headers.Add("Access-Control-Allow-Origin", "*");

        if (request.Url?.AbsolutePath == "/stream")
        {
            HandleStreamRequest(context);
        }
        else
        {
            HandleHtmlRequest(context);
        }
    }

    private void HandleHtmlRequest(HttpListenerContext context)
    {
        var response = context.Response;
        response.ContentType = "text/html; charset=utf-8";
        response.ContentLength64 = HtmlPage.Length;
        response.OutputStream.Write(HtmlPage, 0, HtmlPage.Length);
        response.OutputStream.Close();
    }

    private void HandleStreamRequest(HttpListenerContext context)
    {
        if (!_connectionSemaphore.Wait(0))
        {
            _logger.LogWarning("Max connections reached, rejecting client");
            context.Response.StatusCode = 503;
            context.Response.Close();
            return;
        }

        Interlocked.Increment(ref _activeConnections);
        var clientEndpoint = context.Request.RemoteEndPoint;
        _logger.LogInformation("Client connected: {Client}", clientEndpoint);

        try
        {
            var response = context.Response;
            response.ContentType = "multipart/x-mixed-replace; boundary=frame";
            response.Headers.Add("Connection", "close");
            response.StatusCode = 200;

            var boundary = "--frame";
            var stream = response.OutputStream;

            while (_running && _cameraService.IsRunning)
            {
                var frame = _cameraService.GetLastFrame();
                if (frame != null && frame.Length > 0)
                {
                    var header = $"{boundary}\r\nContent-Type: image/jpeg\r\nContent-Length: {frame.Length}\r\n\r\n";
                    var headerBytes = Encoding.ASCII.GetBytes(header);
                    stream.Write(headerBytes, 0, headerBytes.Length);
                    stream.Write(frame, 0, frame.Length);
                    stream.WriteByte((byte)'\r');
                    stream.WriteByte((byte)'\n');
                    stream.Flush();
                }
                Thread.Sleep(30);
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug("Client disconnected: {Client} - {Message}", clientEndpoint, ex.Message);
        }
        finally
        {
            Interlocked.Decrement(ref _activeConnections);
            _connectionSemaphore.Release();
            _logger.LogInformation("Client disconnected: {Client}", clientEndpoint);
            try { context.Response.Close(); } catch { }
        }
    }

    private static string GetLocalIpAddress()
    {
        try
        {
            var host = Dns.GetHostEntry(Dns.GetHostName());
            var ip = host.AddressList.FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork);
            return ip?.ToString() ?? "localhost";
        }
        catch
        {
            return "localhost";
        }
    }

    public void Dispose()
    {
        StopAsync().GetAwaiter().GetResult();
        _listener?.Close();
    }
}
