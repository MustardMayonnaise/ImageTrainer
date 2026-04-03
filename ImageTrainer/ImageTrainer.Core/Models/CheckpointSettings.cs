namespace ImageTrainer.Models;

public sealed class CheckpointSettings
{
    public bool Enabled { get; set; } = true;

    public string OutputDirectory { get; set; } = "Checkpoints";

    public bool SaveEveryEpoch { get; set; } = true;

    public bool KeepBestOnly { get; set; } = false;
}
