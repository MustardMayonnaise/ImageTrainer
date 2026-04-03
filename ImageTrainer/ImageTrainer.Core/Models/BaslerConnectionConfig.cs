namespace ImageTrainer.Models;

public sealed class BaslerConnectionConfig : CameraConnectionConfig
{
    public string? SerialNumber { get; set; }

    public string? DeviceUserId { get; set; }

    public string? IpAddress { get; set; }

    public string TriggerMode { get; set; } = "Off";

    public double ExposureTime { get; set; } = 8000;

    public double Gain { get; set; } = 0;

    public int PacketSize { get; set; } = 1500;

    public int InterPacketDelay { get; set; } = 0;

    public int HeartbeatTimeout { get; set; } = 3000;
}
