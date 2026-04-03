using CommunityToolkit.Mvvm.ComponentModel;
using ImageTrainer.Models;

namespace ImageTrainer.ViewModels;

public sealed partial class ThumbnailItemViewModel : ObservableObject
{
    public ThumbnailItemViewModel(
        string id,
        string fileName,
        string filePath,
        string label,
        DateTime createdAtUtc,
        CaptureMode captureMode = CaptureMode.Single,
        ShotTriggerContext triggerContext = ShotTriggerContext.Unknown,
        int sequenceNumber = 0)
    {
        Id = id;
        FileName = fileName;
        FilePath = filePath;
        this.label = label;
        CreatedAtUtc = createdAtUtc;
        CaptureMode = captureMode;
        TriggerContext = triggerContext;
        SequenceNumber = sequenceNumber;
    }

    public string Id { get; }

    public string FileName { get; }

    public string FilePath { get; }

    public DateTime CreatedAtUtc { get; }

    public CaptureMode CaptureMode { get; }

    public ShotTriggerContext TriggerContext { get; }

    public int SequenceNumber { get; }

    [ObservableProperty]
    private string label;

    [ObservableProperty]
    private bool isSelected;
}
