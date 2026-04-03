namespace ImageTrainer.Models;

public sealed class EarlyStoppingSettings
{
    public bool Enabled { get; set; } = false;

    public int Patience { get; set; } = 10;

    public double MinDelta { get; set; } = 0.0;

    public string MonitorMetric { get; set; } = "ValidationLoss";
}
