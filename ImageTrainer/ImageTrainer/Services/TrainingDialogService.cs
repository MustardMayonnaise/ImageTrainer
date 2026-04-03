using System.Text.Json;
using System.Windows;
using ImageTrainer.Dialogs;
using ImageTrainer.Models;
using ImageTrainer.Services.Interfaces;
using ImageTrainer.ViewModels.Services;
using Serilog;

namespace ImageTrainer.Services;

public sealed class TrainingDialogService : ITrainingDialogService
{
    private readonly ITrainingSettingsStore _trainingSettingsStore;

    public TrainingDialogService(ITrainingSettingsStore trainingSettingsStore)
    {
        _trainingSettingsStore = trainingSettingsStore;
    }

    public async Task<bool> ShowTrainingSettingsAsync(CancellationToken cancellationToken = default)
    {
        var settings = await _trainingSettingsStore.LoadAsync(cancellationToken);
        var dialog = new TrainingSettingsWindow(settings);
        var owner = WindowOwnerResolver.Resolve();
        if (owner is not null)
        {
            dialog.Owner = owner;
        }

        var result = dialog.ShowDialog() == true;
        if (result)
        {
            await _trainingSettingsStore.SaveAsync(dialog.Settings, cancellationToken);
            Log.Information("Training settings saved. Mode={Mode}", dialog.Settings.TrainingMode);
        }
        else
        {
            Log.Information("Training settings dialog cancelled by user.");
        }

        return result;
    }

    public async Task ShowTrainingRunAsync(
        Func<ITrainingRunReporter, CancellationToken, Task> runAction,
        CancellationToken cancellationToken = default)
    {
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var dialog = new TrainingRunWindow();
        var owner = WindowOwnerResolver.Resolve();
        if (owner is not null)
        {
            dialog.Owner = owner;
        }

        dialog.CancelRequested += (_, _) => linkedCts.Cancel();
        var reporter = new DialogTrainingRunReporter(dialog);

        var runTask = Task.Run(() => runAction(reporter, linkedCts.Token), linkedCts.Token);
        dialog.Closing += (_, _) =>
        {
            if (!runTask.IsCompleted)
            {
                linkedCts.Cancel();
            }
        };

        _ = runTask.ContinueWith(task =>
            dialog.Dispatcher.Invoke(() =>
            {
                if (task.IsCanceled)
                {
                    dialog.MarkRunCompleted(false, "Training canceled.");
                    return;
                }

                if (task.IsFaulted)
                {
                    var message = task.Exception?.GetBaseException().Message ?? "Training failed.";
                    dialog.MarkRunCompleted(false, $"Training failed: {message}");
                    return;
                }

                dialog.MarkRunCompleted(true, "Training completed. Review the results and close this window.");
            }),
            TaskScheduler.Default);

        dialog.ShowDialog();
        await runTask;
    }

    private sealed class DialogTrainingRunReporter : ITrainingRunReporter
    {
        private readonly TrainingRunWindow _dialog;

        public DialogTrainingRunReporter(TrainingRunWindow dialog)
        {
            _dialog = dialog;
        }

        public void ReportStatus(string message, int? currentEpoch = null, int? totalEpoch = null)
        {
            _dialog.Dispatcher.Invoke(() => _dialog.SetStatus(message, currentEpoch, totalEpoch));
        }

        public void ReportRequest(string jobId, TrainingJobCreateRequest request)
        {
            _dialog.Dispatcher.Invoke(() => _dialog.SetJobRequest(jobId, request));
            Log.Information("Training request accepted. JobId={JobId} Payload={Payload}",
                jobId,
                JsonSerializer.Serialize(request));
        }

        public void ReportMetrics(IReadOnlyList<TrainingMetricItem> metrics)
        {
            _dialog.Dispatcher.Invoke(() => _dialog.SetMetrics(metrics));
        }
    }
}
