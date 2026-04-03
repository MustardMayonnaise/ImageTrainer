using ImageTrainer.Models;

namespace ImageTrainer.Services.Interfaces;

public interface ICameraConfigService
{
    Task<CameraSettingsLoadResult> LoadAsync(CancellationToken cancellationToken = default);

    Task<CameraSettingsLoadResult> SaveSlotAsync(CameraSlotConfig slotConfig, CancellationToken cancellationToken = default);

    event EventHandler? SettingsChanged;
}
