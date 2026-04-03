using ImageTrainer.Models;

namespace ImageTrainer.Services.Interfaces;

public interface ITrainingApiClient
{
    Task<TrainingHealthResponse> GetHealthAsync(CancellationToken cancellationToken = default);

    Task<TrainingJobCreateResponse> CreateJobAsync(TrainingJobCreateRequest request, CancellationToken cancellationToken = default);

    Task<TrainingJobStateResponse> GetJobStateAsync(string jobId, CancellationToken cancellationToken = default);

    Task<TrainingMetricHistoryResponse> GetMetricsAsync(string jobId, CancellationToken cancellationToken = default);

    Task<TrainingCancelResponse> CancelJobAsync(string jobId, CancellationToken cancellationToken = default);

    Task<TrainingResultResponse> GetResultAsync(string jobId, CancellationToken cancellationToken = default);

    Task<TrainingCheckpointsResponse> GetCheckpointsAsync(string jobId, CancellationToken cancellationToken = default);
}
