using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using ImageTrainer.Models;

namespace ImageTrainer.Dialogs;

public partial class CameraSlotSettingsWindow : Window, INotifyPropertyChanged
{
    private readonly int _slotNumber;
    private readonly Func<CancellationToken, Task<IReadOnlyList<CameraDeviceInfo>>>? _refreshDevicesAsync;
    private readonly ObservableCollection<CameraDeviceInfo> _discoveredDevices = [];

    private string _slotName = string.Empty;
    private bool _enabled;
    private CameraType _selectedCameraType = CameraType.None;
    private string _role = string.Empty;
    private string _displayName = string.Empty;
    private string _timeoutMsText = "5000";
    private bool _showPreview = true;
    private string _placeholderText = string.Empty;
    private bool _reconnectEnabled = true;
    private string _reconnectMaxRetryCountText = "3";
    private string _reconnectRetryIntervalMsText = "1000";
    private string _captureWidthText = "1920";
    private string _captureHeightText = "1080";
    private string _captureFpsText = "30";
    private string _uvcCameraIndexText = "0";
    private string _uvcApiPreferenceText = "0";
    private string? _uvcPreferredDeviceName;
    private string? _uvcPreferredHardwareId;
    private bool _uvcAutoExposure = true;
    private string _uvcExposureText = "-1";
    private bool _uvcAutoFocus = true;
    private string _uvcFocusText = "-1";
    private string _uvcBufferSizeText = "3";
    private string? _baslerSerialNumber;
    private string? _baslerDeviceUserId;
    private string? _baslerIpAddress;
    private string _baslerTriggerMode = "Off";
    private string _baslerExposureTimeText = "8000";
    private string _baslerGainText = "0";
    private string _baslerPacketSizeText = "1500";
    private string _baslerInterPacketDelayText = "0";
    private string _baslerHeartbeatTimeoutText = "3000";
    private CameraDeviceInfo? _selectedDevice;

    public CameraSlotSettingsWindow(CameraSlotConfig slotConfig)
        : this(slotConfig, [], null)
    {
    }

