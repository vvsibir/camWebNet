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

    private VideoWriter? _writer;
    private DateTime _segmentStart;
    private string? _currentFolder;
    private static readonly string RecordingsRoot = Path.Combine(AppContext.BaseDirectory, "Recordings");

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
        _logger.LogInformation("Using camera device index {Index}", _settings.DeviceIndex);
        using var test = VideoCapture.FromCamera(_settings.DeviceIndex);
        if (test.IsOpened())
        {
            _logger.LogInformation("Camera {Index}: {Width}x{Height} @ {Fps} FPS",
                _settings.DeviceIndex, test.FrameWidth, test.FrameHeight, test.Fps);
            test.Release();
        }
        else
        {
            _logger.LogWarning("Camera at index {Index} not found or unavailable", _settings.DeviceIndex);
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
            CloseWriter();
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

                    WriteFrame(frame);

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

    private void WriteFrame(Mat frame)
    {
        if (!_settings.RecordingEnabled) return;

        try
        {
            EnsureWriterOpen();
            if (_writer != null && _writer.IsOpened())
            {
                _writer.Write(frame);

                if (DateTime.UtcNow - _segmentStart >= TimeSpan.FromMinutes(_settings.RecordingSegmentMinutes))
                {
                    _logger.LogInformation("Recording segment finished, starting new segment");
                    CloseWriter();
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error writing video frame");
            CloseWriter();
        }
    }

    private void EnsureWriterOpen()
    {
        if (_writer != null && _writer.IsOpened()) return;

        var now = DateTime.Now;
        var dateFolder = now.ToString("yyyy-MM-dd");
        var folder = Path.Combine(RecordingsRoot, dateFolder);
        Directory.CreateDirectory(folder);

        var filename = $"{now:HH-mm-ss}.avi";
        var path = Path.Combine(folder, filename);

        var fps = Math.Max(_settings.Fps, 1);
        var fourCC = FourCC.MJPG;
        var size = new OpenCvSharp.Size(_settings.ResolutionWidth, _settings.ResolutionHeight);

        try
        {
            _writer = new VideoWriter(path, fourCC, fps, size, true);
            if (_writer.IsOpened())
            {
                _segmentStart = DateTime.UtcNow;
                _currentFolder = folder;
                _logger.LogInformation("Recording started: {Path}, {Width}x{Height} @ {Fps} FPS, segment {Minutes} min",
                    path, size.Width, size.Height, fps, _settings.RecordingSegmentMinutes);
            }
            else
            {
                _logger.LogWarning("Failed to open VideoWriter for {Path}", path);
                _writer?.Dispose();
                _writer = null;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to create VideoWriter at {Path}", path);
            _writer?.Dispose();
            _writer = null;
        }
    }

    private void CloseWriter()
    {
        try
        {
            if (_writer != null)
            {
                if (_writer.IsOpened())
                    _writer.Release();
                _writer.Dispose();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error closing video writer");
        }
        finally
        {
            _writer = null;
        }
    }

    private void EnsureCameraOpen()
    {
        if (_capture == null || !_capture.IsOpened())
        {
            lock (_frameLock)
            {
                CloseWriter();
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
            CloseWriter();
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