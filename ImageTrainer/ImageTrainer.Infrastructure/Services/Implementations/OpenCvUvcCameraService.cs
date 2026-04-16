using ImageTrainer.Models;
using ImageTrainer.Services.Interfaces;
using OpenCvSharp;

namespace ImageTrainer.Services.Implementations;

public sealed class OpenCvUvcCameraService : CameraServiceBase
{
    private static readonly VideoCaptureAPIs[] FallbackApis =
    [
        VideoCaptureAPIs.DSHOW,
        VideoCaptureAPIs.MSMF,
        VideoCaptureAPIs.ANY
    ];

    private readonly CameraSlotConfig _slotConfig;
    private readonly UvcConnectionConfig _connection;
    private readonly ICameraDeviceDiscoveryService _cameraDeviceDiscoveryService;
    private readonly object _sync = new();

    private VideoCapture? _capture;

    public OpenCvUvcCameraService(
        CameraSlotConfig slotConfig,
        UvcConnectionConfig connection,
        ICameraDeviceDiscoveryService cameraDeviceDiscoveryService)
        : base(slotConfig.SlotNumber, CameraType.Uvc)
    {
        _slotConfig = slotConfig;
        _connection = connection;
        _cameraDeviceDiscoveryService = cameraDeviceDiscoveryService;
    }

    public override async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        if (IsConnected)
        {
            return;
        }

        List<CameraDeviceInfo> discoveredDevices;
        if (_connection.CameraIndex.HasValue && _connection.CameraIndex.Value >= 0)
        {
            discoveredDevices = [];
        }
        else
        {
            try
            {
                discoveredDevices = (await _cameraDeviceDiscoveryService.DiscoverAsync(cancellationToken)).ToList();
            }
            catch
            {
                discoveredDevices = [];
            }
        }

        var candidateIndices = BuildCandidateIndices(discoveredDevices);
        var apis = BuildCandidateApis();
        var failReasons = new List<string>();

