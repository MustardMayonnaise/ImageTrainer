using ImageTrainer.Models;

namespace ImageTrainer.Services.Interfaces;

public interface ICameraServiceFactory
{
    ICameraService Create(CameraSlotConfig slotConfig);
}
