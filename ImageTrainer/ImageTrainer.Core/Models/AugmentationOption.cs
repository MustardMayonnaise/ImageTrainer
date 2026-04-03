namespace ImageTrainer.Models;

public sealed class AugmentationOption
{
    public string Name { get; set; } = string.Empty;

    public bool Enabled { get; set; } = true;

    public double Probability { get; set; } = 1.0;

    public double Strength { get; set; } = 1.0;

    public int Order { get; set; }

    public string Category { get; set; } = string.Empty;
}
