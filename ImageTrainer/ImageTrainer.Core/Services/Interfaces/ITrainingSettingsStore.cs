using ImageTrainer.Models;

namespace ImageTrainer.Services.Interfaces;

public interface ITrainingSettingsStore
{
    Task<TrainingSettingsRoot> LoadAsync(CancellationToken cancellationToken = default);

    Task SaveAsync(TrainingSettingsRoot root, CancellationToken cancellationToken = default);
}
