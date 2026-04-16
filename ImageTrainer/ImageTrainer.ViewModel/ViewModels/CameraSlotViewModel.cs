using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ImageTrainer.Models;
using ImageTrainer.Services.Interfaces;
using ImageTrainer.ViewModels.Services;

namespace ImageTrainer.ViewModels;

public sealed partial class CameraSlotViewModel : ObservableObject, IDisposable
{
    private const int PageSize = 50;
    private const int PreviewTargetFps = 30;
    private static readonly TimeSpan PreviewFrameInterval = TimeSpan.FromMilliseconds(1000.0 / PreviewTargetFps);
    private static readonly byte[] PlaceholderPngBytes = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAwMBAbv2FJ0AAAAASUVORK5CYII=");
    private static readonly HashSet<string> SupportedImportExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png",
        ".jpg",
        ".jpeg",
        ".bmp",
        ".tif",
        ".tiff",
        ".webp"
    };

    private readonly ICameraService _cameraService;
    private readonly IUserInteractionService _dialogService;
    private readonly string _slotStorageDirectory;
    private readonly bool _isSlotUsable;
    private readonly CameraSlotConfig _slotConfig;
    private readonly string _slotDisabledReason;
    private readonly SynchronizationContext? _uiContext;
    private readonly List<ThumbnailItemViewModel> _allThumbnails = [];
    private CancellationTokenSource? _intervalCaptureCts;
    private CancellationTokenSource? _previewLoopCts;
    private readonly object _previewFrameSync = new();
    private byte[]? _pendingPreviewFrameBytes;
    private int _previewUiUpdateScheduled;
    private int _lastSelectedIndex = -1;
    private int _sequenceCounter;
    private bool _disposed;

    public CameraSlotViewModel(
        CameraSlotConfig config,
        ICameraService cameraService,
        IUserInteractionService dialogService,
        string slotStorageDirectory)
    {
        _cameraService = cameraService;
        _dialogService = dialogService;
        _slotStorageDirectory = ResolveSlotStorageDirectory(slotStorageDirectory, config.SlotNumber);
        _slotConfig = CloneSlotConfig(config);
        _uiContext = SynchronizationContext.Current;
        _cameraService.StateChanged += OnServiceStateChanged;

        Directory.CreateDirectory(_slotStorageDirectory);

        SlotNumber = _slotConfig.SlotNumber;
        SlotName = _slotConfig.SlotName;
        DisplayName = _slotConfig.DisplayName;
        Role = _slotConfig.Role;
        CameraTypeText = _slotConfig.Type.ToString();
        PreviewPlaceholderText = _slotConfig.Ui.PlaceholderText;

        _isSlotUsable = _slotConfig.Enabled && _slotConfig.Type != CameraType.None;
        _slotDisabledReason = string.IsNullOrWhiteSpace(config.ValidationError)
            ? "사용 안 함 또는 미설정 슬롯"
            : config.ValidationError;
        SlotStatusMessage = _isSlotUsable
            ? "연결 준비 완료"
            : _slotDisabledReason;

        Labels = [];
        PagedThumbnails = [];
        Labels.Add("Unlabeled");
        selectedLabel = Labels[0];

        captureMode = CaptureMode.Manual;
        intervalSeconds = 5;

        AddLabelCommand = new AsyncRelayCommand(AddLabelAsync, CanEditLabel);
        RemoveLabelCommand = new AsyncRelayCommand(RemoveLabelAsync, CanEditLabel);
        ChangeLabelCommand = new AsyncRelayCommand(ChangeLabelAsync, CanEditLabel);
        DeleteSelectedImagesCommand = new AsyncRelayCommand(DeleteSelectedImagesAsync, CanEditLabel);
        OpenCameraSettingsCommand = new AsyncRelayCommand(OpenCameraSettingsAsync, CanOpenSettings);
        ImportImagesCommand = new AsyncRelayCommand(ImportImagesAsync, CanImportImages);
        CaptureCommand = new AsyncRelayCommand(ExecuteCaptureAsync, CanCapture);
        ConnectCommand = new AsyncRelayCommand(ConnectAsync, CanConnect);
        DisconnectCommand = new AsyncRelayCommand(DisconnectAsync, CanDisconnect);
        StartCommand = new AsyncRelayCommand(StartAsync, CanStart);
        StopCommand = new AsyncRelayCommand(StopAsync, CanStop);
        ReconnectCommand = new AsyncRelayCommand(ReconnectAsync, CanReconnect);
        NextPageCommand = new RelayCommand(NextPage, CanMoveNextPage);
        PreviousPageCommand = new RelayCommand(PreviousPage, CanMovePreviousPage);

        RefreshFromService();
    }

    public int SlotNumber { get; }

    public string SlotName { get; }

    public string DisplayName { get; }

    public string Role { get; }

    public string CameraTypeText { get; }

    public string PreviewPlaceholderText { get; }

    public ObservableCollection<string> Labels { get; }

    public ObservableCollection<ThumbnailItemViewModel> PagedThumbnails { get; }

    public IAsyncRelayCommand AddLabelCommand { get; }

    public IAsyncRelayCommand RemoveLabelCommand { get; }

    public IAsyncRelayCommand ChangeLabelCommand { get; }

    public IAsyncRelayCommand DeleteSelectedImagesCommand { get; }

    public IAsyncRelayCommand CaptureCommand { get; }

    public IAsyncRelayCommand ConnectCommand { get; }

    public IAsyncRelayCommand DisconnectCommand { get; }

    public IAsyncRelayCommand StartCommand { get; }

    public IAsyncRelayCommand StopCommand { get; }

    public IAsyncRelayCommand ReconnectCommand { get; }

    public IAsyncRelayCommand OpenCameraSettingsCommand { get; }

    public IAsyncRelayCommand ImportImagesCommand { get; }

    public IRelayCommand NextPageCommand { get; }

    public IRelayCommand PreviousPageCommand { get; }

    [ObservableProperty]
    private string selectedLabel = string.Empty;

    [ObservableProperty]
    private string previewStatusText = "연결 안 됨";

    [ObservableProperty]
    private string? previewImagePath;

    [ObservableProperty]
    private byte[]? previewImageBytes;

    [ObservableProperty]
    private string slotStatusMessage = string.Empty;

    [ObservableProperty]
    private int currentPage = 1;

    [ObservableProperty]
    private int totalPages = 1;

    [ObservableProperty]
    private bool isInteractionLocked;

    [ObservableProperty]
    private CaptureMode captureMode;

    [ObservableProperty]
    private int intervalSeconds;

    [ObservableProperty]
    private bool isIntervalCapturing;

    [ObservableProperty]
    private bool isCameraBusy;

    [ObservableProperty]
    private string connectionStatusText = "연결 안 됨";

    [ObservableProperty]
    private string errorMessage = string.Empty;

    public bool HasPreviewImage => PreviewImageBytes is { Length: > 0 };

    public string PageText => $"{CurrentPage} / {TotalPages}";

    public string CaptureButtonText => CaptureMode switch
    {
        CaptureMode.Interval when IsIntervalCapturing => "인터벌 중지",
        CaptureMode.Interval => "인터벌 시작",
        _ => "촬영"
    };

    public bool IsManualMode
    {
        get => CaptureMode is CaptureMode.Manual or CaptureMode.Single;
        set
        {
            if (value && !IsInteractionLocked)
            {
                CaptureMode = CaptureMode.Manual;
            }
        }
    }

    public bool IsIntervalMode
    {
        get => CaptureMode == CaptureMode.Interval;
        set
        {
            if (value && !IsInteractionLocked)
            {
                CaptureMode = CaptureMode.Interval;
            }
        }
    }

    public bool IsKeyboardMode
    {
        get => CaptureMode == CaptureMode.Keyboard;
        set
        {
            if (value && !IsInteractionLocked)
            {
                CaptureMode = CaptureMode.Keyboard;
            }
        }
    }

    public event EventHandler? DataChanged;

    partial void OnCaptureModeChanged(CaptureMode value)
    {
        OnPropertyChanged(nameof(IsManualMode));
        OnPropertyChanged(nameof(IsIntervalMode));
        OnPropertyChanged(nameof(IsKeyboardMode));
        OnPropertyChanged(nameof(CaptureButtonText));

        if (value != CaptureMode.Interval)
        {
            StopIntervalCapture();
        }

        RaiseDataChanged();
    }

    partial void OnIsIntervalCapturingChanged(bool value)
    {
        OnPropertyChanged(nameof(CaptureButtonText));
    }

    partial void OnIsCameraBusyChanged(bool value)
    {
        ImportImagesCommand.NotifyCanExecuteChanged();
        CaptureCommand.NotifyCanExecuteChanged();
        ConnectCommand.NotifyCanExecuteChanged();
        DisconnectCommand.NotifyCanExecuteChanged();
        StartCommand.NotifyCanExecuteChanged();
        StopCommand.NotifyCanExecuteChanged();
        ReconnectCommand.NotifyCanExecuteChanged();
    }

    partial void OnCurrentPageChanged(int value)
    {
        UpdatePagedThumbnails();
        OnPropertyChanged(nameof(PageText));
    }

    partial void OnPreviewImageBytesChanged(byte[]? value)
    {
        OnPropertyChanged(nameof(HasPreviewImage));
    }

    partial void OnIsInteractionLockedChanged(bool value)
    {
        ImportImagesCommand.NotifyCanExecuteChanged();
        AddLabelCommand.NotifyCanExecuteChanged();
        RemoveLabelCommand.NotifyCanExecuteChanged();
        ChangeLabelCommand.NotifyCanExecuteChanged();
        DeleteSelectedImagesCommand.NotifyCanExecuteChanged();
        CaptureCommand.NotifyCanExecuteChanged();
        ConnectCommand.NotifyCanExecuteChanged();
        DisconnectCommand.NotifyCanExecuteChanged();
        StartCommand.NotifyCanExecuteChanged();
        StopCommand.NotifyCanExecuteChanged();
        ReconnectCommand.NotifyCanExecuteChanged();
        OpenCameraSettingsCommand.NotifyCanExecuteChanged();
        NextPageCommand.NotifyCanExecuteChanged();
        PreviousPageCommand.NotifyCanExecuteChanged();

        if (value)
        {
            StopIntervalCapture();
        }
    }

    public async Task TryCaptureByKeyboardAsync(int slotNumber)
    {
        if (CaptureMode != CaptureMode.Keyboard || slotNumber != SlotNumber)
        {
            return;
        }

        await ExecuteCaptureAsync(ShotTriggerContext.KeyboardShortcut);
    }

    public async Task ReleaseCameraForExternalSessionAsync(CancellationToken cancellationToken = default)
    {
        StopIntervalCapture();
        StopPreviewLoop();

        try
        {
            if (_cameraService.IsRunning)
            {
                await _cameraService.StopAsync(cancellationToken);
            }
        }
        catch
        {
            // Ignore stop errors during external session hand-off.
        }

        try
        {
            if (_cameraService.IsConnected)
            {
                await _cameraService.DisconnectAsync(cancellationToken);
            }
        }
        catch
        {
            // Ignore disconnect errors during external session hand-off.
        }

        RefreshFromService();
    }

    public void ApplyPersistedData(SlotData slotData)
    {
        Labels.Clear();
        foreach (var label in slotData.Labels.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            Labels.Add(label.Trim());
        }

        if (Labels.Count == 0)
        {
            Labels.Add("Unlabeled");
        }

        SelectedLabel = Labels.Contains(SelectedLabel) ? SelectedLabel : Labels[0];

        _allThumbnails.Clear();
        foreach (var item in slotData.CapturedImages
                     .Where(x => x.SlotNumber == 0 || x.SlotNumber == SlotNumber)
                     .Where(x => !x.IsDeleted)
                     .OrderByDescending(x => x.CapturedUtc))
        {
            var filePath = ResolveExistingFilePath(item.FilePath, item.FileName);
            _allThumbnails.Add(new ThumbnailItemViewModel(
                item.ImageId.ToString("N"),
                item.FileName,
                filePath,
                string.IsNullOrWhiteSpace(item.Label) ? "Unlabeled" : item.Label,
                item.CapturedUtc.UtcDateTime,
                item.CaptureMode,
                item.TriggerContext,
                item.SequenceNumber));
        }

        _sequenceCounter = _allThumbnails.Count == 0
            ? 0
            : _allThumbnails.Max(x => x.SequenceNumber);
        _lastSelectedIndex = -1;
        PreviewImagePath = _allThumbnails.FirstOrDefault()?.FilePath;

        CaptureMode = slotData.CaptureMode;
        RecalculatePaging();
    }

    public SlotData ExportSlotData()
    {
        var slotRoot = Path.GetFullPath(_slotStorageDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;

        return new SlotData
        {
            SlotNumber = SlotNumber,
            SlotName = SlotName,
            Enabled = _isSlotUsable,
            CaptureMode = CaptureMode,
            Labels = Labels.ToList(),
            CapturedImages = _allThumbnails
                .Where(x => IsPathUnderRoot(x.FilePath, slotRoot))
                .Select(x => new CapturedImageRecord
                {
                    ImageId = Guid.TryParseExact(x.Id, "N", out var id) ? id : Guid.NewGuid(),
                    SlotNumber = SlotNumber,
                    FileName = x.FileName,
                    FilePath = x.FilePath,
                    ThumbnailPath = x.FilePath,
                    Label = x.Label,
                    CaptureMode = x.CaptureMode,
                    TriggerContext = x.TriggerContext,
                    CapturedUtc = x.CreatedAtUtc,
                    SequenceNumber = x.SequenceNumber,
                    IsDeleted = false
                })
                .ToList()
        };
    }

    public void SelectThumbnailFromUi(ThumbnailItemViewModel? item, bool useRangeSelection)
    {
        if (!CanUseSlot() || item is null)
        {
            return;
        }

        var index = _allThumbnails.IndexOf(item);
        if (index < 0)
        {
            return;
        }

        if (_lastSelectedIndex < 0 || _lastSelectedIndex >= _allThumbnails.Count)
        {
            _lastSelectedIndex = -1;
        }

        if (useRangeSelection && _lastSelectedIndex >= 0)
        {
            var min = Math.Min(index, _lastSelectedIndex);
            var max = Math.Max(index, _lastSelectedIndex);
            for (var i = min; i <= max; i++)
            {
                _allThumbnails[i].IsSelected = true;
            }
            _lastSelectedIndex = index;
        }
        else
        {
            item.IsSelected = !item.IsSelected;
            _lastSelectedIndex = index;
        }
    }

    public void ClearSelectionFromUi()
    {
        if (!CanUseSlot())
        {
            return;
        }

        foreach (var item in _allThumbnails.Where(x => x.IsSelected))
        {
            item.IsSelected = false;
        }

        _lastSelectedIndex = -1;
    }

    private bool CanUseSlot() => _isSlotUsable && !IsInteractionLocked;

    private bool CanOpenSettings() => !IsInteractionLocked && !IsCameraBusy;

    private bool CanEditLabel() => CanUseSlot();

    private bool CanImportImages() => CanUseSlot() && !IsCameraBusy;

    private bool CanCapture() => CanUseSlot() && !IsCameraBusy && _cameraService.IsRunning;

    private bool CanConnect() => CanUseSlot() && !IsCameraBusy && !_cameraService.IsConnected;

    private bool CanDisconnect() => CanUseSlot() && !IsCameraBusy && _cameraService.IsConnected;

    private bool CanStart() => CanUseSlot() && !IsCameraBusy && _cameraService.IsConnected && !_cameraService.IsRunning;

    private bool CanStop() => CanUseSlot() && !IsCameraBusy && _cameraService.IsRunning;

    private bool CanReconnect() => CanUseSlot() && !IsCameraBusy;

    private bool CanMoveNextPage() => CanUseSlot() && CurrentPage < TotalPages;

    private bool CanMovePreviousPage() => CanUseSlot() && CurrentPage > 1;

    private async Task AddLabelAsync()
    {
        var input = await _dialogService.PromptTextAsync("라벨 추가", $"Slot {SlotNumber} 라벨 이름을 입력하세요.");
        if (string.IsNullOrWhiteSpace(input))
        {
            return;
        }

        var normalized = input.Trim();
        if (Labels.Contains(normalized))
        {
            _dialogService.ShowInfo("라벨 추가", "이미 존재하는 라벨입니다.");
            return;
        }

        Labels.Add(normalized);
        SelectedLabel = normalized;
        RaiseDataChanged();
    }

    private async Task RemoveLabelAsync()
    {
        if (string.IsNullOrWhiteSpace(SelectedLabel))
        {
            return;
        }

        if (Labels.Count <= 1)
        {
            _dialogService.ShowInfo("라벨 삭제", "최소 1개의 라벨은 유지되어야 합니다.");
            return;
        }

        var confirm = await _dialogService.ConfirmAsync("라벨 삭제", $"'{SelectedLabel}' 라벨을 삭제하시겠습니까?");
        if (!confirm)
        {
            return;
        }

        var removed = SelectedLabel;
        Labels.Remove(removed);
        SelectedLabel = Labels[0];

        foreach (var item in _allThumbnails.Where(x => string.Equals(x.Label, removed, StringComparison.OrdinalIgnoreCase)))
        {
            item.Label = SelectedLabel;
        }

        RaiseDataChanged();
    }

    private async Task ChangeLabelAsync()
    {
        var selected = _allThumbnails.Where(x => x.IsSelected).ToList();
        if (selected.Count == 0)
        {
            _dialogService.ShowInfo("라벨 변경", "선택된 이미지가 없습니다.");
            return;
        }

        var input = await _dialogService.PromptTextAsync("라벨 변경", "변경할 라벨명을 입력하세요.", SelectedLabel);
        if (string.IsNullOrWhiteSpace(input))
        {
            return;
        }

        var normalized = input.Trim();
        if (!Labels.Contains(normalized))
        {
            Labels.Add(normalized);
        }

        foreach (var item in selected)
        {
            item.Label = normalized;
        }

        SelectedLabel = normalized;
        RaiseDataChanged();
    }

    private async Task DeleteSelectedImagesAsync()
    {
        var selected = _allThumbnails.Where(x => x.IsSelected).ToList();
        if (selected.Count == 0)
        {
            _dialogService.ShowInfo("삭제", "선택된 이미지가 없습니다.");
            return;
        }

        var confirm = await _dialogService.ConfirmAsync("삭제", $"선택된 이미지 {selected.Count}개를 삭제하시겠습니까?");
        if (!confirm)
        {
            return;
        }

        foreach (var item in selected)
        {
            _allThumbnails.Remove(item);
            TryDeleteCapturedFile(item.FilePath);
        }

        _lastSelectedIndex = -1;
        RecalculatePaging();
        RaiseDataChanged();
    }

    private async Task ConnectAsync()
    {
        await ExecuteCameraActionAsync(_cameraService.ConnectAsync);
    }

    private async Task DisconnectAsync()
    {
        await ExecuteCameraActionAsync(_cameraService.DisconnectAsync);
        StopPreviewLoop();
    }

    private async Task StartAsync()
    {
        await ExecuteCameraActionAsync(_cameraService.StartAsync);
        if (_cameraService.IsRunning)
        {
            await UpdatePreviewSnapshotAsync();
        }
    }

    private async Task StopAsync()
    {
        await ExecuteCameraActionAsync(_cameraService.StopAsync);
        StopPreviewLoop();
    }

    private async Task ReconnectAsync()
    {
        await ExecuteCameraActionAsync(_cameraService.ReconnectAsync);
        if (_cameraService.IsConnected)
        {
            await UpdatePreviewSnapshotAsync();
        }
    }

    private async Task ExecuteCameraActionAsync(Func<CancellationToken, Task> action)
    {
        if (!CanUseSlot() || IsCameraBusy)
        {
            return;
        }

        IsCameraBusy = true;
        try
        {
            await action(CancellationToken.None);
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsCameraBusy = false;
            RefreshFromService();
        }
    }

    private async Task OpenCameraSettingsAsync()
    {
        if (!CanOpenSettings())
        {
            return;
        }

        try
        {
            var saved = await _dialogService.EditCameraSlotAsync(CloneSlotConfig(_slotConfig));
            if (!saved)
            {
                return;
            }

            _dialogService.ShowInfo("카메라 설정", $"Slot {SlotNumber} 설정이 저장되었습니다. 자동 새로고침됩니다.");
        }
        catch (Exception ex)
        {
            _dialogService.ShowInfo("카메라 설정", $"설정 저장 중 오류가 발생했습니다: {ex.Message}");
        }
    }

    private async Task ImportImagesAsync()
    {
        if (!CanImportImages())
        {
            return;
        }

        var selectedFiles = await _dialogService.PickImageFilesAsync(_slotStorageDirectory);
        if (selectedFiles.Count == 0)
        {
            return;
        }

        IsCameraBusy = true;
        var importedCount = 0;
        var skippedCount = 0;

        try
        {
            Directory.CreateDirectory(_slotStorageDirectory);

            foreach (var sourceFile in selectedFiles)
            {
                if (string.IsNullOrWhiteSpace(sourceFile) || !File.Exists(sourceFile))
                {
                    skippedCount++;
                    continue;
                }

                var extension = Path.GetExtension(sourceFile);
                if (string.IsNullOrWhiteSpace(extension) || !SupportedImportExtensions.Contains(extension))
                {
                    skippedCount++;
                    continue;
                }

                try
                {
                    _sequenceCounter++;
                    var destinationPath = BuildImportDestinationPath(sourceFile, _sequenceCounter);
                    File.Copy(sourceFile, destinationPath, overwrite: false);

                    var label = ResolveImportedLabel(sourceFile);
                    if (!Labels.Contains(label))
                    {
                        Labels.Add(label);
                    }

                    var item = new ThumbnailItemViewModel(
                        Guid.NewGuid().ToString("N"),
                        Path.GetFileName(destinationPath),
                        destinationPath,
                        label,
                        DateTime.UtcNow,
                        CaptureMode.Manual,
                        ShotTriggerContext.Import,
                        _sequenceCounter);
                    _allThumbnails.Insert(0, item);
                    importedCount++;
                }
                catch
                {
                    skippedCount++;
                }
            }

            if (importedCount > 0)
            {
                CurrentPage = 1;
                PreviewImagePath = _allThumbnails.FirstOrDefault()?.FilePath;
                RecalculatePaging();
                RaiseDataChanged();
            }

            SlotStatusMessage = importedCount > 0
                ? $"Imported {importedCount} image(s). Skipped {skippedCount}."
                : "No images were imported.";
        }
        finally
        {
            IsCameraBusy = false;
            RefreshFromService();
        }
    }

    private async Task ExecuteCaptureAsync()
    {
        await ExecuteCaptureAsync(ShotTriggerContext.CaptureButton);
    }

    private async Task ExecuteCaptureAsync(ShotTriggerContext triggerContext)
    {
        if (!_cameraService.IsRunning)
        {
            _dialogService.ShowInfo("촬영 안내", "촬영 전에 카메라 연결 후 시작 버튼을 눌러 주세요.");
            return;
        }

        if (CaptureMode == CaptureMode.Interval)
        {
            if (IsIntervalCapturing)
            {
                StopIntervalCapture();
            }
            else
            {
                await StartIntervalCaptureAsync();
            }

            return;
        }

        await CaptureOnceAsync(CaptureMode, triggerContext);
    }

    private async Task StartIntervalCaptureAsync()
    {
        if (IntervalSeconds <= 0)
        {
            IntervalSeconds = 1;
        }

        StopIntervalCapture();
        _intervalCaptureCts = new CancellationTokenSource();
        IsIntervalCapturing = true;

        try
        {
            while (_intervalCaptureCts is not null && !_intervalCaptureCts.IsCancellationRequested)
            {
                if (!_cameraService.IsRunning)
                {
                    SlotStatusMessage = "카메라가 중지되어 인터벌 촬영을 종료합니다.";
                    break;
                }

                await CaptureOnceAsync(CaptureMode.Interval, ShotTriggerContext.IntervalTimer);
                await Task.Delay(TimeSpan.FromSeconds(IntervalSeconds), _intervalCaptureCts.Token);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            IsIntervalCapturing = false;
        }
    }

    private void StopIntervalCapture()
    {
        if (_intervalCaptureCts is null)
        {
            IsIntervalCapturing = false;
            return;
        }

        _intervalCaptureCts.Cancel();
        _intervalCaptureCts.Dispose();
        _intervalCaptureCts = null;
        IsIntervalCapturing = false;
    }

    private async Task CaptureOnceAsync(CaptureMode mode, ShotTriggerContext triggerContext)
    {
        Directory.CreateDirectory(_slotStorageDirectory);

        var timestamp = DateTime.UtcNow;
        var fileName = $"slot{SlotNumber}_{timestamp:yyyyMMdd_HHmmss_fff}.png";
        var filePath = Path.Combine(_slotStorageDirectory, fileName);
        var label = string.IsNullOrWhiteSpace(SelectedLabel) ? "Unlabeled" : SelectedLabel;
        _sequenceCounter++;

        var imageBytes = await CaptureFrameOffUiAsync();
        if (imageBytes is null || imageBytes.Length == 0)
        {
            imageBytes = PlaceholderPngBytes;
        }

        await File.WriteAllBytesAsync(filePath, imageBytes);

        var item = new ThumbnailItemViewModel(
            Guid.NewGuid().ToString("N"),
            fileName,
            filePath,
            label,
            timestamp,
            mode,
            triggerContext,
            _sequenceCounter);
        _allThumbnails.Insert(0, item);
        PreviewImagePath = filePath;
        QueuePreviewFrameForUi(imageBytes);

        CurrentPage = 1;
        RecalculatePaging();
        RaiseDataChanged();
    }

    private string BuildImportDestinationPath(string sourceFilePath, int sequenceNumber)
    {
        var extension = Path.GetExtension(sourceFilePath);
        if (string.IsNullOrWhiteSpace(extension))
        {
            extension = ".png";
        }

        var sourceName = Path.GetFileNameWithoutExtension(sourceFilePath);
        sourceName = SanitizePathSegment(sourceName);
        if (string.IsNullOrWhiteSpace(sourceName))
        {
            sourceName = "imported";
        }

        var candidateIndex = 0;
        while (true)
        {
            var suffix = candidateIndex == 0 ? string.Empty : $"_{candidateIndex:D2}";
            var fileName = $"slot{SlotNumber}_import_{DateTime.UtcNow:yyyyMMdd_HHmmss_fff}_{sequenceNumber:D6}_{sourceName}{suffix}{extension}";
            var destinationPath = Path.Combine(_slotStorageDirectory, fileName);
            if (!File.Exists(destinationPath))
            {
                return destinationPath;
            }

            candidateIndex++;
        }
    }

    private string ResolveImportedLabel(string sourceFilePath)
    {
        if (!string.IsNullOrWhiteSpace(SelectedLabel) &&
            !string.Equals(SelectedLabel, "Unlabeled", StringComparison.OrdinalIgnoreCase))
        {
            return SelectedLabel;
        }

        try
        {
            var parentDirectory = Path.GetDirectoryName(sourceFilePath);
            var parentName = string.IsNullOrWhiteSpace(parentDirectory)
                ? string.Empty
                : Path.GetFileName(parentDirectory);
            var sanitized = SanitizePathSegment(parentName);
            if (!string.IsNullOrWhiteSpace(sanitized))
            {
                return sanitized;
            }
        }
        catch
        {
            // Fallback to default label.
        }

        return "Unlabeled";
    }

    private static string SanitizePathSegment(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var invalid = Path.GetInvalidFileNameChars();
        return new string(value.Where(ch => Array.IndexOf(invalid, ch) < 0).ToArray()).Trim();
    }

    private void NextPage()
    {
        if (CurrentPage < TotalPages)
        {
            CurrentPage++;
        }
    }

    private void PreviousPage()
    {
        if (CurrentPage > 1)
        {
            CurrentPage--;
        }
    }

    private void RecalculatePaging()
    {
        TotalPages = Math.Max(1, (int)Math.Ceiling(_allThumbnails.Count / (double)PageSize));
        if (CurrentPage > TotalPages)
        {
            CurrentPage = TotalPages;
        }
        else
        {
            UpdatePagedThumbnails();
            OnPropertyChanged(nameof(PageText));
        }

        NextPageCommand.NotifyCanExecuteChanged();
        PreviousPageCommand.NotifyCanExecuteChanged();
    }

    private void UpdatePagedThumbnails()
    {
        PagedThumbnails.Clear();
        var pageItems = _allThumbnails
            .Skip((CurrentPage - 1) * PageSize)
            .Take(PageSize)
            .ToList();

        foreach (var item in pageItems)
        {
            PagedThumbnails.Add(item);
        }

        NextPageCommand.NotifyCanExecuteChanged();
        PreviousPageCommand.NotifyCanExecuteChanged();
    }

    private void OnServiceStateChanged(object? sender, EventArgs e)
    {
        RefreshFromService();
    }

    private void RefreshFromService()
    {
        ErrorMessage = _cameraService.LastError ?? string.Empty;

        if (!_isSlotUsable)
        {
            PreviewStatusText = "미설정";
            ConnectionStatusText = "사용 안 함";
            SlotStatusMessage = _slotDisabledReason;
            NotifyCameraCommandsChanged();
            return;
        }

        if (_cameraService.IsRunning)
        {
            PreviewStatusText = "실행 중";
            ConnectionStatusText = "스트리밍 중";
            SlotStatusMessage = "카메라 촬영 가능 상태입니다.";
            StartPreviewLoopIfNeeded();
            NotifyCameraCommandsChanged();
            return;
        }

        StopPreviewLoop();

        if (_cameraService.IsConnected)
        {
            PreviewStatusText = "연결됨";
            ConnectionStatusText = "연결됨";
            SlotStatusMessage = "카메라가 연결되었습니다. 촬영 버튼을 사용할 수 있습니다.";
            NotifyCameraCommandsChanged();
            return;
        }

        if (!string.IsNullOrWhiteSpace(_cameraService.LastError))
        {
            PreviewStatusText = "오류";
            ConnectionStatusText = "오류";
            SlotStatusMessage = _cameraService.LastError!;
            NotifyCameraCommandsChanged();
            return;
        }

        PreviewStatusText = "연결 안 됨";
        ConnectionStatusText = "연결 안 됨";
        SlotStatusMessage = "카메라가 연결되지 않았습니다.";
        NotifyCameraCommandsChanged();
    }

    private void RaiseDataChanged()
    {
        DataChanged?.Invoke(this, EventArgs.Empty);
    }

    private static CameraSlotConfig CloneSlotConfig(CameraSlotConfig source)
    {
        return new CameraSlotConfig
        {
            SlotNumber = source.SlotNumber,
            SlotName = source.SlotName,
            Enabled = source.Enabled,
            Type = source.Type,
            Role = source.Role,
            DisplayName = source.DisplayName,
            TimeoutMs = source.TimeoutMs,
            ReconnectPolicy = new ReconnectPolicyConfig
            {
                Enabled = source.ReconnectPolicy.Enabled,
                MaxRetryCount = source.ReconnectPolicy.MaxRetryCount,
                RetryIntervalMs = source.ReconnectPolicy.RetryIntervalMs
            },
            Capture = new CameraCaptureConfig
            {
                Width = source.Capture.Width,
                Height = source.Capture.Height,
                Fps = source.Capture.Fps
            },
            Ui = new CameraUiConfig
            {
                ShowPreview = source.Ui.ShowPreview,
                PlaceholderText = source.Ui.PlaceholderText
            },
            Connection = source.Connection switch
            {
                UvcConnectionConfig uvc => new UvcConnectionConfig
                {
                    CameraIndex = uvc.CameraIndex,
                    ApiPreference = uvc.ApiPreference,
                    PreferredDeviceName = uvc.PreferredDeviceName,
                    PreferredHardwareId = uvc.PreferredHardwareId,
                    AutoExposure = uvc.AutoExposure,
                    Exposure = uvc.Exposure,
                    AutoFocus = uvc.AutoFocus,
                    Focus = uvc.Focus,
                    BufferSize = uvc.BufferSize
                },
                BaslerConnectionConfig basler => new BaslerConnectionConfig
                {
                    SerialNumber = basler.SerialNumber,
                    DeviceUserId = basler.DeviceUserId,
                    IpAddress = basler.IpAddress,
                    TriggerMode = basler.TriggerMode,
                    ExposureTime = basler.ExposureTime,
                    Gain = basler.Gain,
                    PacketSize = basler.PacketSize,
                    InterPacketDelay = basler.InterPacketDelay,
                    HeartbeatTimeout = basler.HeartbeatTimeout
                },
                _ => null
            }
        };
    }

    private void NotifyCameraCommandsChanged()
    {
        ImportImagesCommand.NotifyCanExecuteChanged();
        CaptureCommand.NotifyCanExecuteChanged();
        ConnectCommand.NotifyCanExecuteChanged();
        DisconnectCommand.NotifyCanExecuteChanged();
        StartCommand.NotifyCanExecuteChanged();
        StopCommand.NotifyCanExecuteChanged();
        ReconnectCommand.NotifyCanExecuteChanged();
    }

    private void TryDeleteCapturedFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return;
        }

        string fullPath;
        string allowedRoot;
        try
        {
            fullPath = Path.GetFullPath(filePath);
            allowedRoot = Path.GetFullPath(_slotStorageDirectory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
        }
        catch
        {
            return;
        }

        if (!fullPath.StartsWith(allowedRoot, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (File.Exists(fullPath))
        {
            File.Delete(fullPath);
        }
    }

    private static bool IsPathUnderRoot(string filePath, string rootPath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        try
        {
            var fullPath = Path.GetFullPath(filePath);
            return fullPath.StartsWith(rootPath, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private async Task UpdatePreviewSnapshotAsync()
    {
        var imageBytes = await CaptureFrameOffUiAsync();
        if (imageBytes is null || imageBytes.Length == 0)
        {
            return;
        }

        QueuePreviewFrameForUi(imageBytes);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        StopPreviewLoop();
        StopIntervalCapture();
        _cameraService.StateChanged -= OnServiceStateChanged;
    }

    private string ResolveExistingFilePath(string originalPath, string fileName)
    {
        if (!string.IsNullOrWhiteSpace(originalPath))
        {
            try
            {
                var full = Path.GetFullPath(originalPath);
                if (File.Exists(full))
                {
                    return full;
                }
            }
            catch
            {
                // Ignore invalid path and continue fallback checks.
            }
        }

        if (!string.IsNullOrWhiteSpace(fileName))
        {
            var fallback = Path.Combine(_slotStorageDirectory, fileName);
            if (File.Exists(fallback))
            {
                return fallback;
            }
        }

        return originalPath;
    }

    private static string ResolveSlotStorageDirectory(string configuredDirectory, int slotNumber)
    {
        var expectedRoot = Path.Combine(AppContext.BaseDirectory, "Data", "Images");
        var expectedPath = Path.Combine(expectedRoot, $"Slot{slotNumber}");
        if (string.IsNullOrWhiteSpace(configuredDirectory))
        {
            return expectedPath;
        }

        try
        {
            var fullConfigured = Path.GetFullPath(configuredDirectory.Trim());
            var normalizedExpected = Path.GetFullPath(expectedPath);
            if (fullConfigured.Equals(normalizedExpected, StringComparison.OrdinalIgnoreCase))
            {
                return fullConfigured;
            }

            var trimmed = fullConfigured.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var leaf = Path.GetFileName(trimmed);
            if (leaf.Equals("Images", StringComparison.OrdinalIgnoreCase))
            {
                return Path.Combine(trimmed, $"Slot{slotNumber}");
            }

            if (leaf.StartsWith("Slot", StringComparison.OrdinalIgnoreCase) &&
                !leaf.Equals($"Slot{slotNumber}", StringComparison.OrdinalIgnoreCase))
            {
                return normalizedExpected;
            }

            return fullConfigured;
        }
        catch
        {
            // Fallback to install-root expected path.
        }

        return expectedPath;
    }

    private void StartPreviewLoopIfNeeded()
    {
        if (_previewLoopCts is not null)
        {
            return;
        }

        _previewLoopCts = new CancellationTokenSource();
        var token = _previewLoopCts.Token;
        _ = Task.Run(async () =>
        {
            var stopwatch = Stopwatch.StartNew();
            var nextTick = stopwatch.Elapsed;

            while (!token.IsCancellationRequested && _cameraService.IsRunning)
            {
                try
                {
                    var bytes = await CaptureFrameOffUiAsync(token);
                    if (bytes is { Length: > 0 })
                    {
                        QueuePreviewFrameForUi(bytes);
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    // Ignore per-frame errors and continue preview loop.
                }

                try
                {
                    nextTick += PreviewFrameInterval;
                    var remaining = nextTick - stopwatch.Elapsed;
                    if (remaining > TimeSpan.Zero)
                    {
                        await Task.Delay(remaining, token);
                    }
                    else
                    {
                        nextTick = stopwatch.Elapsed;
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }, token);
    }

    private void StopPreviewLoop()
    {
        if (_previewLoopCts is null)
        {
            return;
        }

        _previewLoopCts.Cancel();
        _previewLoopCts.Dispose();
        _previewLoopCts = null;

        lock (_previewFrameSync)
        {
            _pendingPreviewFrameBytes = null;
        }

        Interlocked.Exchange(ref _previewUiUpdateScheduled, 0);
    }

    private async Task<byte[]?> CaptureFrameOffUiAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await Task.Run(() => _cameraService.CaptureFrameAsync(cancellationToken), cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private void QueuePreviewFrameForUi(byte[] imageBytes)
    {
        lock (_previewFrameSync)
        {
            _pendingPreviewFrameBytes = imageBytes;
        }

        if (Interlocked.Exchange(ref _previewUiUpdateScheduled, 1) == 1)
        {
            return;
        }

        PostPreviewUpdateToUi();
    }

    private void PostPreviewUpdateToUi()
    {
        if (_uiContext is null)
        {
            FlushPendingPreviewFrame();
            return;
        }

        _uiContext.Post(_ => FlushPendingPreviewFrame(), null);
    }

    private void FlushPendingPreviewFrame()
    {
        byte[]? latestBytes;
        lock (_previewFrameSync)
        {
            latestBytes = _pendingPreviewFrameBytes;
            _pendingPreviewFrameBytes = null;
        }

        if (latestBytes is { Length: > 0 })
        {
            PreviewImageBytes = latestBytes;
        }

        Interlocked.Exchange(ref _previewUiUpdateScheduled, 0);

        var hasPendingFrame = false;
        lock (_previewFrameSync)
        {
            if (_pendingPreviewFrameBytes is { Length: > 0 })
            {
                hasPendingFrame = Interlocked.Exchange(ref _previewUiUpdateScheduled, 1) == 0;
            }
        }

        if (hasPendingFrame)
        {
            PostPreviewUpdateToUi();
        }
    }
}

