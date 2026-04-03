using System.Text.Json.Serialization;

namespace ImageTrainer.Models;

public sealed class CameraSlotConfig
{
    public int SlotNumber { get; set; }

    public string SlotName { get; set; } = string.Empty;

    public bool Enabled { get; set; }

    public CameraType Type { get; set; } = CameraType.None;

    public string Role { get; set; } = string.Empty;

    public string DisplayName { get; set; } = string.Empty;

    public int TimeoutMs { get; set; } = 5000;

    public ReconnectPolicyConfig ReconnectPolicy { get; set; } = new();

    public CameraCaptureConfig Capture { get; set; } = new();

    public CameraUiConfig Ui { get; set; } = new();

    public CameraConnectionConfig? Connection { get; set; }

    [JsonIgnore]
    public string? ValidationError { get; set; }

    [JsonIgnore]
    public string? RawTypeValue { get; set; }

    [JsonIgnore]
    public bool TypeParseFailed { get; set; }
}
