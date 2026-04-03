using ImageTrainer.Models;

namespace ImageTrainer.ViewModels.Services;

public interface ITrainingRunReporter
{
    void ReportStatus(string message, int? currentEpoch = null, int? totalEpoch = null);

    void ReportRequest(string jobId, TrainingJobCreateRequest request);

    void ReportMetrics(IReadOnlyList<TrainingMetricItem> metrics);
}
