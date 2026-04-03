using ImageTrainer.Models;
using ImageTrainer.Services.Interfaces;

namespace ImageTrainer.Services.Implementations;

public abstract class CameraServiceBase : ICameraService
{
    private bool _isConnected;
    private bool _isRunning;
    private string? _lastError;

    protected CameraServiceBase(int slotNumber, CameraType cameraType)
    {
        SlotNumber = slotNumber;
        CameraType = cameraType;
    }

    public int SlotNumber { get; }

    public CameraType CameraType { get; }

    public bool IsConnected => _isConnected;

    public bool IsRunning => _isRunning;

    public string? LastError => _lastError;

    public event EventHandler? StateChanged;

    public abstract Task ConnectAsync(CancellationToken cancellationToken = default);

    public abstract Task DisconnectAsync(CancellationToken cancellationToken = default);

    public abstract Task StartAsync(CancellationToken cancellationToken = default);

    public abstract Task StopAsync(CancellationToken cancellationToken = default);

    public abstract Task<byte[]?> CaptureFrameAsync(CancellationToken cancellationToken = default);

    public virtual async Task ReconnectAsync(CancellationToken cancellationToken = default)
    {
        await DisconnectAsync(cancellationToken);
        await ConnectAsync(cancellationToken);
    }

    protected void SetConnected(bool value)
    {
        _isConnected = value;
        if (!value)
        {
            _isRunning = false;
        }

        RaiseStateChanged();
    }

    protected void SetRunning(bool value)
    {
        _isRunning = value;
        RaiseStateChanged();
    }

    protected void SetLastError(string? error)
    {
        _lastError = string.IsNullOrWhiteSpace(error) ? null : error;
        RaiseStateChanged();
    }

    protected void RaiseStateChanged()
    {
        StateChanged?.Invoke(this, EventArgs.Empty);
    }
}