    public CameraSlotSettingsWindow(
        CameraSlotConfig slotConfig,
        IReadOnlyList<CameraDeviceInfo> initialDevices,
        Func<CancellationToken, Task<IReadOnlyList<CameraDeviceInfo>>>? refreshDevicesAsync = null)
    {
        InitializeComponent();
        DataContext = this;

        _slotNumber = slotConfig.SlotNumber;
        _refreshDevicesAsync = refreshDevicesAsync;
        CameraTypes = Enum.GetValues<CameraType>().ToList();

        LoadFrom(slotConfig);
        LoadDeviceList(initialDevices);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public IReadOnlyList<CameraType> CameraTypes { get; }

    public ObservableCollection<CameraDeviceInfo> DiscoveredDevices => _discoveredDevices;

    public CameraSlotConfig? EditedSlot { get; private set; }

    public int SlotNumber => _slotNumber;

    public CameraDeviceInfo? SelectedDevice
    {
        get => _selectedDevice;
        set => SetField(ref _selectedDevice, value);
    }

    public string SlotName
    {
        get => _slotName;
        set => SetField(ref _slotName, value);
    }

    public bool Enabled
    {
        get => _enabled;
        set => SetField(ref _enabled, value);
    }

    public CameraType SelectedCameraType
    {
        get => _selectedCameraType;
        set => SetField(ref _selectedCameraType, value);
    }

    public string Role
    {
        get => _role;
        set => SetField(ref _role, value);
    }

    public string DisplayName
    {
        get => _displayName;
        set => SetField(ref _displayName, value);
    }

    public string TimeoutMsText
    {
        get => _timeoutMsText;
        set => SetField(ref _timeoutMsText, value);
    }

    public bool ShowPreview
    {
        get => _showPreview;
        set => SetField(ref _showPreview, value);
    }

    public string PlaceholderText
    {
        get => _placeholderText;
        set => SetField(ref _placeholderText, value);
    }

    public bool ReconnectEnabled
    {
        get => _reconnectEnabled;
        set => SetField(ref _reconnectEnabled, value);
    }

    public string ReconnectMaxRetryCountText
    {
        get => _reconnectMaxRetryCountText;
        set => SetField(ref _reconnectMaxRetryCountText, value);
    }

    public string ReconnectRetryIntervalMsText
    {
        get => _reconnectRetryIntervalMsText;
        set => SetField(ref _reconnectRetryIntervalMsText, value);
    }

    public string CaptureWidthText
    {
        get => _captureWidthText;
        set => SetField(ref _captureWidthText, value);
    }

    public string CaptureHeightText
    {
        get => _captureHeightText;
        set => SetField(ref _captureHeightText, value);
    }

    public string CaptureFpsText
    {
        get => _captureFpsText;
        set => SetField(ref _captureFpsText, value);
    }

    public string UvcCameraIndexText
    {
        get => _uvcCameraIndexText;
        set => SetField(ref _uvcCameraIndexText, value);
    }

    public string UvcApiPreferenceText
    {
        get => _uvcApiPreferenceText;
        set => SetField(ref _uvcApiPreferenceText, value);
    }

    public string? UvcPreferredDeviceName
    {
        get => _uvcPreferredDeviceName;
        set => SetField(ref _uvcPreferredDeviceName, value);
    }

    public string? UvcPreferredHardwareId
    {
        get => _uvcPreferredHardwareId;
        set => SetField(ref _uvcPreferredHardwareId, value);
    }

    public bool UvcAutoExposure
    {
        get => _uvcAutoExposure;
        set => SetField(ref _uvcAutoExposure, value);
    }

    public string UvcExposureText
    {
        get => _uvcExposureText;
        set => SetField(ref _uvcExposureText, value);
    }

    public bool UvcAutoFocus
    {
        get => _uvcAutoFocus;
        set => SetField(ref _uvcAutoFocus, value);
    }

    public string UvcFocusText
    {
        get => _uvcFocusText;
        set => SetField(ref _uvcFocusText, value);
    }

    public string UvcBufferSizeText
    {
        get => _uvcBufferSizeText;
        set => SetField(ref _uvcBufferSizeText, value);
    }

    public string? BaslerSerialNumber
    {
        get => _baslerSerialNumber;
        set => SetField(ref _baslerSerialNumber, value);
    }

    public string? BaslerDeviceUserId
    {
        get => _baslerDeviceUserId;
        set => SetField(ref _baslerDeviceUserId, value);
    }

    public string? BaslerIpAddress
    {
        get => _baslerIpAddress;
        set => SetField(ref _baslerIpAddress, value);
    }

    public string BaslerTriggerMode
    {
        get => _baslerTriggerMode;
        set => SetField(ref _baslerTriggerMode, value);
    }

    public string BaslerExposureTimeText
    {
        get => _baslerExposureTimeText;
        set => SetField(ref _baslerExposureTimeText, value);
    }

    public string BaslerGainText
    {
        get => _baslerGainText;
        set => SetField(ref _baslerGainText, value);
    }

    public string BaslerPacketSizeText
    {
        get => _baslerPacketSizeText;
        set => SetField(ref _baslerPacketSizeText, value);
    }

    public string BaslerInterPacketDelayText
    {
        get => _baslerInterPacketDelayText;
        set => SetField(ref _baslerInterPacketDelayText, value);
    }

    public string BaslerHeartbeatTimeoutText
    {
        get => _baslerHeartbeatTimeoutText;
        set => SetField(ref _baslerHeartbeatTimeoutText, value);
    }

    private void LoadFrom(CameraSlotConfig slotConfig)
    {
        SlotName = slotConfig.SlotName;
        Enabled = slotConfig.Enabled;
        SelectedCameraType = slotConfig.Type;
        Role = slotConfig.Role;
        DisplayName = slotConfig.DisplayName;
        TimeoutMsText = slotConfig.TimeoutMs.ToString();
        ShowPreview = slotConfig.Ui.ShowPreview;
        PlaceholderText = slotConfig.Ui.PlaceholderText;
        ReconnectEnabled = slotConfig.ReconnectPolicy.Enabled;
        ReconnectMaxRetryCountText = slotConfig.ReconnectPolicy.MaxRetryCount.ToString();
        ReconnectRetryIntervalMsText = slotConfig.ReconnectPolicy.RetryIntervalMs.ToString();
        CaptureWidthText = slotConfig.Capture.Width.ToString();
        CaptureHeightText = slotConfig.Capture.Height.ToString();
        CaptureFpsText = slotConfig.Capture.Fps.ToString();

        switch (slotConfig.Connection)
        {
            case UvcConnectionConfig uvc:
                UvcCameraIndexText = uvc.CameraIndex?.ToString() ?? string.Empty;
                UvcApiPreferenceText = uvc.ApiPreference.ToString();
                UvcPreferredDeviceName = uvc.PreferredDeviceName;
                UvcPreferredHardwareId = uvc.PreferredHardwareId;
                UvcAutoExposure = uvc.AutoExposure;
                UvcExposureText = uvc.Exposure.ToString();
                UvcAutoFocus = uvc.AutoFocus;
                UvcFocusText = uvc.Focus.ToString();
                UvcBufferSizeText = uvc.BufferSize.ToString();
                break;
            case BaslerConnectionConfig basler:
                BaslerSerialNumber = basler.SerialNumber;
                BaslerDeviceUserId = basler.DeviceUserId;
                BaslerIpAddress = basler.IpAddress;
                BaslerTriggerMode = basler.TriggerMode;
                BaslerExposureTimeText = basler.ExposureTime.ToString();
                BaslerGainText = basler.Gain.ToString();
                BaslerPacketSizeText = basler.PacketSize.ToString();
                BaslerInterPacketDelayText = basler.InterPacketDelay.ToString();
                BaslerHeartbeatTimeoutText = basler.HeartbeatTimeout.ToString();
                break;
        }
    }

    private void LoadDeviceList(IReadOnlyList<CameraDeviceInfo> devices)
    {
        var previousPnpId = SelectedDevice?.PnpDeviceId;
        _discoveredDevices.Clear();
        foreach (var device in devices)
        {
            _discoveredDevices.Add(device);
        }

        SelectedDevice = previousPnpId is null
            ? _discoveredDevices.FirstOrDefault()
            : _discoveredDevices.FirstOrDefault(x => string.Equals(x.PnpDeviceId, previousPnpId, StringComparison.OrdinalIgnoreCase))
              ?? _discoveredDevices.FirstOrDefault();
    }

    private async void RefreshDevicesButton_OnClick(object sender, RoutedEventArgs e)
    {
        var devices = await SafeDiscoverDevicesAsync();
        LoadDeviceList(devices);
    }

    private void ApplySelectedDeviceButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (SelectedDevice is null)
        {
            return;
        }

        if (SelectedDevice.SuggestedCameraIndex.HasValue)
        {
            UvcCameraIndexText = SelectedDevice.SuggestedCameraIndex.Value.ToString();
        }

        if (!string.IsNullOrWhiteSpace(SelectedDevice.DisplayName))
        {
            UvcPreferredDeviceName = SelectedDevice.DisplayName;
        }

        if (!string.IsNullOrWhiteSpace(SelectedDevice.PreferredHardwareId))
        {
            UvcPreferredHardwareId = SelectedDevice.PreferredHardwareId;
        }
    }

