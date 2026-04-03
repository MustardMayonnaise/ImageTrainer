namespace ImageTrainer.Models;

public sealed class ReconnectPolicyConfig
{
    public bool Enabled { get; set; } = true;

    public int MaxRetryCount { get; set; } = 3;

    public int RetryIntervalMs { get; set; } = 1_000;
}
