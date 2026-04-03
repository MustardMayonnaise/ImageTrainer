using System.Text.Json.Serialization;

namespace ImageTrainer.Models;

public sealed class TrainingJobCreateRequest
{
    [JsonPropertyName("job_name")]
    public string JobName { get; set; } = "image_trainer_job";

    [JsonPropertyName("dataset")]
    public TrainingDatasetRequest Dataset { get; set; } = new();

    [JsonPropertyName("augmentation")]
    public TrainingAugmentationRequest Augmentation { get; set; } = new();

    [JsonPropertyName("model")]
    public TrainingModelRequest Model { get; set; } = new();

    [JsonPropertyName("hyperparameters")]
    public TrainingHyperParametersRequest HyperParameters { get; set; } = new();

    [JsonPropertyName("early_stopping")]
    public TrainingEarlyStoppingRequest EarlyStopping { get; set; } = new();

    [JsonPropertyName("checkpoint")]
    public TrainingCheckpointRequest Checkpoint { get; set; } = new();
}

public sealed class TrainingDatasetRequest
{
    [JsonPropertyName("root_path")]
    public string RootPath { get; set; } = string.Empty;

    [JsonPropertyName("train_ratio")]
    public double TrainRatio { get; set; } = 0.7;

    [JsonPropertyName("val_ratio")]
    public double ValRatio { get; set; } = 0.2;

    [JsonPropertyName("test_ratio")]
    public double TestRatio { get; set; } = 0.1;

    [JsonPropertyName("shuffle")]
    public bool Shuffle { get; set; } = true;

    [JsonPropertyName("seed")]
    public int Seed { get; set; } = 42;
}

public sealed class TrainingAugmentationRequest
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    [JsonPropertyName("rotate")]
    public TrainingRotateRequest Rotate { get; set; } = new();

    [JsonPropertyName("flip_horizontal")]
    public bool FlipHorizontal { get; set; }

    [JsonPropertyName("flip_vertical")]
    public bool FlipVertical { get; set; }

    [JsonPropertyName("brightness")]
    public TrainingRangeRequest Brightness { get; set; } = new();

    [JsonPropertyName("contrast")]
    public TrainingRangeRequest Contrast { get; set; } = new();

    [JsonPropertyName("blur")]
    public TrainingBlurRequest Blur { get; set; } = new();

    [JsonPropertyName("noise")]
    public TrainingNoiseRequest Noise { get; set; } = new();
}

public sealed class TrainingRotateRequest
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }

    [JsonPropertyName("min")]
    public double Min { get; set; } = -10;

    [JsonPropertyName("max")]
    public double Max { get; set; } = 10;
}

public sealed class TrainingRangeRequest
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }

    [JsonPropertyName("min")]
    public double Min { get; set; } = 0.8;

    [JsonPropertyName("max")]
    public double Max { get; set; } = 1.2;
}

public sealed class TrainingBlurRequest
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }

    [JsonPropertyName("kernel_size")]
    public int KernelSize { get; set; } = 3;
}

public sealed class TrainingNoiseRequest
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }

    [JsonPropertyName("std")]
    public double Std { get; set; } = 0.01;
}

public sealed class TrainingModelRequest
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = "resnet18";

    [JsonPropertyName("pretrained")]
    public bool Pretrained { get; set; } = true;

    [JsonPropertyName("num_classes")]
    public int NumClasses { get; set; } = 2;
}

public sealed class TrainingHyperParametersRequest
{
    [JsonPropertyName("epochs")]
    public int Epochs { get; set; } = 30;

    [JsonPropertyName("batch_size")]
    public int BatchSize { get; set; } = 16;

    [JsonPropertyName("learning_rate")]
    public double LearningRate { get; set; } = 0.001;

    [JsonPropertyName("optimizer")]
    public string Optimizer { get; set; } = "adam";

    [JsonPropertyName("weight_decay")]
    public double WeightDecay { get; set; }

    [JsonPropertyName("scheduler")]
    public string Scheduler { get; set; } = "step";
}

public sealed class TrainingEarlyStoppingRequest
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }

    [JsonPropertyName("patience")]
    public int Patience { get; set; } = 5;

    [JsonPropertyName("monitor")]
    public string Monitor { get; set; } = "val_loss";
}

public sealed class TrainingCheckpointRequest
{
    [JsonPropertyName("save_every_epoch")]
    public bool SaveEveryEpoch { get; set; } = true;

    [JsonPropertyName("save_best_only")]
    public bool SaveBestOnly { get; set; }
}

public sealed class TrainingHealthResponse
{
    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;
}

public sealed class TrainingJobCreateResponse
{
    [JsonPropertyName("job_id")]
    public string JobId { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;
}

public sealed class TrainingJobStateResponse
{
    [JsonPropertyName("job_id")]
    public string JobId { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("current_epoch")]
    public int? CurrentEpoch { get; set; }

    [JsonPropertyName("total_epochs")]
    public int? TotalEpochs { get; set; }

    [JsonPropertyName("message")]
    public string? Message { get; set; }
}

public sealed class TrainingMetricHistoryResponse
{
    [JsonPropertyName("job_id")]
    public string JobId { get; set; } = string.Empty;

    [JsonPropertyName("metrics")]
    public List<TrainingMetricItem> Metrics { get; set; } = [];
}

public sealed class TrainingMetricItem
{
    [JsonPropertyName("epoch")]
    public int Epoch { get; set; }

    [JsonPropertyName("train_loss")]
    public double? TrainLoss { get; set; }

    [JsonPropertyName("val_loss")]
    public double? ValLoss { get; set; }

    [JsonPropertyName("accuracy")]
    public double? Accuracy { get; set; }

    [JsonPropertyName("precision")]
    public double? Precision { get; set; }

    [JsonPropertyName("recall")]
    public double? Recall { get; set; }

    [JsonPropertyName("f1_score")]
    public double? F1Score { get; set; }

    [JsonPropertyName("checkpoint_path")]
    public string? CheckpointPath { get; set; }
}

public sealed class TrainingCancelResponse
{
    [JsonPropertyName("job_id")]
    public string JobId { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;
}

public sealed class TrainingResultResponse
{
    [JsonPropertyName("job_id")]
    public string JobId { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("best_epoch")]
    public int? BestEpoch { get; set; }

    [JsonPropertyName("best_model_path")]
    public string? BestModelPath { get; set; }

    [JsonPropertyName("summary_path")]
    public string? SummaryPath { get; set; }
}

public sealed class TrainingCheckpointsResponse
{
    [JsonPropertyName("job_id")]
    public string JobId { get; set; } = string.Empty;

    [JsonPropertyName("checkpoints")]
    public List<string> Checkpoints { get; set; } = [];
}