        foreach (var index in candidateIndices)
        {
            foreach (var api in apis)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (TryOpen(index, api, out var capture, out var reason))
                {
                    lock (_sync)
                    {
                        ReleaseCaptureLocked();
                        _capture = capture;
                    }

                    SetLastError(null);
                    SetConnected(true);
                    return;
                }

                failReasons.Add($"idx={index},api={api}:{reason}");
            }
        }

        SetConnected(false);
        SetLastError(
            failReasons.Count == 0
                ? "UVC connect failed: no camera candidates."
                : $"UVC connect failed. Tried {failReasons.Count} combinations. Last: {failReasons[^1]}");
    }

    public override Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            ReleaseCaptureLocked();
        }

        SetConnected(false);
        SetLastError(null);
        return Task.CompletedTask;
    }

    public override Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (!IsConnected)
        {
            SetLastError("Cannot start because camera is not connected.");
            return Task.CompletedTask;
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            lock (_sync)
            {
                if (_capture is null || !_capture.IsOpened())
                {
                    SetRunning(false);
                    SetConnected(false);
                    SetLastError("Camera handle is not opened.");
                    return Task.CompletedTask;
                }

                using var frame = new Mat();
                var ok = _capture.Read(frame);
                if (!ok || frame.Empty())
                {
                    SetRunning(false);
                    SetLastError("Connected but frame read failed.");
                    return Task.CompletedTask;
                }
            }

            SetLastError(null);
            SetRunning(true);
        }
        catch (Exception ex)
        {
            SetRunning(false);
            SetLastError($"UVC start failed: {ex.Message}");
        }

        return Task.CompletedTask;
    }

    public override Task StopAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        SetRunning(false);
        return Task.CompletedTask;
    }

    public override Task<byte[]?> CaptureFrameAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            if (_capture is null || !_capture.IsOpened())
            {
                return Task.FromResult<byte[]?>(null);
            }

            try
            {
                using var frame = new Mat();
                if (!_capture.Read(frame) || frame.Empty())
                {
                    return Task.FromResult<byte[]?>(null);
                }

                Cv2.ImEncode(".png", frame, out var imageBytes);
                return Task.FromResult<byte[]?>(imageBytes);
            }
            catch
            {
                return Task.FromResult<byte[]?>(null);
            }
        }
    }

    private IReadOnlyList<int> BuildCandidateIndices(IReadOnlyList<CameraDeviceInfo> discoveredDevices)
    {
        var result = new List<int>();

        if (_connection.CameraIndex.HasValue && _connection.CameraIndex.Value >= 0)
        {
            result.Add(_connection.CameraIndex.Value);
            return result;
        }

        if (discoveredDevices.Count > 0)
        {
            var preferredByHardware = discoveredDevices
                .Where(device =>
                    device.SuggestedCameraIndex.HasValue &&
                    !string.IsNullOrWhiteSpace(_connection.PreferredHardwareId) &&
                    !string.IsNullOrWhiteSpace(device.PreferredHardwareId) &&
                    device.PreferredHardwareId.Contains(_connection.PreferredHardwareId, StringComparison.OrdinalIgnoreCase))
                .Select(device => device.SuggestedCameraIndex!.Value);

            var preferredByName = discoveredDevices
                .Where(device =>
                    device.SuggestedCameraIndex.HasValue &&
                    !string.IsNullOrWhiteSpace(_connection.PreferredDeviceName) &&
                    !string.IsNullOrWhiteSpace(device.DisplayName) &&
                    device.DisplayName.Contains(_connection.PreferredDeviceName, StringComparison.OrdinalIgnoreCase))
                .Select(device => device.SuggestedCameraIndex!.Value);

            var discovered = discoveredDevices
                .Where(device => device.SuggestedCameraIndex.HasValue)
                .Select(device => device.SuggestedCameraIndex!.Value);

            AddDistinct(result, preferredByHardware);
            AddDistinct(result, preferredByName);
            AddDistinct(result, discovered);
        }

        AddDistinct(result, Enumerable.Range(0, 10));
        return result;
    }

    private IReadOnlyList<VideoCaptureAPIs> BuildCandidateApis()
    {
        var result = new List<VideoCaptureAPIs>();
        var preferredApi = (VideoCaptureAPIs)_connection.ApiPreference;

        if (_connection.ApiPreference != 0)
        {
            result.Add(preferredApi);
        }

        AddDistinct(result, FallbackApis);
        return result;
    }

    private bool TryOpen(int index, VideoCaptureAPIs api, out VideoCapture capture, out string reason)
    {
        capture = new VideoCapture();
        reason = string.Empty;

        try
        {
            if (!capture.Open(index, api))
            {
                reason = "open failed";
                capture.Dispose();
                capture = new VideoCapture();
                return false;
            }

            ApplyCaptureOptions(capture);

            if (!capture.IsOpened())
            {
                reason = "not opened after options";
                capture.Dispose();
                capture = new VideoCapture();
                return false;
            }

            using var testFrame = new Mat();
            if (!capture.Read(testFrame) || testFrame.Empty())
            {
                reason = "frame read failed";
                capture.Dispose();
                capture = new VideoCapture();
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            reason = ex.Message;
            capture.Dispose();
            capture = new VideoCapture();
            return false;
        }
    }

    private void ApplyCaptureOptions(VideoCapture capture)
    {
        if (_slotConfig.Capture.Width > 0)
        {
            capture.Set(VideoCaptureProperties.FrameWidth, _slotConfig.Capture.Width);
        }

        if (_slotConfig.Capture.Height > 0)
        {
            capture.Set(VideoCaptureProperties.FrameHeight, _slotConfig.Capture.Height);
        }

        if (_slotConfig.Capture.Fps > 0)
        {
            capture.Set(VideoCaptureProperties.Fps, _slotConfig.Capture.Fps);
        }

        capture.Set(VideoCaptureProperties.AutoExposure, _connection.AutoExposure ? 1 : 0);
        if (!_connection.AutoExposure)
        {
            capture.Set(VideoCaptureProperties.Exposure, _connection.Exposure);
        }

        capture.Set(VideoCaptureProperties.AutoFocus, _connection.AutoFocus ? 1 : 0);
        if (!_connection.AutoFocus)
        {
            capture.Set(VideoCaptureProperties.Focus, _connection.Focus);
        }

        if (_connection.BufferSize > 0)
        {
            capture.Set(VideoCaptureProperties.BufferSize, _connection.BufferSize);
        }
    }

    private void ReleaseCaptureLocked()
    {
        if (_capture is null)
        {
            return;
        }

        try
        {
            _capture.Release();
        }
        catch
        {
            // Ignore release errors.
        }

        _capture.Dispose();
        _capture = null;
    }

    private static void AddDistinct<T>(ICollection<T> target, IEnumerable<T> source)
    {
        foreach (var item in source)
        {
            if (!target.Contains(item))
            {
                target.Add(item);
            }
        }
    }
}
