using ImageTrainer.Models;

namespace ImageTrainer.Services.Interfaces;

public interface ICameraDeviceDiscoveryService
{
    Task<IReadOnlyList<CameraDeviceInfo>> DiscoverAsync(CancellationToken cancellationToken = default);
}
