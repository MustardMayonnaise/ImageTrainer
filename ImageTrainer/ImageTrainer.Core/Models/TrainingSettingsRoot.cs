namespace ImageTrainer.Models;

public sealed class TrainingSettingsRoot
{
    public string SchemaVersion { get; set; } = "1.0";

    public TrainingExecutionMode TrainingMode { get; set; } = TrainingExecutionMode.Unified;

    public List<int> ExcludedSlots { get; set; } = [];

    public AugmentationSettings Augmentation { get; set; } = new();

    public HyperParameterSettings HyperParameters { get; set; } = new();

    public ModelSelectionSettings Model { get; set; } = new();

    public DatasetSplitSettings DatasetSplit { get; set; } = new();

    public EarlyStoppingSettings EarlyStopping { get; set; } = new();

    public CheckpointSettings Checkpoints { get; set; } = new();
}
