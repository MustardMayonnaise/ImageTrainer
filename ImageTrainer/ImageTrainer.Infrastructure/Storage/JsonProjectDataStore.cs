using System.Text.Json;
using System.Text.Json.Serialization;
using ImageTrainer.Models;
using ImageTrainer.Services.Interfaces;

namespace ImageTrainer.Infrastructure.Storage;

public sealed class JsonProjectDataStore : JsonStoreBase<ProjectDataRoot>, IProjectDataStore
{
    public JsonProjectDataStore(string? filePath = null)
        : base("ProjectData.json", filePath)
    {
    }

    protected override ProjectDataRoot CreateDefaultValue()
    {
        return new ProjectDataRoot
        {
            Slots = CreateDefaultSlots()
        };
    }

    protected override ProjectDataRoot Normalize(ProjectDataRoot value)
    {
        value.Slots ??= [];

        var normalizedSlots = Enumerable.Range(1, 4)
            .Select(slotNumber =>
                NormalizeSlot(
                    value.Slots.FirstOrDefault(slot => slot.SlotNumber == slotNumber)
                    ?? CreateDefaultSlot(slotNumber),
                    slotNumber))
            .ToList();

        value.Slots = normalizedSlots;
        value.SchemaVersion = string.IsNullOrWhiteSpace(value.SchemaVersion) ? "1.0" : value.SchemaVersion;
        value.CreatedUtc = value.CreatedUtc == default ? DateTimeOffset.UtcNow : value.CreatedUtc;

        return value;
    }

    protected override JsonSerializerOptions CreateSerializerOptions()
    {
        var options = base.CreateSerializerOptions();
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    private static List<SlotData> CreateDefaultSlots()
    {
        return Enumerable.Range(1, 4)
            .Select(CreateDefaultSlot)
            .ToList();
    }

    private static SlotData NormalizeSlot(SlotData slot, int slotNumber)
    {
        slot.SlotNumber = slotNumber;
        slot.SlotName = string.IsNullOrWhiteSpace(slot.SlotName) ? $"Slot{slotNumber}" : slot.SlotName.Trim();
        slot.CapturedImages ??= [];
        slot.Labels ??= [];
        return slot;
    }

    private static SlotData CreateDefaultSlot(int slotNumber)
    {
        return new SlotData
        {
            SlotNumber = slotNumber,
            SlotName = $"Slot{slotNumber}",
            Enabled = false,
            CaptureMode = CaptureMode.Single,
            CapturedImages = [],
            Labels = []
        };
    }
}
