namespace ImageTrainer.Models;

public enum ShotTriggerContext
{
    Unknown = 0,
    CaptureButton = 1,
    IntervalTimer = 2,
    KeyboardShortcut = 3,
    ExternalApi = 4,
    Import = 5
}
