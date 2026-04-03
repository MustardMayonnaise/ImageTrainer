using System.Text.Json.Serialization;

namespace ImageTrainer.Models;

public sealed class InferenceBestCaseListResponse
{
    [JsonPropertyName("best_cases")]
    public List<InferenceBestCaseItem> BestCases { get; set; } = [];
}

public sealed class InferenceBestCaseItem
{
    [JsonPropertyName("job_id")]
    public string JobId { get; set; } = string.Empty;

    [JsonPropertyName("date")]
    public string? Date { get; set; }

    [JsonPropertyName("best_epoch")]
    public int? BestEpoch { get; set; }

    [JsonPropertyName("best_model_path")]
    public string BestModelPath { get; set; } = string.Empty;

    [JsonPropertyName("summary_path")]
    public string SummaryPath { get; set; } = string.Empty;

    [JsonPropertyName("best_metrics")]
    public Dictionary<string, double>? BestMetrics { get; set; }
}

public sealed class InferencePredictRequest
{
    [JsonPropertyName("best_model_path")]
    public string BestModelPath { get; set; } = string.Empty;

    [JsonPropertyName("image_path")]
    public string ImagePath { get; set; } = string.Empty;

    [JsonPropertyName("top_k")]
    public int TopK { get; set; } = 3;
}

public sealed class InferencePredictResponse
{
    [JsonPropertyName("best_model_path")]
    public string BestModelPath { get; set; } = string.Empty;

    [JsonPropertyName("image_path")]
    public string ImagePath { get; set; } = string.Empty;

    [JsonPropertyName("predicted_label_index")]
    public int PredictedLabelIndex { get; set; }

    [JsonPropertyName("predicted_label")]
    public string PredictedLabel { get; set; } = string.Empty;

    [JsonPropertyName("confidence")]
    public double Confidence { get; set; }

    [JsonPropertyName("top_predictions")]
    public List<InferenceTopPrediction> TopPredictions { get; set; } = [];

    [JsonPropertyName("class_names")]
    public List<string> ClassNames { get; set; } = [];

    [JsonPropertyName("raw_json")]
    public string RawJson { get; set; } = string.Empty;
}

public sealed class InferenceTopPrediction
{
    [JsonPropertyName("label_index")]
    public int LabelIndex { get; set; }

    [JsonPropertyName("label")]
    public string Label { get; set; } = string.Empty;

    [JsonPropertyName("confidence")]
    public double Confidence { get; set; }
}
