using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ImageTrainer.Models;
using ImageTrainer.Services.Interfaces;
using ImageTrainer.ViewModels.Services;
using Serilog;

namespace ImageTrainer.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly ICameraConfigService _cameraConfigService;
    private readonly ICameraServiceFactory _cameraServiceFactory;
    private readonly IProjectDataStore _projectDataStore;
    private readonly ITrainingSettingsStore _trainingSettingsStore;
    private readonly IOfflineAugmentationService _offlineAugmentationService;
    private readonly ITrainingApiClient _trainingApiClient;
    private readonly IValidationDialogService _validationDialogService;
    private readonly IUserInteractionService _dialogService;
    private readonly ITrainingDialogService _trainingDialogService;
    private readonly SemaphoreSlim _saveSemaphore = new(1, 1);
    private readonly object _saveDebounceLock = new();

    private bool _isLoading;
    private bool _pendingCameraSettingsReload;
    private CancellationTokenSource? _projectSaveDebounceCts;
    private ProjectDataRoot? _currentProjectData;

    public MainViewModel(
        ICameraConfigService cameraConfigService,
        ICameraServiceFactory cameraServiceFactory,
        IProjectDataStore projectDataStore,
        ITrainingSettingsStore trainingSettingsStore,
        IOfflineAugmentationService offlineAugmentationService,
        ITrainingApiClient trainingApiClient,
        IValidationDialogService validationDialogService,
        IUserInteractionService dialogService,
        ITrainingDialogService trainingDialogService)
    {
        _cameraConfigService = cameraConfigService;
        _cameraServiceFactory = cameraServiceFactory;
        _projectDataStore = projectDataStore;
        _trainingSettingsStore = trainingSettingsStore;
        _offlineAugmentationService = offlineAugmentationService;
        _trainingApiClient = trainingApiClient;
        _validationDialogService = validationDialogService;
        _dialogService = dialogService;
        _trainingDialogService = trainingDialogService;
        _cameraConfigService.SettingsChanged += OnCameraSettingsChanged;

        CameraSlots = [];
        ReloadSettingsCommand = new AsyncRelayCommand(LoadSettingsAsync, CanReload);
        OpenTrainingSettingsCommand = new AsyncRelayCommand(OpenTrainingSettingsAsync, CanOpenTrainingSettings);
        StartTrainingCommand = new AsyncRelayCommand(StartTrainingAsync, CanStartTraining);
        OpenValidationCommand = new AsyncRelayCommand(OpenValidationAsync, CanOpenValidation);
        KeyboardCaptureCommand = new AsyncRelayCommand<string?>(HandleKeyboardCaptureAsync, CanHandleKeyboardCapture);
    }

    public ObservableCollection<CameraSlotViewModel> CameraSlots { get; }

    [ObservableProperty]
    private string statusMessage = "Ready";

    [ObservableProperty]
    private bool isBusy;

    [ObservableProperty]
    private bool isTrainingRunning;

    [ObservableProperty]
    private bool isValidationDialogOpen;

    public IAsyncRelayCommand ReloadSettingsCommand { get; }

    public IAsyncRelayCommand OpenTrainingSettingsCommand { get; }

    public IAsyncRelayCommand StartTrainingCommand { get; }

    public IAsyncRelayCommand OpenValidationCommand { get; }

    public IAsyncRelayCommand<string?> KeyboardCaptureCommand { get; }

    public async Task InitializeAsync()
    {
        await LoadSettingsAsync();
    }

    public async Task FlushAsync()
    {
        CancelPendingProjectSave();
        await SaveProjectDataSafeAsync(force: true);
    }

    partial void OnIsBusyChanged(bool value)
    {
        foreach (var slot in CameraSlots)
        {
            slot.IsInteractionLocked = value || IsTrainingRunning || IsValidationDialogOpen;
        }

        ReloadSettingsCommand.NotifyCanExecuteChanged();
        OpenTrainingSettingsCommand.NotifyCanExecuteChanged();
        StartTrainingCommand.NotifyCanExecuteChanged();
        OpenValidationCommand.NotifyCanExecuteChanged();
        KeyboardCaptureCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsTrainingRunningChanged(bool value)
    {
        foreach (var slot in CameraSlots)
        {
            slot.IsInteractionLocked = value || IsValidationDialogOpen;
        }

        ReloadSettingsCommand.NotifyCanExecuteChanged();
        OpenTrainingSettingsCommand.NotifyCanExecuteChanged();
        StartTrainingCommand.NotifyCanExecuteChanged();
        OpenValidationCommand.NotifyCanExecuteChanged();
        KeyboardCaptureCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsValidationDialogOpenChanged(bool value)
    {
        foreach (var slot in CameraSlots)
        {
            slot.IsInteractionLocked = value || IsTrainingRunning;
        }

        ReloadSettingsCommand.NotifyCanExecuteChanged();
        OpenTrainingSettingsCommand.NotifyCanExecuteChanged();
        StartTrainingCommand.NotifyCanExecuteChanged();
        OpenValidationCommand.NotifyCanExecuteChanged();
        KeyboardCaptureCommand.NotifyCanExecuteChanged();
    }

    private bool CanReload() => !IsBusy && !IsTrainingRunning && !IsValidationDialogOpen;

    private bool CanOpenTrainingSettings() => !IsBusy && !IsTrainingRunning && !IsValidationDialogOpen;

    private bool CanStartTraining() => !IsBusy && !IsTrainingRunning && !IsValidationDialogOpen;

    private bool CanOpenValidation() => !IsBusy && !IsTrainingRunning && !IsValidationDialogOpen;

    private bool CanHandleKeyboardCapture(string? parameter)
    {
        return !IsBusy && !IsTrainingRunning && !IsValidationDialogOpen && int.TryParse(parameter, out _);
    }

    private async Task LoadSettingsAsync()
    {
        if (IsBusy || IsValidationDialogOpen)
        {
            return;
        }

        try
        {
            IsBusy = true;
            _isLoading = true;
            StatusMessage = "Loading camera settings...";
            Log.Information("Loading camera settings.");

            var configResult = await _cameraConfigService.LoadAsync();
            var projectData = await _projectDataStore.LoadAsync();
            _ = await _trainingSettingsStore.LoadAsync();
            _currentProjectData = projectData;

            var slotDataMap = projectData.Slots
                .Where(x => x.SlotNumber is >= 1 and <= 4)
                .GroupBy(x => x.SlotNumber)
                .ToDictionary(
                    group => group.Key,
                    group => group
                        .OrderByDescending(slot => slot.CapturedImages?.Count ?? 0)
                        .ThenByDescending(slot => slot.CapturedImages?
                            .Select(image => image.CapturedUtc)
                            .DefaultIfEmpty(DateTimeOffset.MinValue)
                            .Max() ?? DateTimeOffset.MinValue)
                        .First());
            var nextSlots = new List<CameraSlotViewModel>(4);
            var imageRoot = Path.Combine(AppContext.BaseDirectory, "Data", "Images");

            foreach (var slotConfig in configResult.Slots.OrderBy(x => x.SlotNumber))
            {
                var service = _cameraServiceFactory.Create(slotConfig);
                var storageDir = Path.Combine(imageRoot, $"Slot{slotConfig.SlotNumber}");
                var slotViewModel = new CameraSlotViewModel(slotConfig, service, _dialogService, storageDir);
                slotViewModel.DataChanged += OnSlotDataChanged;

                if (slotDataMap.TryGetValue(slotConfig.SlotNumber, out var slotData))
                {
                    slotViewModel.ApplyPersistedData(slotData);
                }

                nextSlots.Add(slotViewModel);
            }

            DisposeCurrentSlots();
            foreach (var slot in nextSlots)
            {
                CameraSlots.Add(slot);
            }

            await SaveProjectDataSafeAsync(force: true);
            StatusMessage = configResult.Messages.Count == 0
                ? "Camera slots loaded."
                : string.Join(" | ", configResult.Messages);
            Log.Information("Camera settings loaded. Message={Message}", StatusMessage);
        }
        catch (Exception ex)
        {
            StatusMessage = $"Load failed: {ex.Message}";
            Log.Error(ex, "Camera settings load failed.");
        }
        finally
        {
            _isLoading = false;
            IsBusy = false;
        }
    }

    private async Task OpenTrainingSettingsAsync()
    {
        if (IsBusy || IsTrainingRunning || IsValidationDialogOpen)
        {
            return;
        }

        try
        {
            IsBusy = true;
            await _trainingDialogService.ShowTrainingSettingsAsync();
            StatusMessage = "Training settings dialog closed.";
            Log.Information("Training settings dialog closed.");
        }
        catch (Exception ex)
        {
            StatusMessage = $"Training settings failed: {ex.Message}";
            Log.Error(ex, "Training settings dialog failed.");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task OpenValidationAsync()
    {
        if (IsBusy || IsTrainingRunning || IsValidationDialogOpen)
        {
            return;
        }

        try
        {
            IsBusy = true;
            IsValidationDialogOpen = true;
            StatusMessage = "Preparing validation dialog...";
            Log.Information("Validation dialog opening. Releasing all slot camera connections.");

            foreach (var slot in CameraSlots)
            {
                await slot.ReleaseCameraForExternalSessionAsync();
            }

            await SaveProjectDataSafeAsync(force: true);
            await _validationDialogService.ShowValidationAsync();
            StatusMessage = "Validation dialog closed.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Validation failed: {ex.Message}";
            Log.Error(ex, "Validation dialog flow failed.");
        }
        finally
        {
            IsValidationDialogOpen = false;
            IsBusy = false;
        }
    }

    private async Task StartTrainingAsync()
    {
        if (IsBusy || IsTrainingRunning || IsValidationDialogOpen)
        {
            return;
        }

        try
        {
            IsBusy = true;
            IsTrainingRunning = true;
            await SaveProjectDataAsync();
            StatusMessage = "학습 다이얼로그에서 진행 상황을 확인하세요.";
            Log.Information("Training start requested.");

            var health = await _trainingApiClient.GetHealthAsync();
            if (!string.Equals(health.Status, "ok", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"Training API is not ready. Status={health.Status}");
            }

            var settings = await _trainingSettingsStore.LoadAsync();
            var projectData = await _projectDataStore.LoadAsync();
            string? completionMessage = null;
            await _trainingDialogService.ShowTrainingRunAsync(async (reporter, cancellationToken) =>
            {
                completionMessage = await RunTrainingByModeAsync(settings, projectData, reporter, cancellationToken);
            });

            StatusMessage = string.IsNullOrWhiteSpace(completionMessage)
                ? "Training finished."
                : completionMessage;
            Log.Information("Training completed. Result={Result}", StatusMessage);
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Training canceled.";
            Log.Warning("Training canceled.");
        }
        catch (Exception ex)
        {
            StatusMessage = $"Training failed: {ex.Message}";
            Log.Error(ex, "Training failed.");
        }
        finally
        {
            IsTrainingRunning = false;
            IsBusy = false;
        }
    }

    private TrainingJobCreateRequest BuildTrainingRequest(TrainingSettingsRoot settings, ProjectDataRoot projectData)
    {
        return BuildTrainingRequest(settings, projectData, null, null, out _);
    }

    private TrainingJobCreateRequest BuildTrainingRequest(
        TrainingSettingsRoot settings,
        ProjectDataRoot projectData,
        IReadOnlyCollection<int>? targetSlots,
        string? jobNameSuffix,
        out PreparedDatasetInfo preparedDataset)
    {
        preparedDataset = PrepareTrainingDataset(projectData, targetSlots, settings.Augmentation);

        var normalizedModelName = NormalizeModelName(settings.Model.ModelName);
        var totalRatio = settings.DatasetSplit.TrainRatio + settings.DatasetSplit.ValidationRatio + settings.DatasetSplit.TestRatio;
        if (Math.Abs(totalRatio - 1.0) > 0.01)
        {
            settings.DatasetSplit = new DatasetSplitSettings();
        }

        return new TrainingJobCreateRequest
        {
            JobName = string.IsNullOrWhiteSpace(jobNameSuffix)
                ? $"image_trainer_{DateTime.Now:yyyyMMdd_HHmmss}"
                : $"image_trainer_{jobNameSuffix}_{DateTime.Now:yyyyMMdd_HHmmss}",
            Dataset = new TrainingDatasetRequest
            {
                RootPath = preparedDataset.RootPath,
                TrainRatio = settings.DatasetSplit.TrainRatio,
                ValRatio = settings.DatasetSplit.ValidationRatio,
                TestRatio = settings.DatasetSplit.TestRatio,
                Shuffle = settings.HyperParameters.Shuffle,
                Seed = 42
            },
            Augmentation = BuildOfflineHandledAugmentationRequest(),
            Model = new TrainingModelRequest
            {
                Name = normalizedModelName,
                Pretrained = settings.Model.UsePretrainedWeights,
                NumClasses = preparedDataset.ClassCount
            },
            HyperParameters = new TrainingHyperParametersRequest
            {
                Epochs = Math.Max(1, settings.HyperParameters.Epochs),
                BatchSize = Math.Max(1, settings.HyperParameters.BatchSize),
                LearningRate = settings.HyperParameters.LearningRate > 0 ? settings.HyperParameters.LearningRate : 0.001,
                Optimizer = string.IsNullOrWhiteSpace(settings.HyperParameters.Optimizer)
                    ? "adam"
                    : settings.HyperParameters.Optimizer.ToLowerInvariant(),
                WeightDecay = settings.HyperParameters.WeightDecay,
                Scheduler = "step"
            },
            EarlyStopping = new TrainingEarlyStoppingRequest
            {
                Enabled = settings.EarlyStopping.Enabled,
                Patience = Math.Max(1, settings.EarlyStopping.Patience),
                Monitor = NormalizeMonitor(settings.EarlyStopping.MonitorMetric)
            },
            Checkpoint = new TrainingCheckpointRequest
            {
                SaveEveryEpoch = settings.Checkpoints.SaveEveryEpoch,
                SaveBestOnly = settings.Checkpoints.KeepBestOnly
            }
        };
    }

    private static TrainingAugmentationRequest BuildOfflineHandledAugmentationRequest()
    {
        return new TrainingAugmentationRequest
        {
            Enabled = false,
            Rotate = new TrainingRotateRequest
            {
                Enabled = false,
                Min = -1,
                Max = 1
            },
            FlipHorizontal = false,
            FlipVertical = false,
            Brightness = new TrainingRangeRequest { Enabled = false, Min = 1.0, Max = 1.0 },
            Contrast = new TrainingRangeRequest { Enabled = false, Min = 1.0, Max = 1.0 },
            Blur = new TrainingBlurRequest
            {
                Enabled = false,
                KernelSize = 3
            },
            Noise = new TrainingNoiseRequest
            {
                Enabled = false,
                Std = 0.0
            }
        };
    }

    private static string NormalizeOptionName(string name)
    {
        return new string(name.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
    }

    private async Task PollTrainingUntilDoneAsync(
        string jobId,
        ITrainingRunReporter reporter,
        CancellationToken cancellationToken,
        string? runLabel = null)
    {
        var lastMetricEpoch = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var state = await _trainingApiClient.GetJobStateAsync(jobId, cancellationToken);
            var epochText = state.CurrentEpoch.HasValue && state.TotalEpochs.HasValue
                ? $" ({state.CurrentEpoch}/{state.TotalEpochs})"
                : string.Empty;

            var stateText = string.IsNullOrWhiteSpace(runLabel)
                ? $"Training {state.Status}{epochText}"
                : $"{runLabel}: {state.Status}{epochText}";
            reporter.ReportStatus(stateText, state.CurrentEpoch, state.TotalEpochs);

            try
            {
                var metrics = await _trainingApiClient.GetMetricsAsync(jobId, cancellationToken);
                reporter.ReportMetrics(metrics.Metrics);
                if (metrics.Metrics.Count > 0)
                {
                    var latestEpoch = metrics.Metrics.Max(x => x.Epoch);
                    if (latestEpoch > lastMetricEpoch)
                    {
                        lastMetricEpoch = latestEpoch;
                        Log.Information("Training metric updated. JobId={JobId} Epoch={Epoch}", jobId, latestEpoch);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Failed to fetch training metrics. JobId={JobId}", jobId);
            }

            if (IsTerminalStatus(state.Status))
            {
                if (string.Equals(state.Status, "failed", StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(state.Message ?? "Training failed.");
                }
                return;
            }

            await Task.Delay(1000, cancellationToken);
        }
    }

    private async Task RequestCancelAsync(string jobId)
    {
        try
        {
            var cancel = await _trainingApiClient.CancelJobAsync(jobId);
            StatusMessage = $"Training cancel requested: {cancel.Status}";
            Log.Warning("Training cancel requested. JobId={JobId} Status={Status}", jobId, cancel.Status);
        }
        catch (Exception ex)
        {
            StatusMessage = "Training cancel requested locally.";
            Log.Warning(ex, "Training cancel request failed remotely. JobId={JobId}", jobId);
        }
    }

    private static bool IsTerminalStatus(string status)
    {
        return status.Equals("completed", StringComparison.OrdinalIgnoreCase)
               || status.Equals("failed", StringComparison.OrdinalIgnoreCase)
               || status.Equals("cancelled", StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeModelName(string modelName)
    {
        var normalized = (modelName ?? string.Empty)
            .Trim()
            .ToLowerInvariant()
            .Replace(" ", string.Empty);

        return normalized switch
        {
            "resnet18" => "resnet18",
            "resnet34" => "resnet34",
            "resnet50" => "resnet34",
            "mobilenetv3" => "mobilenet_v3_small",
            "mobilenetv3small" => "mobilenet_v3_small",
            "mobilenet_v3_small" => "mobilenet_v3_small",
            "efficientnetb0" => "efficientnet_b0",
            "efficientnet_b0" => "efficientnet_b0",
            _ => "resnet18"
        };
    }

    private async Task<string> RunTrainingByModeAsync(
        TrainingSettingsRoot settings,
        ProjectDataRoot projectData,
        ITrainingRunReporter reporter,
        CancellationToken cancellationToken)
    {
        var effectiveSlots = ResolveEffectiveTrainingSlots(settings);
        if (effectiveSlots.Count == 0)
        {
            throw new InvalidOperationException("No target slots to train. Please adjust excluded slots in Training Settings.");
        }

        if (settings.TrainingMode == TrainingExecutionMode.PerSlot)
        {
            return await RunPerSlotTrainingAsync(settings, projectData, reporter, effectiveSlots, cancellationToken);
        }

        var request = BuildTrainingRequest(
            settings,
            projectData,
            targetSlots: effectiveSlots,
            jobNameSuffix: "unified",
            out var datasetInfo);

        var summary = await ExecuteTrainingJobAsync(request, "통합 학습", datasetInfo, reporter, cancellationToken);
        return $"통합 학습 완료: {summary}";
    }

    private async Task<string> RunPerSlotTrainingAsync(
        TrainingSettingsRoot settings,
        ProjectDataRoot projectData,
        ITrainingRunReporter reporter,
        IReadOnlyCollection<int> targetSlots,
        CancellationToken cancellationToken)
    {
        var reports = new List<string>();
        var successCount = 0;
        var failureCount = 0;
        var skippedCount = 0;

        foreach (var slotNumber in targetSlots.OrderBy(x => x))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var slotLabel = $"슬롯 {slotNumber}";
            try
            {
                var request = BuildTrainingRequest(
                    settings,
                    projectData,
                    targetSlots: [slotNumber],
                    jobNameSuffix: $"slot{slotNumber}",
                    out var datasetInfo);

                var summary = await ExecuteTrainingJobAsync(request, slotLabel, datasetInfo, reporter, cancellationToken);
                reports.Add($"{slotLabel}: {summary}");
                successCount++;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (InvalidOperationException ex) when (IsSkippableTrainingException(ex))
            {
                reports.Add($"{slotLabel}: 스킵 ({ex.Message})");
                skippedCount++;
            }
            catch (Exception ex)
            {
                reports.Add($"{slotLabel}: 실패 ({ex.Message})");
                failureCount++;
            }
        }

        if (successCount == 0)
        {
            if (failureCount > 0)
            {
                var reason = reports.Count == 0
                    ? "학습 가능한 슬롯이 없습니다."
                    : string.Join(" | ", reports);
                throw new InvalidOperationException($"슬롯별 학습 실행 불가. {reason}");
            }

            var noTargetHeadline = $"슬롯별 학습 완료: 학습 대상 없음 (스킵 {skippedCount})";
            return reports.Count == 0
                ? noTargetHeadline
                : $"{noTargetHeadline} | {string.Join(" | ", reports)}";
        }

        var headline = $"슬롯별 학습 완료: 성공 {successCount}, 실패 {failureCount}, 스킵 {skippedCount}";
        if (reports.Count == 0)
        {
            return headline;
        }

        return $"{headline} | {string.Join(" | ", reports)}";
    }

    private static IReadOnlyCollection<int> ResolveEffectiveTrainingSlots(TrainingSettingsRoot settings)
    {
        var excluded = (settings.ExcludedSlots ?? [])
            .Where(slot => slot is >= 1 and <= 4)
            .Distinct()
            .ToHashSet();

        return Enumerable.Range(1, 4)
            .Where(slot => !excluded.Contains(slot))
            .ToArray();
    }

    private async Task<string> ExecuteTrainingJobAsync(
        TrainingJobCreateRequest request,
        string runLabel,
        PreparedDatasetInfo datasetInfo,
        ITrainingRunReporter reporter,
        CancellationToken cancellationToken)
    {
        reporter.ReportStatus($"{runLabel}: 작업 생성 중...");
        var createResponse = await _trainingApiClient.CreateJobAsync(request, cancellationToken);
        var jobId = createResponse.JobId;
        if (string.IsNullOrWhiteSpace(jobId))
        {
            throw new InvalidOperationException($"{runLabel}: Training API did not return a job id.");
        }

        Log.Information("Training job created. RunLabel={RunLabel} JobId={JobId}", runLabel, jobId);
        reporter.ReportRequest(jobId, request);
        reporter.ReportStatus($"{runLabel}: 대기 중 ({jobId})");
        try
        {
            await PollTrainingUntilDoneAsync(jobId, reporter, cancellationToken, runLabel);
        }
        catch (OperationCanceledException)
        {
            await RequestCancelAsync(jobId);
            throw;
        }

        var result = await _trainingApiClient.GetResultAsync(jobId, cancellationToken);
        var checkpoints = await _trainingApiClient.GetCheckpointsAsync(jobId, cancellationToken);
        reporter.ReportStatus($"{runLabel}: 완료");
        Log.Information("Training job finished. RunLabel={RunLabel} JobId={JobId} Status={Status}", runLabel, jobId, result.Status);
        return $"status={result.Status}, best_epoch={result.BestEpoch?.ToString() ?? "-"}, ckpt={checkpoints.Checkpoints.Count}, class={datasetInfo.ClassCount}, image={datasetInfo.ImageCount}";
    }

    private PreparedDatasetInfo PrepareTrainingDataset(
        ProjectDataRoot projectData,
        IReadOnlyCollection<int>? targetSlots,
        AugmentationSettings augmentationSettings)
    {
        var sourceRoot = Path.Combine(AppContext.BaseDirectory, "Data", "Images");
        var stagingRoot = Path.Combine(AppContext.BaseDirectory, "Data", "TrainingInput");
        var runRoot = Path.Combine(stagingRoot, DateTime.Now.ToString("yyyyMMdd_HHmmss_fff"));

        Directory.CreateDirectory(runRoot);
        Log.Information(
            "Preparing training dataset. RunRoot={RunRoot} TargetSlots={TargetSlots} AugEnabled={AugEnabled}",
            runRoot,
            targetSlots is null ? "All" : string.Join(",", targetSlots),
            augmentationSettings.Enabled);

        var classCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var copiedCount = 0;
        var normalizedTargetSlots = targetSlots is null
            ? null
            : targetSlots
                .Where(slot => slot is >= 1 and <= 4)
                .Distinct()
                .ToHashSet();

        foreach (var slot in projectData.Slots.OrderBy(x => x.SlotNumber))
        {
            if (normalizedTargetSlots is not null && !normalizedTargetSlots.Contains(slot.SlotNumber))
            {
                continue;
            }

            foreach (var image in slot.CapturedImages
                         .Where(x => !x.IsDeleted)
                         .OrderBy(x => x.SequenceNumber))
            {
                if (!TryResolveTrainingLabel(image.Label, out var labelFolderName))
                {
                    continue;
                }

                if (!TryResolveTrainingImagePath(image, slot.SlotNumber, sourceRoot, out var sourcePath))
                {
                    continue;
                }

                var labelDirectory = Path.Combine(runRoot, labelFolderName);
                Directory.CreateDirectory(labelDirectory);

                var destinationPath = BuildUniqueDestinationPath(
                    labelDirectory,
                    slot.SlotNumber,
                    image.SequenceNumber,
                    image.FileName,
                    copiedCount);

                File.Copy(sourcePath, destinationPath, overwrite: false);
                copiedCount++;

                classCounts[labelFolderName] = classCounts.TryGetValue(labelFolderName, out var count)
                    ? count + 1
                    : 1;

                if (!augmentationSettings.Enabled)
                {
                    continue;
                }

                try
                {
                    var extension = Path.GetExtension(destinationPath);
                    var stem = Path.GetFileNameWithoutExtension(destinationPath);
                    var augmented = _offlineAugmentationService.CreateAugmentedImages(
                        destinationPath,
                        labelDirectory,
                        stem,
                        extension,
                        augmentationSettings);

                    if (augmented.Count > 0)
                    {
                        copiedCount += augmented.Count;
                        classCounts[labelFolderName] += augmented.Count;
                        Log.Debug(
                            "Offline augmentation generated. Slot={Slot} Label={Label} Count={Count}",
                            slot.SlotNumber,
                            labelFolderName,
                            augmented.Count);
                    }
                }
                catch (Exception ex)
                {
                    // Ignore per-image augmentation errors and keep base dataset creation resilient.
                    Log.Warning(ex, "Offline augmentation failed for image. Slot={Slot} Source={SourcePath}", slot.SlotNumber, sourcePath);
                }
            }
        }

        var validClassCount = classCounts.Count(x => x.Value > 0);
        if (copiedCount == 0 || validClassCount == 0)
        {
            throw new InvalidOperationException("라벨된 이미지가 없어 학습할 수 없습니다.");
        }

        if (validClassCount < 2)
        {
            throw new InvalidOperationException("최소 2개 이상의 라벨 클래스가 필요합니다.");
        }

        Log.Information("Prepared training dataset. RunRoot={RunRoot} ClassCount={ClassCount} ImageCount={ImageCount}", runRoot, validClassCount, copiedCount);

        return new PreparedDatasetInfo(runRoot, validClassCount, copiedCount);
    }

    private static bool IsSkippableTrainingException(InvalidOperationException exception)
    {
        if (string.IsNullOrWhiteSpace(exception.Message))
        {
            return false;
        }

        return exception.Message.Contains("라벨된 이미지가 없어 학습할 수 없습니다.", StringComparison.Ordinal)
               || exception.Message.Contains("최소 2개 이상의 라벨 클래스가 필요합니다.", StringComparison.Ordinal);
    }

    private static bool TryResolveTrainingLabel(string? label, out string folderName)
    {
        folderName = string.Empty;
        if (string.IsNullOrWhiteSpace(label))
        {
            return false;
        }

        var normalized = label.Trim();
        if (normalized.Equals("Unlabeled", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        folderName = SanitizePathSegment(normalized);
        return !string.IsNullOrWhiteSpace(folderName);
    }

    private static bool TryResolveTrainingImagePath(
        CapturedImageRecord image,
        int slotNumber,
        string sourceRoot,
        out string sourcePath)
    {
        sourcePath = string.Empty;

        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(image.FilePath))
        {
            candidates.Add(image.FilePath);
        }

        if (!string.IsNullOrWhiteSpace(image.ThumbnailPath))
        {
            candidates.Add(image.ThumbnailPath);
        }

        if (!string.IsNullOrWhiteSpace(image.FileName))
        {
            candidates.Add(Path.Combine(sourceRoot, $"Slot{slotNumber}", image.FileName));
        }

        foreach (var candidate in candidates.Where(x => !string.IsNullOrWhiteSpace(x)))
        {
            try
            {
                var fullPath = Path.GetFullPath(candidate);
                if (File.Exists(fullPath))
                {
                    sourcePath = fullPath;
                    return true;
                }
            }
            catch
            {
                // Ignore invalid path candidate.
            }
        }

        return false;
    }

    private static string BuildUniqueDestinationPath(
        string classDirectory,
        int slotNumber,
        int sequenceNumber,
        string? originalFileName,
        int indexSeed)
    {
        var originalName = string.IsNullOrWhiteSpace(originalFileName)
            ? "image.png"
            : originalFileName.Trim();
        var extension = Path.GetExtension(originalName);
        if (string.IsNullOrWhiteSpace(extension))
        {
            extension = ".png";
        }

        var baseName = Path.GetFileNameWithoutExtension(originalName);
        baseName = SanitizePathSegment(baseName);
        if (string.IsNullOrWhiteSpace(baseName))
        {
            baseName = "image";
        }

        var candidateIndex = indexSeed;
        while (true)
        {
            var fileName = $"{slotNumber:D2}_{sequenceNumber:D6}_{candidateIndex:D6}_{baseName}{extension}";
            var destination = Path.Combine(classDirectory, fileName);
            if (!File.Exists(destination))
            {
                return destination;
            }

            candidateIndex++;
        }
    }

    private static string SanitizePathSegment(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sanitized = new string(value.Where(ch => Array.IndexOf(invalid, ch) < 0).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(sanitized) ? string.Empty : sanitized;
    }

    private sealed record PreparedDatasetInfo(string RootPath, int ClassCount, int ImageCount);

    private static string NormalizeMonitor(string monitorMetric)
    {
        return monitorMetric.Trim().ToLowerInvariant() switch
        {
            "validationloss" => "val_loss",
            "valloss" => "val_loss",
            "val_loss" => "val_loss",
            "accuracy" => "accuracy",
            _ => "val_loss"
        };
    }

    private async Task HandleKeyboardCaptureAsync(string? slotParameter)
    {
        if (!int.TryParse(slotParameter, out var slotNumber))
        {
            return;
        }

        foreach (var slot in CameraSlots)
        {
            await slot.TryCaptureByKeyboardAsync(slotNumber);
        }
    }

    private void OnCameraSettingsChanged(object? sender, EventArgs e)
    {
        _pendingCameraSettingsReload = true;
        _ = ReloadFromSettingsChangeAsync();
    }

    private async Task ReloadFromSettingsChangeAsync()
    {
        if (IsTrainingRunning)
        {
            return;
        }

        if (IsBusy)
        {
            return;
        }

        while (_pendingCameraSettingsReload && !IsTrainingRunning && !IsBusy)
        {
            _pendingCameraSettingsReload = false;
            await LoadSettingsAsync();
        }
    }

    private void OnSlotDataChanged(object? sender, EventArgs e)
    {
        if (_isLoading)
        {
            return;
        }

        ScheduleProjectSave();
    }

    private void DisposeCurrentSlots()
    {
        foreach (var slot in CameraSlots)
        {
            slot.DataChanged -= OnSlotDataChanged;
            slot.Dispose();
        }

        CameraSlots.Clear();
    }

    private async Task SaveProjectDataSafeAsync(bool force = false)
    {
        try
        {
            await SaveProjectDataAsync(force);
        }
        catch (Exception ex)
        {
            StatusMessage = $"Project data save failed: {ex.Message}";
        }
    }

    private async Task SaveProjectDataAsync(bool force = false)
    {
        if (_isLoading && !force)
        {
            return;
        }

        await _saveSemaphore.WaitAsync();
        try
        {
            var now = DateTimeOffset.UtcNow;
            var baseRoot = _currentProjectData ?? new ProjectDataRoot
            {
                CreatedUtc = now,
                SchemaVersion = "1.0"
            };

            var root = new ProjectDataRoot
            {
                SchemaVersion = string.IsNullOrWhiteSpace(baseRoot.SchemaVersion) ? "1.0" : baseRoot.SchemaVersion,
                ProjectName = baseRoot.ProjectName ?? string.Empty,
                CreatedUtc = baseRoot.CreatedUtc == default ? now : baseRoot.CreatedUtc,
                UpdatedUtc = now
            };

            root.Slots = CameraSlots
                .Select(x => x.ExportSlotData())
                .OrderBy(x => x.SlotNumber)
                .ToList();

            await _projectDataStore.SaveAsync(root);
            _currentProjectData = root;
        }
        finally
        {
            _saveSemaphore.Release();
        }
    }

    private void ScheduleProjectSave()
    {
        lock (_saveDebounceLock)
        {
            _projectSaveDebounceCts?.Cancel();
            _projectSaveDebounceCts?.Dispose();

            _projectSaveDebounceCts = new CancellationTokenSource();
            var token = _projectSaveDebounceCts.Token;
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(250, token);
                    await SaveProjectDataSafeAsync();
                }
                catch (OperationCanceledException)
                {
                }
            }, token);
        }
    }

    private void CancelPendingProjectSave()
    {
        lock (_saveDebounceLock)
        {
            _projectSaveDebounceCts?.Cancel();
            _projectSaveDebounceCts?.Dispose();
            _projectSaveDebounceCts = null;
        }
    }

}


