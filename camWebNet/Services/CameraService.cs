using System.Diagnostics;
using camWebNet.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenCvSharp;

namespace camWebNet.Services;

public class CameraService : ICameraService, IDisposable
{
    private readonly ILogger<CameraService> _logger;
    private readonly CameraSettings _settings;
    private VideoCapture? _capture;
    private Thread? _captureThread;
    private byte[]? _lastFrame;
    private readonly object _frameLock = new();
    private volatile bool _running;
    private bool _connected;
    private int _reconnectAttempts;
    private const int MaxReconnectAttempts = 10;

    public bool IsRunning => _running;
    public bool IsConnected => _connected;
    public event Action<bool>? ConnectionStateChanged;

    public CameraService(ILogger<CameraService> logger, IOptions<CameraSettings> settings)
    {
        _logger = logger;
        _settings = settings.Value;
    }

    public void ListCameras()
    {
        _logger.LogInformation("Scanning for available cameras...");
        for (int i = 0; i < 10; i++)
        {
            using var test = VideoCapture.FromCamera(i);
            if (test.IsOpened())
            {
                var width = test.FrameWidth;
                var height = test.FrameHeight;
                var fps = test.Fps;
                _logger.LogInformation("Camera {Index}: {Width}x{Height} @ {Fps} FPS", i, width, height, fps);
                test.Release();
            }
        }
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _running = true;
        ListCameras();
        _captureThread = new Thread(CaptureLoop) { IsBackground = true, Name = "CameraCapture" };
        _captureThread.Start();
        return Task.CompletedTask;
    }

    public Task StopAsync()
    {
        _running = false;
        _captureThread?.Join(TimeSpan.FromSeconds(2));
        lock (_frameLock)
        {
            _capture?.Release();
            _capture?.Dispose();
            _capture = null;
        }
        SetConnected(false);
        return Task.CompletedTask;
    }

    public byte[]? GetLastFrame()
    {
        lock (_frameLock)
        {
            return _lastFrame;
        }
    }

    private void CaptureLoop()
    {
        while (_running)
        {
            try
            {
                EnsureCameraOpen();
                if (_capture == null || !_capture.IsOpened())
                {
                    Thread.Sleep(1000);
                    continue;
                }

                using var frame = new Mat();
                if (_capture.Read(frame) && !frame.Empty())
                {
                    _reconnectAttempts = 0;
                    SetConnected(true);

                    ApplyRotation(frame);

                    var quality = _settings.Fps > 0 ? _settings.Fps : 15;
                    var jpgParams = new int[] { (int)ImwriteFlags.JpegQuality, 70 };

                    Cv2.ImEncode(".jpg", frame, out var bytes, jpgParams);
                    if (bytes != null && bytes.Length > 0)
                    {
                        lock (_frameLock)
                        {
                            _lastFrame = bytes;
                        }
                    }

                    var delayMs = 1000 / Math.Max(quality, 1);
                    Thread.Sleep(delayMs);
                }
                else
                {
                    HandleDisconnect();
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Camera capture error");
                HandleDisconnect();
            }
        }
    }

    private void EnsureCameraOpen()
    {
        if (_capture == null || !_capture.IsOpened())
        {
            lock (_frameLock)
            {
                _capture?.Release();
                _capture?.Dispose();
                _capture = VideoCapture.FromCamera(_settings.DeviceIndex);
                if (_capture.IsOpened())
                {
                    _capture.FrameWidth = _settings.ResolutionWidth;
                    _capture.FrameHeight = _settings.ResolutionHeight;
                    _logger.LogInformation("Camera opened: device index {Index}, resolution {W}x{H}",
                        _settings.DeviceIndex, _settings.ResolutionWidth, _settings.ResolutionHeight);
                }
            }
        }
    }

    private void ApplyRotation(Mat frame)
    {
        var angle = _settings.RotationAngle % 360;
        if (angle == 0) return;

        if (angle == 90)
            Cv2.Rotate(frame, frame, RotateFlags.Rotate90Clockwise);
        else if (angle == 180)
            Cv2.Rotate(frame, frame, RotateFlags.Rotate180);
        else if (angle == 270)
            Cv2.Rotate(frame, frame, RotateFlags.Rotate90Counterclockwise);
    }

    private void HandleDisconnect()
    {
        SetConnected(false);
        _reconnectAttempts++;
        if (_reconnectAttempts > MaxReconnectAttempts)
        {
            _logger.LogWarning("Max reconnect attempts reached. Stopping camera service.");
            _running = false;
            return;
        }
        _logger.LogWarning("Camera disconnected. Reconnect attempt {Attempt}/{Max}", _reconnectAttempts, MaxReconnectAttempts);
        lock (_frameLock)
        {
            _capture?.Release();
            _capture?.Dispose();
            _capture = null;
        }
        Thread.Sleep(2000);
    }

    private void SetConnected(bool value)
    {
        if (_connected != value)
        {
            _connected = value;
            ConnectionStateChanged?.Invoke(value);
        }
    }

    public void Dispose()
    {
        StopAsync().GetAwaiter().GetResult();
    }
}
