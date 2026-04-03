namespace ImageTrainer.Models;

public sealed class HyperParameterSettings
{
    public int BatchSize { get; set; } = 16;

    public double LearningRate { get; set; } = 0.001;

    public int Epochs { get; set; } = 100;

    public string Optimizer { get; set; } = "Adam";

    public double WeightDecay { get; set; } = 0.0;

    public int WorkerCount { get; set; } = 4;

    public bool Shuffle { get; set; } = true;
}
