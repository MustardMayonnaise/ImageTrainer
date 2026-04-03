namespace ImageTrainer.ViewModels.Services;

public interface IValidationDialogService
{
    Task ShowValidationAsync(CancellationToken cancellationToken = default);
}
