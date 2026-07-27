namespace camWebNet.Models;

public class CameraSettings
{
    public int DeviceIndex { get; set; } = 0;
    public int ResolutionWidth { get; set; } = 640;
    public int ResolutionHeight { get; set; } = 480;
    public int Fps { get; set; } = 15;
    public int RotationAngle { get; set; } = 0;
    public bool RecordingEnabled { get; set; } = false;
    public int RecordingSegmentMinutes { get; set; } = 10;
}
