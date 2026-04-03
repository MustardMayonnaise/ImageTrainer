using ImageTrainer.Models;

namespace ImageTrainer.Services.Interfaces;

public interface ICameraService
{
    int SlotNumber { get; }

    CameraType CameraType { get; }

    bool IsConnected { get; }

    bool IsRunning { get; }

    string? LastError { get; }

    event EventHandler? StateChanged;

    Task ConnectAsync(CancellationToken cancellationToken = default);

    Task DisconnectAsync(CancellationToken cancellationToken = default);

    Task StartAsync(CancellationToken cancellationToken = default);

    Task StopAsync(CancellationToken cancellationToken = default);

    Task ReconnectAsync(CancellationToken cancellationToken = default);

    Task<byte[]?> CaptureFrameAsync(CancellationToken cancellationToken = default);
}
