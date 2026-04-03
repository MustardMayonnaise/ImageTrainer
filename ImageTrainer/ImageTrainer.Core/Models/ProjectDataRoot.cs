namespace ImageTrainer.Models;

public sealed class ProjectDataRoot
{
    public string SchemaVersion { get; set; } = "1.0";

    public string ProjectName { get; set; } = string.Empty;

    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedUtc { get; set; } = DateTimeOffset.UtcNow;

    public List<SlotData> Slots { get; set; } = [];
}
