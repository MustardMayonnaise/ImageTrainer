namespace ImageTrainer.Models;

public sealed class SlotData
{
    public int SlotNumber { get; set; }

    public string SlotName { get; set; } = string.Empty;

    public bool Enabled { get; set; }

    public CaptureMode CaptureMode { get; set; } = CaptureMode.Single;

    public List<CapturedImageRecord> CapturedImages { get; set; } = [];

    public List<string> Labels { get; set; } = [];
}