    private async Task<IReadOnlyList<CameraDeviceInfo>> SafeDiscoverDevicesAsync()
    {
        try
        {
            return _refreshDevicesAsync is null
                ? []
                : await _refreshDevicesAsync(CancellationToken.None);
        }
        catch
        {
            return [];
        }
    }

    private void SaveButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (!TryBuildSlot(out var slot, out var errorMessage))
        {
            MessageBox.Show(this, errorMessage, "카메라 설정", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        EditedSlot = slot;
        DialogResult = true;
    }

    private void CancelButton_OnClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private bool TryBuildSlot(out CameraSlotConfig slot, out string errorMessage)
    {
        slot = new CameraSlotConfig();
        errorMessage = string.Empty;

        if (!TryReadInt(TimeoutMsText, out var timeoutMs))
        {
            errorMessage = "TimeoutMs must be a valid integer.";
            return false;
        }

        if (!TryReadInt(CaptureWidthText, out var width) || width <= 0)
        {
            errorMessage = "Capture Width must be greater than 0.";
            return false;
        }

        if (!TryReadInt(CaptureHeightText, out var height) || height <= 0)
        {
            errorMessage = "Capture Height must be greater than 0.";
            return false;
        }

        if (!TryReadInt(CaptureFpsText, out var fps) || fps <= 0)
        {
            errorMessage = "Capture Fps must be greater than 0.";
            return false;
        }

        if (!TryReadInt(ReconnectMaxRetryCountText, out var maxRetryCount))
        {
            errorMessage = "Reconnect Max Retry Count must be a valid integer.";
            return false;
        }

        if (!TryReadInt(ReconnectRetryIntervalMsText, out var retryIntervalMs))
        {
            errorMessage = "Reconnect Retry Interval must be a valid integer.";
            return false;
        }

        var reconnectPolicy = new ReconnectPolicyConfig
        {
            Enabled = ReconnectEnabled,
            MaxRetryCount = maxRetryCount,
            RetryIntervalMs = retryIntervalMs
        };

        var capture = new CameraCaptureConfig
        {
            Width = width,
            Height = height,
            Fps = fps
        };

        var ui = new CameraUiConfig
        {
            ShowPreview = ShowPreview,
            PlaceholderText = string.IsNullOrWhiteSpace(PlaceholderText) ? CameraSlotTextDefaults.DefaultPreviewPlaceholder : PlaceholderText.Trim()
        };

        CameraConnectionConfig? connection = null;
        var type = Enabled ? SelectedCameraType : CameraType.None;

        if (Enabled && type == CameraType.Uvc)
        {
            if (!TryReadInt(UvcCameraIndexText, out var cameraIndex) || cameraIndex < 0)
            {
                errorMessage = "UVC CameraIndex is required.";
                return false;
            }

            if (!TryReadInt(UvcApiPreferenceText, out var apiPreference))
            {
                errorMessage = "UVC ApiPreference must be a valid integer.";
                return false;
            }

            if (!TryReadDouble(UvcExposureText, out var exposure))
            {
                errorMessage = "UVC Exposure must be a valid number.";
                return false;
            }

            if (!TryReadInt(UvcFocusText, out var focus))
            {
                errorMessage = "UVC Focus must be a valid integer.";
                return false;
            }

            if (!TryReadInt(UvcBufferSizeText, out var bufferSize) || bufferSize <= 0)
            {
                errorMessage = "UVC BufferSize must be greater than 0.";
                return false;
            }

            connection = new UvcConnectionConfig
            {
                CameraIndex = cameraIndex,
                ApiPreference = apiPreference,
                PreferredDeviceName = string.IsNullOrWhiteSpace(UvcPreferredDeviceName) ? null : UvcPreferredDeviceName.Trim(),
                PreferredHardwareId = string.IsNullOrWhiteSpace(UvcPreferredHardwareId) ? null : UvcPreferredHardwareId.Trim(),
                AutoExposure = UvcAutoExposure,
                Exposure = exposure,
                AutoFocus = UvcAutoFocus,
                Focus = focus,
                BufferSize = bufferSize
            };
        }
        else if (Enabled && type == CameraType.BaslerGigE)
        {
            if (!TryReadDouble(BaslerExposureTimeText, out var exposureTime))
            {
                errorMessage = "Basler ExposureTime must be a valid number.";
                return false;
            }

            if (!TryReadDouble(BaslerGainText, out var gain))
            {
                errorMessage = "Basler Gain must be a valid number.";
                return false;
            }

            if (!TryReadInt(BaslerPacketSizeText, out var packetSize) || packetSize <= 0)
            {
                errorMessage = "Basler PacketSize must be greater than 0.";
                return false;
            }

            if (!TryReadInt(BaslerInterPacketDelayText, out var interPacketDelay))
            {
                errorMessage = "Basler InterPacketDelay must be a valid integer.";
                return false;
            }

            if (!TryReadInt(BaslerHeartbeatTimeoutText, out var heartbeatTimeout))
            {
                errorMessage = "Basler HeartbeatTimeout must be a valid integer.";
                return false;
            }

            var baslerConnection = new BaslerConnectionConfig
            {
                SerialNumber = string.IsNullOrWhiteSpace(BaslerSerialNumber) ? null : BaslerSerialNumber.Trim(),
                DeviceUserId = string.IsNullOrWhiteSpace(BaslerDeviceUserId) ? null : BaslerDeviceUserId.Trim(),
                IpAddress = string.IsNullOrWhiteSpace(BaslerIpAddress) ? null : BaslerIpAddress.Trim(),
                TriggerMode = string.IsNullOrWhiteSpace(BaslerTriggerMode) ? "Off" : BaslerTriggerMode.Trim(),
                ExposureTime = exposureTime,
                Gain = gain,
                PacketSize = packetSize,
                InterPacketDelay = interPacketDelay,
                HeartbeatTimeout = heartbeatTimeout
            };

            if (string.IsNullOrWhiteSpace(baslerConnection.SerialNumber) &&
                string.IsNullOrWhiteSpace(baslerConnection.DeviceUserId) &&
                string.IsNullOrWhiteSpace(baslerConnection.IpAddress))
            {
                errorMessage = "Basler requires SerialNumber, DeviceUserId, or IpAddress.";
                return false;
            }

            connection = baslerConnection;
        }

        slot = new CameraSlotConfig
        {
            SlotNumber = _slotNumber,
            SlotName = string.IsNullOrWhiteSpace(SlotName) ? $"Slot{_slotNumber}" : SlotName.Trim(),
            Enabled = Enabled,
            Type = type,
            Role = string.IsNullOrWhiteSpace(Role) ? CameraSlotTextDefaults.DefaultRole : Role.Trim(),
            DisplayName = string.IsNullOrWhiteSpace(DisplayName) ? $"Slot{_slotNumber}" : DisplayName.Trim(),
            TimeoutMs = timeoutMs > 0 ? timeoutMs : 5000,
            ReconnectPolicy = reconnectPolicy,
            Capture = capture,
            Ui = ui,
            Connection = Enabled ? connection : null
        };

        return true;
    }

    private static bool TryReadInt(string? text, out int value)
    {
        return int.TryParse(text, out value);
    }

    private static bool TryReadDouble(string? text, out double value)
    {
        return double.TryParse(text, out value);
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        return true;
    }
}


