using ImageTrainer.Models;

namespace ImageTrainer.Validators;

public sealed class CameraValidationResult
{
    public required IReadOnlyList<CameraSlotConfig> Slots { get; init; }

    public required IReadOnlyList<string> Messages { get; init; }
}
