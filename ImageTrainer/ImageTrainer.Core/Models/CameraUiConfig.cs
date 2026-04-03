namespace ImageTrainer.Models;

public sealed class CameraUiConfig
{
    public bool ShowPreview { get; set; } = true;

    public string PlaceholderText { get; set; } = CameraSlotTextDefaults.DefaultPreviewPlaceholder;
}
