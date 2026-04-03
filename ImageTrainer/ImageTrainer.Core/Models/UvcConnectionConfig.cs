namespace ImageTrainer.Models;

public sealed class UvcConnectionConfig : CameraConnectionConfig
{
    public int? CameraIndex { get; set; }

    public int ApiPreference { get; set; } = 0;

    public string? PreferredDeviceName { get; set; }

    public string? PreferredHardwareId { get; set; }

    public bool AutoExposure { get; set; } = true;

    public double Exposure { get; set; } = -1;

    public bool AutoFocus { get; set; } = true;

    public int Focus { get; set; } = -1;

    public int BufferSize { get; set; } = 3;
}
