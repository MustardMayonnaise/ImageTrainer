namespace ImageTrainer.ViewModels.Services;

public interface ITrainingDialogService
{
    Task<bool> ShowTrainingSettingsAsync(CancellationToken cancellationToken = default);

    Task ShowTrainingRunAsync(
        Func<ITrainingRunReporter, CancellationToken, Task> runAction,
        CancellationToken cancellationToken = default);
}
