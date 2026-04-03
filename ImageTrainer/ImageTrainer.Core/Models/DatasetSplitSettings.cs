namespace ImageTrainer.Models;

public sealed class DatasetSplitSettings
{
    public double TrainRatio { get; set; } = 0.7;

    public double ValidationRatio { get; set; } = 0.2;

    public double TestRatio { get; set; } = 0.1;

    public bool Stratified { get; set; } = true;
}
