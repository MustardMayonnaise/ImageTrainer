using ImageTrainer.Models;

namespace ImageTrainer.ViewModels.Services;

public interface IUserInteractionService
{
    Task<string?> PromptTextAsync(string title, string message, string? initialValue = null);

    Task<bool> ConfirmAsync(string title, string message);

    void ShowInfo(string title, string message);

    Task<bool> EditCameraSlotAsync(CameraSlotConfig slotConfig, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<string>> PickImageFilesAsync(string? initialDirectory = null, CancellationToken cancellationToken = default);
}
