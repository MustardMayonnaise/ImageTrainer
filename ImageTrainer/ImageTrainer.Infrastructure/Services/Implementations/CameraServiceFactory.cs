using ImageTrainer.Models;
using ImageTrainer.Services.Interfaces;

namespace ImageTrainer.Services.Implementations;

public sealed class CameraServiceFactory : ICameraServiceFactory
{
    private readonly ICameraDeviceDiscoveryService _cameraDeviceDiscoveryService;

    public CameraServiceFactory(ICameraDeviceDiscoveryService cameraDeviceDiscoveryService)
    {
        _cameraDeviceDiscoveryService = cameraDeviceDiscoveryService;
    }

    public ICameraService Create(CameraSlotConfig slotConfig)
    {
        if (!slotConfig.Enabled || slotConfig.Type == CameraType.None)
        {
            var reason = string.IsNullOrWhiteSpace(slotConfig.ValidationError)
                ? "Slot is disabled or unconfigured."
                : slotConfig.ValidationError;
            return new DisabledCameraService(slotConfig.SlotNumber, reason);
        }

        return slotConfig.Type switch
        {
            CameraType.Uvc when slotConfig.Connection is UvcConnectionConfig uvc => new OpenCvUvcCameraService(slotConfig, uvc, _cameraDeviceDiscoveryService),
            CameraType.BaslerGigE when slotConfig.Connection is BaslerConnectionConfig basler => new BaslerGigECameraService(slotConfig, basler),
            _ => new DisabledCameraService(slotConfig.SlotNumber, "Invalid connection configuration for this slot.")
        };
    }
}
