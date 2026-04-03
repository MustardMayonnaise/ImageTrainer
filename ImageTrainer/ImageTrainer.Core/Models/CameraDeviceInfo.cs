namespace ImageTrainer.Models;

public sealed class CameraDeviceInfo
{
    public string DisplayName { get; set; } = string.Empty;

    public string? PnpDeviceId { get; set; }

    public string? PreferredHardwareId { get; set; }

    public int? SuggestedCameraIndex { get; set; }

    public bool IsAvailable { get; set; }
}
