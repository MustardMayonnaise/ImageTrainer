namespace ImageTrainer.Models;

public sealed class AugmentationSettings
{
    public bool Enabled { get; set; } = true;

    public List<AugmentationOption> Options { get; set; } = [];
}
