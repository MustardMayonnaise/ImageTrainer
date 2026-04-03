using ImageTrainer.Models;

namespace ImageTrainer.Services.Interfaces;

public interface IProjectDataStore
{
    Task<ProjectDataRoot> LoadAsync(CancellationToken cancellationToken = default);

    Task SaveAsync(ProjectDataRoot root, CancellationToken cancellationToken = default);
}
