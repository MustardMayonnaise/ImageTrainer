namespace ImageTrainer.Models;

public sealed class ModelSelectionSettings
{
    public string ModelName { get; set; } = "ResNet18";

    public bool UsePretrainedWeights { get; set; } = true;

    public int InputWidth { get; set; } = 224;

    public int InputHeight { get; set; } = 224;

    public int ClassCount { get; set; }
}
