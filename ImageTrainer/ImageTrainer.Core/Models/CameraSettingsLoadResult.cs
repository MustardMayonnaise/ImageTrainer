namespace ImageTrainer.Models;

public sealed class CameraSettingsLoadResult
{
    public required IReadOnlyList<CameraSlotConfig> Slots { get; init; }

    public required IReadOnlyList<string> Messages { get; init; }
}
