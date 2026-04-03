using ImageTrainer.Models;

namespace ImageTrainer.Services.Interfaces;

public interface IValidationApiClient
{
    Task<IReadOnlyList<InferenceBestCaseItem>> GetBestCasesAsync(
        string? date = null,
        CancellationToken cancellationToken = default);

    Task<InferencePredictResponse> PredictAsync(
        InferencePredictRequest request,
        CancellationToken cancellationToken = default);
}
