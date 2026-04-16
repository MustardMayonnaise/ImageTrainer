using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ImageTrainer.Models;
using ImageTrainer.Services.Interfaces;
using Serilog;

namespace ImageTrainer.ViewModels;

public sealed partial class ValidationViewModel : ObservableObject, IAsyncDisposable
{
    private const int PreviewTargetFps = 30;
    private static readonly TimeSpan PreviewFrameInterval = TimeSpan.FromMilliseconds(1000.0 / PreviewTargetFps);
    private readonly ICameraConfigService _cameraConfigService;
    private readonly ICameraServiceFactory _cameraServiceFactory;
    private readonly IValidationApiClient _validationApiClient;
    private readonly SemaphoreSlim _frameCaptureLock = new(1, 1);
    private readonly SynchronizationContext? _uiContext;
    private readonly List<InferenceBestCaseItem> _allBestCases = [];

    private ICameraService? _cameraService;
    private int _cameraServiceSlotNumber;
    private CancellationTokenSource? _previewLoopCts;
    private readonly object _previewFrameSync = new();
    private byte[]? _pendingPreviewFrameBytes;
    private int _previewUiUpdateScheduled;

    public ValidationViewModel(
        ICameraConfigService cameraConfigService,
        ICameraServiceFactory cameraServiceFactory,
        IValidationApiClient validationApiClient)
    {
        _cameraConfigService = cameraConfigService;
        _cameraServiceFactory = cameraServiceFactory;
        _validationApiClient = validationApiClient;
        _uiContext = SynchronizationContext.Current;

        AvailableSlots = [];
        BestCases = [];
        ValidationScores = [];

        RefreshBestCasesCommand = new AsyncRelayCommand(
            () => RefreshBestCasesAsync(CancellationToken.None),
            CanRefreshBestCases);
        ConnectCameraCommand = new AsyncRelayCommand(ConnectCameraAsync, CanConnectCamera);
        DisconnectCameraCommand = new AsyncRelayCommand(DisconnectCameraAsync, CanDisconnectCamera);
        CaptureImageCommand = new AsyncRelayCommand(CaptureImageAsync, CanCaptureImage);
        TestCommand = new AsyncRelayCommand(TestAsync, CanTest);
    }

    public ObservableCollection<ValidationSlotOption> AvailableSlots { get; }

    public ObservableCollection<BestCaseOption> BestCases { get; }

    public ObservableCollection<ValidationScoreItem> ValidationScores { get; }

    public IAsyncRelayCommand RefreshBestCasesCommand { get; }

    public IAsyncRelayCommand ConnectCameraCommand { get; }

    public IAsyncRelayCommand DisconnectCameraCommand { get; }

    public IAsyncRelayCommand CaptureImageCommand { get; }

    public IAsyncRelayCommand TestCommand { get; }

    [ObservableProperty]
    private ValidationSlotOption? selectedSlot;

    [ObservableProperty]
    private BestCaseOption? selectedBestCase;

    [ObservableProperty]
    private string? bestCaseDateFilter;

    [ObservableProperty]
    private int topK = 3;

    [ObservableProperty]
    private string statusMessage = "Validation ready.";

    [ObservableProperty]
    private string connectionStatus = "Disconnected";

    [ObservableProperty]
    private string? currentImagePath;

    [ObservableProperty]
    private string? previewImagePath;

    [ObservableProperty]
    private byte[]? previewImageBytes;

    [ObservableProperty]
    private string predictedLabel = "-";

    [ObservableProperty]
    private string confidenceText = "-";

    [ObservableProperty]
    private string rawResponseText = string.Empty;

    [ObservableProperty]
    private bool isBusy;

    [ObservableProperty]
    private bool isCameraConnected;

    [ObservableProperty]
    private bool isCameraRunning;

