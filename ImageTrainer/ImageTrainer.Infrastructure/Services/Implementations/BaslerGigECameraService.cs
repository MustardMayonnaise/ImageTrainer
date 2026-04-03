using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using ImageTrainer.Models;
using OpenCvSharp;

namespace ImageTrainer.Services.Implementations;

public sealed class BaslerGigECameraService : CameraServiceBase
{
    private const int MvOk = 0;
    private const int DefaultTimeoutMs = 1000;
    private const int MinMvsFrameBufferSize = 8 * 1024 * 1024;

    private readonly CameraSlotConfig _slotConfig;
    private readonly BaslerConnectionConfig _connection;
    private readonly object _sync = new();

    private object? _camera;
    private bool _isMvsBackend;
    private byte[]? _mvsFrameBuffer;

    private Assembly? _pylonAssembly;
    private Assembly? _mvsAssembly;
    private Type? _mvsCameraType;
    private Type? _mvsFrameOutExType;

    public BaslerGigECameraService(CameraSlotConfig slotConfig, BaslerConnectionConfig connection)
        : base(slotConfig.SlotNumber, CameraType.BaslerGigE)
    {
        _slotConfig = slotConfig;
        _connection = connection;
    }

    public override Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        if (IsConnected)
        {
            return Task.CompletedTask;
        }

        cancellationToken.ThrowIfCancellationRequested();

        string? pylonError = null;
        string? mvsError = null;

        try
        {
            if (TryConnectPylon(out pylonError) || TryConnectMvs(out mvsError))
            {
                SetLastError(null);
                SetConnected(true);
                return Task.CompletedTask;
            }

            SetConnected(false);
            SetRunning(false);
            SetLastError($"GigE connect failed. Pylon: {pylonError ?? "not available"} | MVS: {mvsError ?? "not available"}");
        }
        catch (Exception ex)
        {
            SetConnected(false);
            SetRunning(false);
            SetLastError($"GigE connect failed: {ex.Message}");
        }

