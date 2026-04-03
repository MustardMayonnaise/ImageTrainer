using ImageTrainer.Models;

namespace ImageTrainer.Services.Implementations;

public sealed class DisabledCameraService : CameraServiceBase
{
    public DisabledCameraService(int slotNumber, string reason)
        : base(slotNumber, CameraType.None)
    {
        SetLastError(reason);
    }

    public override Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        SetLastError("This slot is disabled or unconfigured.");
        return Task.CompletedTask;
    }

    public override Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        SetConnected(false);
        return Task.CompletedTask;
    }

    public override Task StartAsync(CancellationToken cancellationToken = default)
    {
        SetLastError("Cannot start a disabled slot.");
        return Task.CompletedTask;
    }

    public override Task StopAsync(CancellationToken cancellationToken = default)
    {
        SetRunning(false);
        return Task.CompletedTask;
    }

    public override Task ReconnectAsync(CancellationToken cancellationToken = default)
    {
        SetLastError("Cannot reconnect a disabled slot.");
        return Task.CompletedTask;
    }

    public override Task<byte[]?> CaptureFrameAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult<byte[]?>(null);
    }
}