    public bool HasPreviewImage => PreviewImageBytes is { Length: > 0 };

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await LoadSlotsAsync(cancellationToken);
        await RefreshBestCasesAsync(cancellationToken);
    }

    public async Task LoadImageFromPathAsync(string imagePath)
    {
        if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath))
        {
            return;
        }

        CurrentImagePath = Path.GetFullPath(imagePath);
        PreviewImagePath = CurrentImagePath;
        try
        {
            PreviewImageBytes = await File.ReadAllBytesAsync(CurrentImagePath);
        }
        catch
        {
            PreviewImageBytes = null;
        }

        StatusMessage = $"Image loaded: {Path.GetFileName(CurrentImagePath)}";
    }

    public async ValueTask DisposeAsync()
    {
        StopPreviewLoop();
        await ReleaseCameraServiceAsync();
        _frameCaptureLock.Dispose();
    }

    partial void OnSelectedSlotChanged(ValidationSlotOption? value)
    {
        _ = SwitchCameraServiceAsync(value);
        ApplyBestCaseFilter();
        NotifyCameraCommandStates();
    }

    partial void OnSelectedBestCaseChanged(BestCaseOption? value)
    {
        TestCommand.NotifyCanExecuteChanged();
    }

    partial void OnBestCaseDateFilterChanged(string? value)
    {
        RefreshBestCasesCommand.NotifyCanExecuteChanged();
    }

    partial void OnTopKChanged(int value)
    {
        if (value is < 1 or > 20)
        {
            TopK = Math.Clamp(value, 1, 20);
            return;
        }

        TestCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsBusyChanged(bool value)
    {
        RefreshBestCasesCommand.NotifyCanExecuteChanged();
        NotifyCameraCommandStates();
        TestCommand.NotifyCanExecuteChanged();
    }

    partial void OnCurrentImagePathChanged(string? value)
    {
        TestCommand.NotifyCanExecuteChanged();
    }

    partial void OnPreviewImageBytesChanged(byte[]? value)
    {
        OnPropertyChanged(nameof(HasPreviewImage));
    }

    private bool CanRefreshBestCases()
    {
        if (IsBusy)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(BestCaseDateFilter))
        {
            return true;
        }

        return DateTime.TryParseExact(
            BestCaseDateFilter.Trim(),
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out _);
    }

    private bool CanConnectCamera() => !IsBusy && SelectedSlot is not null && !IsCameraConnected;

    private bool CanDisconnectCamera() => !IsBusy && IsCameraConnected;

    private bool CanCaptureImage() => !IsBusy && IsCameraRunning;

    private bool CanTest()
    {
        return !IsBusy &&
               SelectedBestCase is not null &&
               !string.IsNullOrWhiteSpace(CurrentImagePath) &&
               File.Exists(CurrentImagePath) &&
               TopK is >= 1 and <= 20;
    }

    private async Task LoadSlotsAsync(CancellationToken cancellationToken)
    {
        var config = await _cameraConfigService.LoadAsync(cancellationToken);
        AvailableSlots.Clear();

        foreach (var slot in config.Slots
                     .Where(slot => slot.Enabled && slot.Type != CameraType.None)
                     .OrderBy(slot => slot.SlotNumber))
        {
            AvailableSlots.Add(new ValidationSlotOption(slot));
        }

        SelectedSlot = AvailableSlots.FirstOrDefault();
    }

    private async Task RefreshBestCasesAsync()
    {
        await RefreshBestCasesAsync(CancellationToken.None);
    }

    private async Task RefreshBestCasesAsync(CancellationToken cancellationToken)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            string? normalizedDate = null;
            if (!string.IsNullOrWhiteSpace(BestCaseDateFilter))
            {
                if (!DateTime.TryParseExact(
                        BestCaseDateFilter.Trim(),
                        "yyyy-MM-dd",
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.None,
                        out var parsedDate))
                {
                    StatusMessage = "Date filter must be YYYY-MM-DD.";
                    return;
                }

                normalizedDate = parsedDate.ToString("yyyy-MM-dd");
                if (!string.Equals(BestCaseDateFilter, normalizedDate, StringComparison.Ordinal))
                {
                    BestCaseDateFilter = normalizedDate;
                }
            }

            var bestCases = await _validationApiClient.GetBestCasesAsync(normalizedDate, cancellationToken);
            _allBestCases.Clear();
            _allBestCases.AddRange(bestCases);

            ApplyBestCaseFilter();
            StatusMessage = BestCases.Count == 0
                ? "No best-cases found for the selected date."
                : $"Loaded {BestCases.Count} models for slot {SelectedSlot?.SlotNumber.ToString() ?? "ALL"} (including unified models).";
            Log.Information(
                "Validation best-cases loaded. FilteredCount={FilteredCount} TotalCount={TotalCount} Date={Date} Slot={Slot}",
                BestCases.Count,
                _allBestCases.Count,
                normalizedDate ?? "ALL",
                SelectedSlot?.SlotNumber);
        }
        catch (Exception ex)
        {
            StatusMessage = $"Best-case load failed: {ex.Message}";
            Log.Error(ex, "Best-case load failed.");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ConnectCameraAsync()
    {
        if (SelectedSlot is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await EnsureCameraServiceAsync(SelectedSlot);
            if (_cameraService is null)
            {
                throw new InvalidOperationException("Camera service is unavailable.");
            }

            await _cameraService.ConnectAsync();
            await _cameraService.StartAsync();
            UpdateCameraState();
            StatusMessage = $"Camera connected: Slot {SelectedSlot.SlotNumber}";
            Log.Information("Validation camera connected. Slot={Slot}", SelectedSlot.SlotNumber);
        }
        catch (Exception ex)
        {
            StatusMessage = $"Camera connect failed: {ex.Message}";
            Log.Error(ex, "Validation camera connect failed. Slot={Slot}", SelectedSlot.SlotNumber);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task DisconnectCameraAsync()
    {
        IsBusy = true;
        try
        {
            StopPreviewLoop();
            await ReleaseCameraServiceAsync();
            StatusMessage = "Camera disconnected.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Camera disconnect failed: {ex.Message}";
            Log.Error(ex, "Validation camera disconnect failed.");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task CaptureImageAsync()
    {
        if (_cameraService is null || !_cameraService.IsRunning)
        {
            StatusMessage = "Camera is not running.";
            return;
        }

        IsBusy = true;
        try
        {
            var bytes = await CaptureFrameSafeAsync();
            if (bytes is null || bytes.Length == 0)
            {
                StatusMessage = "Capture returned empty frame.";
                return;
            }

            var saveDir = Path.Combine(AppContext.BaseDirectory, "Data", "Validation", "Captured");
            Directory.CreateDirectory(saveDir);
            var fileName = $"validation_slot{SelectedSlot?.SlotNumber ?? 0}_{DateTime.Now:yyyyMMdd_HHmmss_fff}.png";
            var path = Path.Combine(saveDir, fileName);
            await File.WriteAllBytesAsync(path, bytes);

            CurrentImagePath = path;
            PreviewImagePath = path;
            QueuePreviewFrameForUi(bytes);
            StatusMessage = $"Captured image: {fileName}";
            Log.Information("Validation image captured. Path={Path}", path);
        }
        catch (Exception ex)
        {
            StatusMessage = $"Capture failed: {ex.Message}";
            Log.Error(ex, "Validation capture failed.");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task TestAsync()
    {
        if (SelectedBestCase is null)
        {
            StatusMessage = "Select a best-case model first.";
            return;
        }

        if (string.IsNullOrWhiteSpace(CurrentImagePath) || !File.Exists(CurrentImagePath))
        {
            StatusMessage = "Select or capture an image first.";
            return;
        }

        IsBusy = true;
        try
        {
            var request = new InferencePredictRequest
            {
                BestModelPath = SelectedBestCase.BestModelPath,
                ImagePath = CurrentImagePath,
                TopK = TopK
            };

            var response = await _validationApiClient.PredictAsync(request);
            RawResponseText = response.RawJson;
            PredictedLabel = string.IsNullOrWhiteSpace(response.PredictedLabel) ? "-" : response.PredictedLabel;
            ConfidenceText = $"{response.Confidence * 100.0:0.00}%";
            ApplyScores(response.TopPredictions);

            StatusMessage = "Inference test completed.";
            Log.Information(
                "Inference test completed. Job={JobId} Label={Label} Confidence={Confidence}",
                SelectedBestCase.JobId,
                PredictedLabel,
                ConfidenceText);
        }
        catch (Exception ex)
        {
            StatusMessage = $"Inference test failed: {ex.Message}";
            Log.Error(ex, "Inference test failed.");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ApplyScores(IReadOnlyList<InferenceTopPrediction> predictions)
    {
        ValidationScores.Clear();

        foreach (var item in predictions.OrderByDescending(x => x.Confidence))
        {
            ValidationScores.Add(new ValidationScoreItem(item.Label, item.Confidence));
        }
    }

    private async Task SwitchCameraServiceAsync(ValidationSlotOption? targetSlot)
    {
        try
        {
            if (targetSlot is null)
            {
                StopPreviewLoop();
                await ReleaseCameraServiceAsync();
                return;
            }

            if (_cameraService is not null && _cameraServiceSlotNumber == targetSlot.SlotNumber)
            {
                return;
            }

            await ReleaseCameraServiceAsync();
            await EnsureCameraServiceAsync(targetSlot);
            UpdateCameraState();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Camera switch failed: {ex.Message}";
            Log.Error(ex, "Validation camera switch failed.");
        }
    }

    private async Task EnsureCameraServiceAsync(ValidationSlotOption slotOption)
    {
        if (_cameraService is not null && _cameraServiceSlotNumber == slotOption.SlotNumber)
        {
            return;
        }

        _cameraService = _cameraServiceFactory.Create(slotOption.Config);
        _cameraService.StateChanged += OnCameraServiceStateChanged;
        _cameraServiceSlotNumber = slotOption.SlotNumber;
        await Task.CompletedTask;
    }

    private async Task ReleaseCameraServiceAsync()
    {
        StopPreviewLoop();

        if (_cameraService is null)
        {
            UpdateCameraState();
            return;
        }

        _cameraService.StateChanged -= OnCameraServiceStateChanged;
        try
        {
            if (_cameraService.IsRunning)
            {
                await _cameraService.StopAsync();
            }

            if (_cameraService.IsConnected)
            {
                await _cameraService.DisconnectAsync();
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Validation camera release encountered an error.");
        }

        _cameraService = null;
        _cameraServiceSlotNumber = 0;
        UpdateCameraState();
    }

    private void OnCameraServiceStateChanged(object? sender, EventArgs e)
    {
        UpdateCameraState();
    }

    private void UpdateCameraState()
    {
        IsCameraConnected = _cameraService?.IsConnected == true;
        IsCameraRunning = _cameraService?.IsRunning == true;
        ConnectionStatus = _cameraService is null
            ? "Disconnected"
            : IsCameraRunning
                ? "Running"
                : IsCameraConnected
                    ? "Connected"
                    : "Disconnected";

        if (IsCameraRunning)
        {
            StartPreviewLoopIfNeeded();
        }
        else
        {
            StopPreviewLoop();
        }

        NotifyCameraCommandStates();
    }

    private void NotifyCameraCommandStates()
    {
        ConnectCameraCommand.NotifyCanExecuteChanged();
        DisconnectCameraCommand.NotifyCanExecuteChanged();
        CaptureImageCommand.NotifyCanExecuteChanged();
    }

    private void ApplyBestCaseFilter()
    {
        var filtered = FilterBestCasesBySlot(_allBestCases, SelectedSlot?.SlotNumber);

        BestCases.Clear();
        foreach (var item in filtered)
        {
            BestCases.Add(new BestCaseOption(item, BuildScopeText(item)));
        }

        if (SelectedBestCase is null || !BestCases.Contains(SelectedBestCase))
        {
            SelectedBestCase = BestCases.FirstOrDefault();
        }

        TestCommand.NotifyCanExecuteChanged();
    }

    private static IEnumerable<InferenceBestCaseItem> FilterBestCasesBySlot(
        IEnumerable<InferenceBestCaseItem> source,
        int? slotNumber)
    {
        if (slotNumber is null or < 1 or > 4)
        {
            return source;
        }

        return source.Where(item =>
        {
            if (IsUnifiedModel(item))
            {
                return true;
            }

            if (IsSlotSpecificModel(item, slotNumber.Value))
            {
                return true;
            }

            return !HasAnySlotSpecificTag(item);
        });
    }

    private static bool IsUnifiedModel(InferenceBestCaseItem item)
    {
        var identity = BuildIdentity(item);
        return identity.Contains("unified", StringComparison.OrdinalIgnoreCase)
               || identity.Contains("integrated", StringComparison.OrdinalIgnoreCase)
               || identity.Contains("allslot", StringComparison.OrdinalIgnoreCase)
               || identity.Contains("all_slots", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsSlotSpecificModel(InferenceBestCaseItem item, int slotNumber)
    {
        var identity = BuildIdentity(item);
        return Regex.IsMatch(identity, $@"\bslot[_\-\s]*0*{slotNumber}\b", RegexOptions.IgnoreCase);
    }

    private static bool HasAnySlotSpecificTag(InferenceBestCaseItem item)
    {
        var identity = BuildIdentity(item);
        return Regex.IsMatch(identity, @"\bslot[_\-\s]*0*[1-4]\b", RegexOptions.IgnoreCase);
    }

    private static string BuildScopeText(InferenceBestCaseItem item)
    {
        if (IsUnifiedModel(item))
        {
            return "Unified";
        }

        for (var slot = 1; slot <= 4; slot++)
        {
            if (IsSlotSpecificModel(item, slot))
            {
                return $"Slot{slot}";
            }
        }

        return "Common";
    }

    private static string BuildIdentity(InferenceBestCaseItem item)
    {
        return $"{item.JobId} {item.BestModelPath} {item.SummaryPath}";
    }

    private async Task<byte[]?> CaptureFrameSafeAsync(CancellationToken cancellationToken = default)
    {
        if (_cameraService is null)
        {
            return null;
        }

        await _frameCaptureLock.WaitAsync(cancellationToken);
        try
        {
            return await Task.Run(() => _cameraService.CaptureFrameAsync(cancellationToken), cancellationToken);
        }
        finally
        {
            _frameCaptureLock.Release();
        }
    }

    private void StartPreviewLoopIfNeeded()
    {
        if (_previewLoopCts is not null || _cameraService is null || !_cameraService.IsRunning)
        {
            return;
        }

        _previewLoopCts = new CancellationTokenSource();
        var token = _previewLoopCts.Token;

        _ = Task.Run(async () =>
        {
            var stopwatch = Stopwatch.StartNew();
            var nextTick = stopwatch.Elapsed;

            while (!token.IsCancellationRequested && _cameraService?.IsRunning == true)
            {
                try
                {
                    var bytes = await CaptureFrameSafeAsync(token);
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
                    // Ignore per-frame errors and keep preview alive.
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

public sealed class ValidationSlotOption
{
    public ValidationSlotOption(CameraSlotConfig config)
    {
        Config = config;
    }

    public CameraSlotConfig Config { get; }

    public int SlotNumber => Config.SlotNumber;

    public string DisplayName => string.IsNullOrWhiteSpace(Config.DisplayName) ? Config.SlotName : Config.DisplayName;

    public CameraType CameraType => Config.Type;

    public override string ToString()
    {
        return $"Slot {SlotNumber} - {DisplayName} ({CameraType})";
    }
}

public sealed class BestCaseOption
{
    public BestCaseOption(InferenceBestCaseItem source, string scopeText)
    {
        Source = source;
        ScopeText = scopeText;
    }

    public InferenceBestCaseItem Source { get; }

    public string ScopeText { get; }

    public string JobId => Source.JobId;

    public string DateText => string.IsNullOrWhiteSpace(Source.Date) ? "-" : Source.Date!;

    public int? BestEpoch => Source.BestEpoch;

    public string BestModelPath => Source.BestModelPath;

    public override string ToString()
    {
        return $"[{ScopeText}] {DateText} | {JobId} | epoch {BestEpoch?.ToString() ?? "-"}";
    }
}

public sealed class ValidationScoreItem
{
    public ValidationScoreItem(string label, double score)
    {
        Label = label;
        Score = Math.Clamp(score, 0.0, 1.0);
    }

    public string Label { get; }

    public double Score { get; }

    public double ScorePercent => Score * 100.0;

    public string ScoreText => $"{ScorePercent:0.00}%";
}
