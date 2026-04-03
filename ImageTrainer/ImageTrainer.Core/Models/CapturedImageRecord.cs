namespace ImageTrainer.Models;

public sealed class CapturedImageRecord
{
    public Guid ImageId { get; set; } = Guid.NewGuid();

    public int SlotNumber { get; set; }

    public string FileName { get; set; } = string.Empty;

    public string FilePath { get; set; } = string.Empty;

    public string ThumbnailPath { get; set; } = string.Empty;

    public string Label { get; set; } = string.Empty;

    public CaptureMode CaptureMode { get; set; } = CaptureMode.Single;

    public ShotTriggerContext TriggerContext { get; set; } = ShotTriggerContext.Unknown;

    public DateTimeOffset CapturedUtc { get; set; } = DateTimeOffset.UtcNow;

    public int SequenceNumber { get; set; }

    public string? Notes { get; set; }

    public bool IsDeleted { get; set; }
}