        return Task.CompletedTask;
    }

    public override Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            StopAsync(cancellationToken).GetAwaiter().GetResult();

            lock (_sync)
            {
                ReleaseCameraLocked();
            }

            SetConnected(false);
            SetRunning(false);
            SetLastError(null);
        }
        catch (Exception ex)
        {
            SetLastError($"GigE disconnect failed: {ex.Message}");
        }

        return Task.CompletedTask;
    }

    public override Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (!IsConnected)
        {
            SetLastError("Cannot start because camera is not connected.");
            return Task.CompletedTask;
        }

        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            lock (_sync)
            {
                if (_camera is null)
                {
                    SetConnected(false);
                    SetRunning(false);
                    SetLastError("GigE camera handle is null.");
                    return Task.CompletedTask;
                }

                if (_isMvsBackend)
                {
                    StartMvsGrabbingLocked();
                }
                else
                {
                    StartPylonGrabbingLocked();
                }
            }

            SetLastError(null);
            SetRunning(true);
        }
        catch (Exception ex)
        {
            SetRunning(false);
            SetLastError($"GigE start failed: {ex.Message}");
        }

        return Task.CompletedTask;
    }

    public override Task StopAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            lock (_sync)
            {
                if (_camera is null)
                {
                    SetRunning(false);
                    return Task.CompletedTask;
                }

                if (_isMvsBackend)
                {
                    StopMvsGrabbingLocked();
                }
                else
                {
                    StopPylonGrabbingLocked();
                }
            }
        }
        catch (Exception ex)
        {
            SetLastError($"GigE stop failed: {ex.Message}");
        }
        finally
        {
            SetRunning(false);
        }

        return Task.CompletedTask;
    }

    public override Task<byte[]?> CaptureFrameAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            lock (_sync)
            {
                if (_camera is null)
                {
                    return Task.FromResult<byte[]?>(null);
                }

                return Task.FromResult(_isMvsBackend
                    ? CaptureWithMvsLocked()
                    : CaptureWithPylonLocked());
            }
        }
        catch (Exception ex)
        {
            SetLastError($"GigE capture failed: {ex.Message}");
            return Task.FromResult<byte[]?>(null);
        }
    }

    private bool TryConnectPylon(out string error)
    {
        error = string.Empty;
        if (!TryLoadPylon(out error))
        {
            return false;
        }

        var cameraInfo = SelectPylonCameraInfo(out var availableSummary);
        if (cameraInfo is null)
        {
            error = string.IsNullOrWhiteSpace(availableSummary)
                ? "No pylon cameras detected."
                : $"No pylon camera matched identity. Available: {availableSummary}";
            return false;
        }

        try
        {
            lock (_sync)
            {
                ReleaseCameraLocked();

                var camera = CreatePylonCamera(cameraInfo);
                InvokeMethod(camera, "Open");

                _camera = camera;
                _isMvsBackend = false;
                ApplyPylonParametersLocked();
            }

            return true;
        }
        catch (Exception ex)
        {
            error = $"Pylon connect failed: {ex.Message}";
            lock (_sync)
            {
                ReleaseCameraLocked();
            }

            return false;
        }
    }

    private bool TryConnectMvs(out string error)
    {
        error = string.Empty;
        if (!TryLoadMvs(out error))
        {
            return false;
        }

        var devices = EnumerateMvsGigEDevices();
        if (devices.Count == 0)
        {
            error = "MVS GigE device list is empty.";
            return false;
        }

        var selectedDevice = SelectMvsCameraInfo(devices, out var availableSummary);
        if (selectedDevice is null)
        {
            error = string.IsNullOrWhiteSpace(availableSummary)
                ? "MVS did not find a matching camera identity."
                : $"MVS identity mismatch. Available: {availableSummary}";
            return false;
        }

        try
        {
            lock (_sync)
            {
                ReleaseCameraLocked();

                var camera = Activator.CreateInstance(_mvsCameraType!)
                             ?? throw new InvalidOperationException("Failed to create MVS camera instance.");

                var createHandleCode = InvokeMvsMethodInt(camera, "CreateHandle", selectedDevice);
                EnsureMvSuccess(createHandleCode, "CreateHandle");

                var openCode = InvokeMvsMethodInt(camera, "OpenDevice");
                EnsureMvSuccess(openCode, "OpenDevice");

                _camera = camera;
                _isMvsBackend = true;
                _mvsFrameBuffer = null;

                ApplyMvsParametersLocked();
            }

            return true;
        }
        catch (Exception ex)
        {
            error = $"MVS connect failed: {ex.Message}";
            lock (_sync)
            {
                ReleaseCameraLocked();
            }

            return false;
        }
    }

    private void StartPylonGrabbingLocked()
    {
        if (_camera is null)
        {
            throw new InvalidOperationException("Pylon camera is not initialized.");
        }

        var streamGrabber = GetPropertyValue(_camera, "StreamGrabber");
        if (streamGrabber is null)
        {
            throw new InvalidOperationException("Pylon StreamGrabber is unavailable.");
        }

        if (ReadBoolProperty(streamGrabber, "IsGrabbing"))
        {
            return;
        }

        var grabStrategyType = GetPylonType("Basler.Pylon.GrabStrategy");
        var grabLoopType = GetPylonType("Basler.Pylon.GrabLoop");
        var strategy = Enum.Parse(grabStrategyType, "LatestImages");
        var loop = Enum.Parse(grabLoopType, "ProvidedByStreamGrabber");

        var startMethod =
            streamGrabber.GetType().GetMethod("Start", [grabStrategyType, grabLoopType]) ??
            streamGrabber.GetType().GetMethod("Start", [typeof(long), grabStrategyType, grabLoopType]) ??
            throw new MissingMethodException(streamGrabber.GetType().FullName, "Start");

        object[] args = startMethod.GetParameters().Length == 2
            ? [strategy, loop]
            : [long.MaxValue, strategy, loop];

        startMethod.Invoke(streamGrabber, args);
    }

    private void StopPylonGrabbingLocked()
    {
        if (_camera is null)
        {
            return;
        }

        var streamGrabber = GetPropertyValue(_camera, "StreamGrabber");
        if (streamGrabber is null || !ReadBoolProperty(streamGrabber, "IsGrabbing"))
        {
            return;
        }

        InvokeMethod(streamGrabber, "Stop");
    }

    private void StartMvsGrabbingLocked()
    {
        if (_camera is null)
        {
            throw new InvalidOperationException("MVS camera is not initialized.");
        }

        var code = InvokeMvsMethodInt(_camera, "StartGrabbing");
        EnsureMvSuccess(code, "StartGrabbing");
    }

    private void StopMvsGrabbingLocked()
    {
        if (_camera is null)
        {
            return;
        }

        _ = InvokeMvsMethodInt(_camera, "StopGrabbing");
    }

    private byte[]? CaptureWithPylonLocked()
    {
        if (_camera is null)
        {
            return null;
        }

        var streamGrabber = GetPropertyValue(_camera, "StreamGrabber");
        if (streamGrabber is null)
        {
            return null;
        }

        if (!ReadBoolProperty(streamGrabber, "IsGrabbing"))
        {
            StartPylonGrabbingLocked();
        }

        var timeoutHandlingType = GetPylonType("Basler.Pylon.TimeoutHandling");
        var timeoutHandling = Enum.Parse(timeoutHandlingType, "Return");
        var retrieveMethod = streamGrabber.GetType().GetMethod("RetrieveResult", [typeof(int), timeoutHandlingType]);
        if (retrieveMethod is null)
        {
            throw new MissingMethodException(streamGrabber.GetType().FullName, "RetrieveResult");
        }

        var timeout = _slotConfig.TimeoutMs > 0 ? _slotConfig.TimeoutMs : DefaultTimeoutMs;
        var grabResult = retrieveMethod.Invoke(streamGrabber, [timeout, timeoutHandling]);
        if (grabResult is null)
        {
            return null;
        }

        try
        {
            if (!ReadBoolProperty(grabResult, "GrabSucceeded"))
            {
                var desc = GetPropertyValue(grabResult, "ErrorDescription")?.ToString();
                if (!string.IsNullOrWhiteSpace(desc))
                {
                    SetLastError($"Pylon grab failed: {desc}");
                }

                return null;
            }

            var width = ReadIntProperty(grabResult, "Width");
            var height = ReadIntProperty(grabResult, "Height");
            if (width <= 0 || height <= 0)
            {
                return null;
            }

            return ConvertPylonImageToPng(grabResult, width, height);
        }
        finally
        {
            if (grabResult is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }
    }

    private byte[]? CaptureWithMvsLocked()
    {
        if (_camera is null || _mvsCameraType is null || _mvsFrameOutExType is null)
        {
            return null;
        }

        var widthHint = Math.Max(1, _slotConfig.Capture.Width);
        var heightHint = Math.Max(1, _slotConfig.Capture.Height);
        var minBuffer = Math.Max(MinMvsFrameBufferSize, widthHint * heightHint * 3);
        EnsureMvsBufferCapacity(minBuffer);

        var timeout = _slotConfig.TimeoutMs > 0 ? _slotConfig.TimeoutMs : DefaultTimeoutMs;
        var getImageMethod = _mvsCameraType.GetMethod(
            "GetImageForBGR",
            [typeof(byte[]), typeof(uint), _mvsFrameOutExType.MakeByRefType(), typeof(int)]);

        if (getImageMethod is null)
        {
            throw new MissingMethodException(_mvsCameraType.FullName, "GetImageForBGR");
        }

        var frameOut = Activator.CreateInstance(_mvsFrameOutExType)
                       ?? throw new InvalidOperationException("Failed to create MVS frame wrapper.");

        var invokeArgs = new object[] { _mvsFrameBuffer!, (uint)_mvsFrameBuffer!.Length, frameOut, timeout };
        var code = Convert.ToInt32(getImageMethod.Invoke(_camera, invokeArgs), CultureInfo.InvariantCulture);

        if (code != MvOk)
        {
            EnsureMvsBufferCapacity(_mvsFrameBuffer!.Length * 2);
            invokeArgs = [_mvsFrameBuffer!, (uint)_mvsFrameBuffer!.Length, frameOut, timeout];
            code = Convert.ToInt32(getImageMethod.Invoke(_camera, invokeArgs), CultureInfo.InvariantCulture);
            if (code != MvOk)
            {
                return null;
            }
        }

        frameOut = invokeArgs[2];
        var imageInfo = GetPropertyValue(frameOut, "pcImageInfoEx");
        if (imageInfo is null)
        {
            return null;
        }

        var width = ReadIntProperty(imageInfo, "Width");
        var height = ReadIntProperty(imageInfo, "Height");
        if (width <= 0 || height <= 0)
        {
            return null;
        }

        var requiredBytes = width * height * 3;
        if (_mvsFrameBuffer is null || _mvsFrameBuffer.Length < requiredBytes)
        {
            return null;
        }

        return EncodeBgrBufferToPng(_mvsFrameBuffer, requiredBytes, width, height);
    }

    private void ApplyPylonParametersLocked()
    {
        if (_camera is null)
        {
            return;
        }

        TrySetPylonParameter("GevSCPSPacketSize", _connection.PacketSize);
        TrySetPylonParameter("GevSCPD", _connection.InterPacketDelay);
        TrySetPylonParameter("GevHeartbeatTimeout", _connection.HeartbeatTimeout);
        TrySetPylonParameter("HeartbeatTimeout", _connection.HeartbeatTimeout);
        TrySetPylonParameter("Width", _slotConfig.Capture.Width);
        TrySetPylonParameter("Height", _slotConfig.Capture.Height);
        TrySetPylonParameter("AcquisitionFrameRate", _slotConfig.Capture.Fps);
        TrySetPylonParameter("ExposureTime", _connection.ExposureTime);
        TrySetPylonParameter("Gain", _connection.Gain);
        TrySetPylonParameter("TriggerMode", _connection.TriggerMode);
    }

    private void ApplyMvsParametersLocked()
    {
        if (_camera is null)
        {
            return;
        }

        TrySetMvsEnum("TriggerMode", _connection.TriggerMode);
        TrySetMvsInt("Width", _slotConfig.Capture.Width);
        TrySetMvsInt("Height", _slotConfig.Capture.Height);
        TrySetMvsFloat("AcquisitionFrameRate", (float)_slotConfig.Capture.Fps);
        TrySetMvsFloat("ExposureTime", (float)_connection.ExposureTime);
        TrySetMvsFloat("Gain", (float)_connection.Gain);
        TrySetMvsInt("GevSCPSPacketSize", _connection.PacketSize);
        TrySetMvsInt("GevSCPD", _connection.InterPacketDelay);
        TrySetMvsInt("GevHeartbeatTimeout", _connection.HeartbeatTimeout);
    }

    private byte[]? ConvertPylonImageToPng(object grabResult, int width, int height)
    {
        var converterType = GetPylonType("Basler.Pylon.PixelDataConverter");
        var pixelTypeType = GetPylonType("Basler.Pylon.PixelType");
        var imageType = GetPylonType("Basler.Pylon.IImage");

        var converter = Activator.CreateInstance(converterType);
        if (converter is null)
        {
            return TryConvertPylonViaImagePersistence(grabResult);
        }

        try
        {
            var outputPixelFormat = Enum.Parse(pixelTypeType, "BGR8packed");
            converterType.GetProperty("OutputPixelFormat")?.SetValue(converter, outputPixelFormat);

            var getBufferSizeMethod = converterType.GetMethod("GetBufferSizeForConversion", [imageType]);
            var bufferSize = Convert.ToInt64(
                getBufferSizeMethod?.Invoke(converter, [grabResult]) ?? (long)width * height * 3,
                CultureInfo.InvariantCulture);

            if (bufferSize <= 0 || bufferSize > int.MaxValue)
            {
                return TryConvertPylonViaImagePersistence(grabResult);
            }

            var destination = new byte[(int)bufferSize];
            var convertMethod = converterType
                .GetMethods()
                .FirstOrDefault(m =>
                    m.Name == "Convert" &&
                    m.IsGenericMethodDefinition &&
                    m.GetParameters().Length == 2 &&
                    m.GetParameters()[1].ParameterType == imageType);

            if (convertMethod is null)
            {
                return TryConvertPylonViaImagePersistence(grabResult);
            }

            convertMethod.MakeGenericMethod(typeof(byte)).Invoke(converter, [destination, grabResult]);

            var requiredBytes = width * height * 3;
            return EncodeBgrBufferToPng(destination, requiredBytes, width, height);
        }
        catch
        {
            return TryConvertPylonViaImagePersistence(grabResult);
        }
        finally
        {
            if (converter is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }
    }

    private byte[]? TryConvertPylonViaImagePersistence(object grabResult)
    {
        try
        {
            var imagePersistenceType = GetPylonType("Basler.Pylon.ImagePersistence");
            var imageFormatType = GetPylonType("Basler.Pylon.ImageFileFormat");
            var imageType = GetPylonType("Basler.Pylon.IImage");

            var saveMethod = imagePersistenceType.GetMethod("Save", [imageFormatType, typeof(string), imageType]);
            if (saveMethod is null)
            {
                return null;
            }

            var tempPath = Path.Combine(Path.GetTempPath(), $"imagetrainer_pylon_{Guid.NewGuid():N}.png");
            try
            {
                var pngFormat = Enum.Parse(imageFormatType, "Png");
                saveMethod.Invoke(null, [pngFormat, tempPath, grabResult]);
                return File.Exists(tempPath) ? File.ReadAllBytes(tempPath) : null;
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
        }
        catch
        {
            return null;
        }
    }

    private bool TrySetPylonParameter(string parameterName, object value)
    {
        if (_camera is null || value is null)
        {
            return false;
        }

        try
        {
            var parameters = GetPropertyValue(_camera, "Parameters");
            var itemProperty = parameters?.GetType().GetProperty("Item");
            var parameter = itemProperty?.GetValue(parameters, [parameterName]);
            if (parameter is null || GetPropertyValue(parameter, "IsWritable") is not bool writable || !writable)
            {
                return false;
            }

            var setMethod = parameter.GetType()
                .GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .FirstOrDefault(m => m.Name == "SetValue" && m.GetParameters().Length == 1);

            if (setMethod is null)
            {
                return false;
            }

            var targetType = setMethod.GetParameters()[0].ParameterType;
            var convertedValue = ConvertForTargetType(value, targetType);
            setMethod.Invoke(parameter, [convertedValue]);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private bool TrySetMvsInt(string key, int value)
    {
        if (_camera is null)
        {
            return false;
        }

        try
        {
            return InvokeMvsMethodInt(_camera, "SetIntValue", key, (long)value) == MvOk;
        }
        catch
        {
            return false;
        }
    }

    private bool TrySetMvsFloat(string key, float value)
    {
        if (_camera is null)
        {
            return false;
        }

        try
        {
            return InvokeMvsMethodInt(_camera, "SetFloatValue", key, value) == MvOk;
        }
        catch
        {
            return false;
        }
    }

    private bool TrySetMvsEnum(string key, string value)
    {
        if (_camera is null || string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        try
        {
            return InvokeMvsMethodInt(_camera, "SetEnumValueByString", key, value) == MvOk;
        }
        catch
        {
            return false;
        }
    }

    private object? SelectPylonCameraInfo(out string availableSummary)
    {
        availableSummary = string.Empty;
        var finderType = GetPylonType("Basler.Pylon.CameraFinder");
        var enumerateMethod = finderType.GetMethod("Enumerate", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
        if (enumerateMethod is null)
        {
            return null;
        }

        var infosRaw = enumerateMethod.Invoke(null, null) as IEnumerable;
        if (infosRaw is null)
        {
            return null;
        }

        var infos = infosRaw.Cast<object>().ToList();
        if (infos.Count == 0)
        {
            return null;
        }

        availableSummary = string.Join(" | ", infos.Take(4).Select(BuildPylonInfoSummary));

        var serial = NormalizeIdentity(_connection.SerialNumber);
        if (!string.IsNullOrWhiteSpace(serial))
        {
            var matched = infos.FirstOrDefault(info => MatchPylonSerial(info, serial));
            if (matched is not null)
            {
                return matched;
            }
        }

        var userId = NormalizeIdentity(_connection.DeviceUserId);
        if (!string.IsNullOrWhiteSpace(userId))
        {
            var matched = infos.FirstOrDefault(info => MatchPylonUserId(info, userId));
            if (matched is not null)
            {
                return matched;
            }
        }

        var ip = NormalizeIp(_connection.IpAddress);
        if (!string.IsNullOrWhiteSpace(ip))
        {
            var matched = infos.FirstOrDefault(info => MatchPylonIp(info, ip));
            if (matched is not null)
            {
                return matched;
            }
        }

        return string.IsNullOrWhiteSpace(serial) && string.IsNullOrWhiteSpace(userId) && string.IsNullOrWhiteSpace(ip)
            ? infos[0]
            : null;
    }

    private List<object> EnumerateMvsGigEDevices()
    {
        var result = new List<object>();
        if (_mvsAssembly is null)
        {
            return result;
        }

        var systemType = _mvsAssembly.GetType("MvCamCtrl.NET.CSystem");
        if (systemType is null)
        {
            return result;
        }

        var enumMethod = systemType.GetMethod("EnumDevices", [typeof(uint)]);
        if (enumMethod is null)
        {
            return result;
        }

        var gigeField = systemType.GetField("MV_GIGE_DEVICE", BindingFlags.Public | BindingFlags.Static);
        var gigeType = Convert.ToUInt32(gigeField?.GetValue(null) ?? 0u, CultureInfo.InvariantCulture);
        var devices = enumMethod.Invoke(null, [gigeType]) as IEnumerable;
        if (devices is null)
        {
            return result;
        }

        result.AddRange(devices.Cast<object>());
        return result;
    }

    private object? SelectMvsCameraInfo(IEnumerable<object> devices, out string availableSummary)
    {
        var deviceList = devices.ToList();
        availableSummary = string.Join(" | ", deviceList.Take(4).Select(BuildMvsInfoSummary));
        if (deviceList.Count == 0)
        {
            return null;
        }

        var serial = NormalizeIdentity(_connection.SerialNumber);
        var userId = NormalizeIdentity(_connection.DeviceUserId);
        var ip = NormalizeIp(_connection.IpAddress);

        if (!string.IsNullOrWhiteSpace(serial))
        {
            var matchedBySerial = deviceList.FirstOrDefault(device =>
                string.Equals(NormalizeIdentity(ExtractMvsSerial(device)), serial, StringComparison.OrdinalIgnoreCase));
            if (matchedBySerial is not null)
            {
                return matchedBySerial;
            }
        }

        if (!string.IsNullOrWhiteSpace(userId))
        {
            var matchedByUser = deviceList.FirstOrDefault(device =>
                string.Equals(NormalizeIdentity(ExtractMvsUserId(device)), userId, StringComparison.OrdinalIgnoreCase));
            if (matchedByUser is not null)
            {
                return matchedByUser;
            }
        }

        if (!string.IsNullOrWhiteSpace(ip))
        {
            var matchedByIp = deviceList.FirstOrDefault(device => MatchMvsIp(device, ip));
            if (matchedByIp is not null)
            {
                return matchedByIp;
            }
        }

        return string.IsNullOrWhiteSpace(serial) && string.IsNullOrWhiteSpace(userId) && string.IsNullOrWhiteSpace(ip)
            ? deviceList[0]
            : null;
    }

    private object CreatePylonCamera(object cameraInfo)
    {
        var cameraType = GetPylonType("Basler.Pylon.Camera");
        return Activator.CreateInstance(cameraType, cameraInfo)
               ?? throw new InvalidOperationException("Failed to create pylon camera instance.");
    }

    private bool TryLoadPylon(out string error)
    {
        error = string.Empty;
        if (_pylonAssembly is not null)
        {
            return true;
        }

        try
        {
            _pylonAssembly = AppDomain.CurrentDomain.GetAssemblies()
                                 .FirstOrDefault(x => string.Equals(x.GetName().Name, "Basler.Pylon", StringComparison.OrdinalIgnoreCase))
                             ?? Assembly.Load("Basler.Pylon");
            return true;
        }
        catch (Exception ex)
        {
            error = $"Pylon runtime load failed: {ex.Message}";
            return false;
        }
    }

    private bool TryLoadMvs(out string error)
    {
        error = string.Empty;
        if (_mvsAssembly is not null && _mvsCameraType is not null && _mvsFrameOutExType is not null)
        {
            return true;
        }

        try
        {
            _mvsAssembly = AppDomain.CurrentDomain.GetAssemblies()
                               .FirstOrDefault(x => string.Equals(x.GetName().Name, "MvCamCtrl.Net", StringComparison.OrdinalIgnoreCase))
                           ?? LoadMvsAssemblyFromCandidates();

            if (_mvsAssembly is null)
            {
                error = "MvCamCtrl.Net.dll could not be located.";
                return false;
            }

            _mvsCameraType = _mvsAssembly.GetType("MvCamCtrl.NET.CCamera", throwOnError: false);
            _mvsFrameOutExType = _mvsAssembly.GetType("MvCamCtrl.NET.CFrameoutEx", throwOnError: false);
            if (_mvsCameraType is null || _mvsFrameOutExType is null)
            {
                error = "MVS runtime types are missing (CCamera/CFrameoutEx).";
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            error = $"MVS runtime load failed: {ex.Message}";
            return false;
        }
    }

    private static Assembly? LoadMvsAssemblyFromCandidates()
    {
        foreach (var path in BuildMvsAssemblyCandidates())
        {
            if (File.Exists(path))
            {
                return Assembly.LoadFrom(path);
            }
        }

        return null;
    }

    private static IEnumerable<string> BuildMvsAssemblyCandidates()
    {
        var candidates = new List<string>
        {
            Path.Combine(AppContext.BaseDirectory, "MvCamCtrl.Net.dll")
        };

        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        if (!string.IsNullOrWhiteSpace(programFilesX86))
        {
            candidates.Add(Path.Combine(programFilesX86, "MVS", "Development", "DotNet", "win64", "MvCamCtrl.Net.dll"));
            candidates.Add(Path.Combine(programFilesX86, "MVS", "Development", "DotNet", "AnyCpu", "MvCamCtrl.Net.dll"));
            candidates.Add(Path.Combine(programFilesX86, "MVS", "Development", "DotNet", "win32", "MvCamCtrl.Net.dll"));
        }

        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (!string.IsNullOrWhiteSpace(programFiles))
        {
            candidates.Add(Path.Combine(programFiles, "MVS", "Development", "DotNet", "win64", "MvCamCtrl.Net.dll"));
        }

        return candidates.Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private void ReleaseCameraLocked()
    {
        if (_camera is null)
        {
            _mvsFrameBuffer = null;
            return;
        }

        if (_isMvsBackend)
        {
            ReleaseMvsCameraLocked();
        }
        else
        {
            ReleasePylonCameraLocked();
        }

        _camera = null;
        _isMvsBackend = false;
        _mvsFrameBuffer = null;
    }

    private void ReleasePylonCameraLocked()
    {
        if (_camera is null)
        {
            return;
        }

        try
        {
            StopPylonGrabbingLocked();
        }
        catch
        {
        }

        try
        {
            if (ReadBoolProperty(_camera, "IsOpen"))
            {
                InvokeMethod(_camera, "Close");
            }
        }
        catch
        {
        }

        try
        {
            InvokeMethod(_camera, "Dispose");
        }
        catch
        {
        }
    }

    private void ReleaseMvsCameraLocked()
    {
        if (_camera is null)
        {
            return;
        }

        try
        {
            _ = InvokeMvsMethodInt(_camera, "StopGrabbing");
        }
        catch
        {
        }

        try
        {
            _ = InvokeMvsMethodInt(_camera, "CloseDevice");
        }
        catch
        {
        }

        try
        {
            _ = InvokeMvsMethodInt(_camera, "DestroyHandle");
        }
        catch
        {
        }
    }

    private static byte[]? EncodeBgrBufferToPng(byte[]? source, int requiredBytes, int width, int height)
    {
        if (source is null || requiredBytes <= 0 || source.Length < requiredBytes || width <= 0 || height <= 0)
        {
            return null;
        }

        using var mat = new Mat(height, width, MatType.CV_8UC3);
        Marshal.Copy(source, 0, mat.Data, requiredBytes);
        Cv2.ImEncode(".png", mat, out var bytes);
        return bytes;
    }

    private Type GetPylonType(string fullName)
    {
        if (_pylonAssembly is null)
        {
            throw new InvalidOperationException("Pylon assembly is not loaded.");
        }

        return _pylonAssembly.GetType(fullName, throwOnError: true)
               ?? throw new InvalidOperationException($"Cannot resolve pylon type: {fullName}");
    }

    private int InvokeMvsMethodInt(object target, string methodName, params object[] args)
    {
        var method = target.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .FirstOrDefault(m => m.Name == methodName && m.GetParameters().Length == args.Length)
            ?? throw new MissingMethodException(target.GetType().FullName, methodName);

        var invokeArgs = BuildInvokeArgs(method, args);
        var result = method.Invoke(target, invokeArgs);
        return Convert.ToInt32(result ?? -1, CultureInfo.InvariantCulture);
    }

    private static object[] BuildInvokeArgs(MethodInfo method, object[] sourceArgs)
    {
        var parameters = method.GetParameters();
        var invokeArgs = new object[sourceArgs.Length];

        for (var i = 0; i < sourceArgs.Length; i++)
        {
            var parameterType = parameters[i].ParameterType;
            var targetType = parameterType.IsByRef
                ? parameterType.GetElementType() ?? parameterType
                : parameterType;
            invokeArgs[i] = ConvertForTargetType(sourceArgs[i], targetType);
        }

        return invokeArgs;
    }

    private static object ConvertForTargetType(object value, Type targetType)
    {
        if (targetType.IsInstanceOfType(value))
        {
            return value;
        }

        if (targetType.IsEnum)
        {
            return value is string text
                ? Enum.Parse(targetType, text, ignoreCase: true)
                : Enum.ToObject(targetType, value);
        }

        if (targetType == typeof(string))
        {
            return value.ToString() ?? string.Empty;
        }

        if (targetType == typeof(int))
        {
            return Convert.ToInt32(value, CultureInfo.InvariantCulture);
        }

        if (targetType == typeof(uint))
        {
            return Convert.ToUInt32(value, CultureInfo.InvariantCulture);
        }

        if (targetType == typeof(long))
        {
            return Convert.ToInt64(value, CultureInfo.InvariantCulture);
        }

        if (targetType == typeof(float))
        {
            return Convert.ToSingle(value, CultureInfo.InvariantCulture);
        }

        if (targetType == typeof(double))
        {
            return Convert.ToDouble(value, CultureInfo.InvariantCulture);
        }

        if (targetType == typeof(bool))
        {
            return Convert.ToBoolean(value, CultureInfo.InvariantCulture);
        }

        return Convert.ChangeType(value, targetType, CultureInfo.InvariantCulture);
    }

    private static void EnsureMvSuccess(int code, string operation)
    {
        if (code != MvOk)
        {
            throw new InvalidOperationException($"{operation} failed. MVS code={code}");
        }
    }

    private void EnsureMvsBufferCapacity(int requiredBytes)
    {
        if (requiredBytes <= 0)
        {
            requiredBytes = MinMvsFrameBufferSize;
        }

        if (_mvsFrameBuffer is null || _mvsFrameBuffer.Length < requiredBytes)
        {
            _mvsFrameBuffer = new byte[requiredBytes];
        }
    }

    private static bool MatchPylonSerial(object info, string expected)
    {
        var value = NormalizeIdentity(GetPylonInfoValue(info, "SerialNumber", "DeviceSerialNumber"));
        return string.Equals(value, expected, StringComparison.OrdinalIgnoreCase);
    }

    private static bool MatchPylonUserId(object info, string expected)
    {
        var value = NormalizeIdentity(GetPylonInfoValue(info, "DeviceUserID", "DeviceUserId", "UserDefinedName"));
        return string.Equals(value, expected, StringComparison.OrdinalIgnoreCase);
    }

    private static bool MatchPylonIp(object info, string expected)
    {
        var candidates = new[]
        {
            NormalizeIp(GetPylonInfoValue(info, "DeviceIpAddress")),
            NormalizeIp(GetPylonInfoValue(info, "IpAddress")),
            NormalizeIp(GetPylonInfoValue(info, "GevCurrentIPAddress"))
        };

        return candidates.Any(x => !string.IsNullOrWhiteSpace(x) && string.Equals(x, expected, StringComparison.OrdinalIgnoreCase));
    }

    private static string BuildPylonInfoSummary(object info)
    {
        var serial = GetPylonInfoValue(info, "SerialNumber", "DeviceSerialNumber");
        var userId = GetPylonInfoValue(info, "DeviceUserID", "DeviceUserId", "UserDefinedName");
        var ip = GetPylonInfoValue(info, "DeviceIpAddress", "IpAddress", "GevCurrentIPAddress");
        return $"SN={serial ?? "-"}, UID={userId ?? "-"}, IP={ip ?? "-"}";
    }

    private static string? GetPylonInfoValue(object info, params string[] keys)
    {
        foreach (var key in keys)
        {
            try
            {
                if (info is IDictionary dictionary && dictionary.Contains(key))
                {
                    var value = dictionary[key]?.ToString();
                    if (!string.IsNullOrWhiteSpace(value))
                    {
                        return value.Trim();
                    }
                }

                var containsKeyMethod = info.GetType().GetMethod("ContainsKey", [typeof(string)]);
                var hasKey = containsKeyMethod?.Invoke(info, [key]) as bool?;
                if (hasKey == true)
                {
                    var itemProperty = info.GetType().GetProperty("Item");
                    var value = itemProperty?.GetValue(info, [key])?.ToString();
                    if (!string.IsNullOrWhiteSpace(value))
                    {
                        return value.Trim();
                    }
                }
            }
            catch
            {
            }
        }

        return null;
    }

    private static string BuildMvsInfoSummary(object info)
    {
        var serial = ExtractMvsSerial(info);
        var user = ExtractMvsUserId(info);
        var ip = ExtractMvsIp(info);
        return $"SN={serial ?? "-"}, UID={user ?? "-"}, IP={ip ?? "-"}";
    }

    private static string? ExtractMvsSerial(object info) => ReadStringMember(info, "chSerialNumber");

    private static string? ExtractMvsUserId(object info)
    {
        var text = ReadStringMember(info, "UserDefinedName") ?? ReadStringMember(info, "chUserDefinedName");
        if (!string.IsNullOrWhiteSpace(text))
        {
            return text;
        }

        var rawBytes = ReadByteArrayMember(info, "chUserDefinedName");
        if (rawBytes is null || rawBytes.Length == 0)
        {
            return null;
        }

        var decoded = System.Text.Encoding.ASCII.GetString(rawBytes).Trim('\0', ' ', '\t', '\r', '\n');
        return string.IsNullOrWhiteSpace(decoded) ? null : decoded;
    }

    private static bool MatchMvsIp(object info, string expectedIp)
    {
        var candidate = NormalizeIp(ExtractMvsIp(info));
        return !string.IsNullOrWhiteSpace(candidate) && string.Equals(candidate, expectedIp, StringComparison.OrdinalIgnoreCase);
    }

    private static string? ExtractMvsIp(object info)
    {
        var directIp = ReadStringMember(info, "IpAddress");
        if (!string.IsNullOrWhiteSpace(directIp))
        {
            return directIp;
        }

        var ipValue = ReadUnsignedIntMember(info, "nCurrentIp");
        if (!ipValue.HasValue)
        {
            return null;
        }

        var bigEndian = $"{(ipValue.Value >> 24) & 0xFF}.{(ipValue.Value >> 16) & 0xFF}.{(ipValue.Value >> 8) & 0xFF}.{ipValue.Value & 0xFF}";
        var littleEndian = $"{ipValue.Value & 0xFF}.{(ipValue.Value >> 8) & 0xFF}.{(ipValue.Value >> 16) & 0xFF}.{(ipValue.Value >> 24) & 0xFF}";

        return string.Equals(bigEndian, "0.0.0.0", StringComparison.Ordinal) ? littleEndian : bigEndian;
    }

    private static uint? ReadUnsignedIntMember(object source, string memberName)
    {
        var value = ReadMember(source, memberName);
        if (value is null)
        {
            return null;
        }

        try
        {
            return Convert.ToUInt32(value, CultureInfo.InvariantCulture);
        }
        catch
        {
            return null;
        }
    }

    private static byte[]? ReadByteArrayMember(object source, string memberName) => ReadMember(source, memberName) as byte[];

    private static string? ReadStringMember(object source, string memberName)
    {
        var value = ReadMember(source, memberName);
        var text = value?.ToString();
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    private static object? ReadMember(object source, string memberName)
    {
        var type = source.GetType();
        var property = type.GetProperty(memberName, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
        if (property is not null)
        {
            return property.GetValue(source);
        }

        var field = type.GetField(memberName, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
        return field?.GetValue(source);
    }

    private static string? NormalizeIdentity(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static string? NormalizeIp(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static int ReadIntProperty(object source, string propertyName)
    {
        try
        {
            var value = GetPropertyValue(source, propertyName);
            return value is null ? 0 : Convert.ToInt32(value, CultureInfo.InvariantCulture);
        }
        catch
        {
            return 0;
        }
    }

    private static object? GetPropertyValue(object target, string propertyName)
    {
        return target.GetType().GetProperty(propertyName)?.GetValue(target);
    }

    private static bool ReadBoolProperty(object target, string propertyName)
    {
        return GetPropertyValue(target, propertyName) is bool value && value;
    }

    private static object? InvokeMethod(object target, string methodName, params object[] args)
    {
        var method = target.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .FirstOrDefault(m => m.Name == methodName && m.GetParameters().Length == args.Length)
            ?? target.GetType().GetMethod(methodName, BindingFlags.Public | BindingFlags.Instance)
            ?? throw new MissingMethodException(target.GetType().FullName, methodName);

        var invokeArgs = BuildInvokeArgs(method, args);
        return method.Invoke(target, invokeArgs);
    }
}






