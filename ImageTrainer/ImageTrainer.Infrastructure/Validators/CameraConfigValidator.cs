using ImageTrainer.Models;

namespace ImageTrainer.Validators;

public sealed class CameraConfigValidator
{
    public const int FixedSlotCount = 4;
    public const int DefaultTimeoutMs = 5000;

    public CameraValidationResult ValidateAndNormalize(CameraSettingsRoot? root)
    {
        var messages = new List<string>();
        var normalized = new List<CameraSlotConfig>(FixedSlotCount);

        var inputSlots = root?.CameraSlots ?? [];
        if (root?.CameraSlots is null)
        {
            messages.Add("CameraSlots is null. All 4 slots are initialized as defaults.");
        }

        var usedSlotNumbers = new HashSet<int>();
        foreach (var slot in inputSlots)
        {
            if (slot.SlotNumber is < 1 or > FixedSlotCount)
            {
                messages.Add($"SlotNumber={slot.SlotNumber} is out of range and ignored. (Allowed: 1~4)");
                continue;
            }

            if (!usedSlotNumbers.Add(slot.SlotNumber))
            {
                messages.Add($"SlotNumber={slot.SlotNumber} is duplicated. Later item is ignored.");
                continue;
            }

            normalized.Add(NormalizeSlot(slot, messages));
        }

        if (inputSlots.Count != FixedSlotCount)
        {
            messages.Add($"CameraSlots count={inputSlots.Count}. The app normalizes it to fixed 4 slots.");
        }

        for (var slotNumber = 1; slotNumber <= FixedSlotCount; slotNumber++)
        {
            if (normalized.All(x => x.SlotNumber != slotNumber))
            {
                normalized.Add(CreateDefaultSlot(slotNumber));
            }
        }

        normalized.Sort((a, b) => a.SlotNumber.CompareTo(b.SlotNumber));

        return new CameraValidationResult
        {
            Slots = normalized,
            Messages = messages
        };
    }

    private static CameraSlotConfig NormalizeSlot(CameraSlotConfig source, ICollection<string> messages)
    {
        var slot = source;
        var defaultName = $"Slot{slot.SlotNumber}";

        slot.SlotName = string.IsNullOrWhiteSpace(slot.SlotName) ? defaultName : slot.SlotName.Trim();
        slot.DisplayName = string.IsNullOrWhiteSpace(slot.DisplayName) ? slot.SlotName : slot.DisplayName.Trim();
        slot.Role = string.IsNullOrWhiteSpace(slot.Role) ? CameraSlotTextDefaults.DefaultRole : slot.Role.Trim();
        slot.TimeoutMs = slot.TimeoutMs <= 0 ? DefaultTimeoutMs : slot.TimeoutMs;
        slot.ReconnectPolicy ??= new ReconnectPolicyConfig();
        slot.Capture ??= new CameraCaptureConfig();
        slot.Ui ??= new CameraUiConfig();
        slot.Ui.PlaceholderText = string.IsNullOrWhiteSpace(slot.Ui.PlaceholderText)
            ? CameraSlotTextDefaults.DefaultPreviewPlaceholder
            : slot.Ui.PlaceholderText.Trim();

        if (CameraSlotTextDefaults.IsLegacyDisplayName(slot.DisplayName))
        {
            slot.DisplayName = slot.SlotName;
        }

        if (CameraSlotTextDefaults.IsLegacyRole(slot.Role))
        {
            slot.Role = CameraSlotTextDefaults.DefaultRole;
        }

        if (CameraSlotTextDefaults.IsLegacyPlaceholder(slot.Ui.PlaceholderText))
        {
            slot.Ui.PlaceholderText = CameraSlotTextDefaults.DefaultPreviewPlaceholder;
        }

        if (slot.TypeParseFailed)
        {
            var message = slot.ValidationError ?? $"Slot{slot.SlotNumber}: Invalid Type value.";
            messages.Add(message);
            slot.Enabled = false;
            slot.Type = CameraType.None;
            slot.ValidationError = message;
            return slot;
        }

        if (!slot.Enabled || slot.Type == CameraType.None)
        {
            slot.Enabled = false;
            slot.Type = CameraType.None;
            return slot;
        }

        var captureValid = slot.Capture.Width > 0 && slot.Capture.Height > 0 && slot.Capture.Fps > 0;
        if (!captureValid)
        {
            slot.ValidationError = $"Slot{slot.SlotNumber}: Capture Width/Height/Fps must be greater than 0.";
            messages.Add(slot.ValidationError);
            slot.Enabled = false;
            slot.Type = CameraType.None;
            return slot;
        }

        switch (slot.Type)
        {
            case CameraType.Uvc:
                if (slot.Connection is not UvcConnectionConfig uvc)
                {
                    slot.ValidationError = $"Slot{slot.SlotNumber}: UVC connection config is missing.";
                    messages.Add(slot.ValidationError);
                    slot.Enabled = false;
                    slot.Type = CameraType.None;
                    return slot;
                }

                if (!uvc.CameraIndex.HasValue)
                {
                    slot.ValidationError = $"Slot{slot.SlotNumber}: UVC CameraIndex is required.";
                    messages.Add(slot.ValidationError);
                    slot.Enabled = false;
                    slot.Type = CameraType.None;
                    return slot;
                }

                break;

            case CameraType.BaslerGigE:
                if (slot.Connection is not BaslerConnectionConfig basler)
                {
                    slot.ValidationError = $"Slot{slot.SlotNumber}: Basler connection config is missing.";
                    messages.Add(slot.ValidationError);
                    slot.Enabled = false;
                    slot.Type = CameraType.None;
                    return slot;
                }

                var hasIdentity =
                    !string.IsNullOrWhiteSpace(basler.SerialNumber) ||
                    !string.IsNullOrWhiteSpace(basler.DeviceUserId) ||
                    !string.IsNullOrWhiteSpace(basler.IpAddress);

                if (!hasIdentity)
                {
                    slot.ValidationError = $"Slot{slot.SlotNumber}: Basler requires one of SerialNumber/DeviceUserId/IpAddress.";
                    messages.Add(slot.ValidationError);
                    slot.Enabled = false;
                    slot.Type = CameraType.None;
                    return slot;
                }

                break;
        }

        return slot;
    }

    private static CameraSlotConfig CreateDefaultSlot(int slotNumber)
    {
        return new CameraSlotConfig
        {
            SlotNumber = slotNumber,
            SlotName = $"Slot{slotNumber}",
            DisplayName = $"Unconfigured Slot {slotNumber}",
            Role = CameraSlotTextDefaults.DefaultRole,
            Enabled = false,
            Type = CameraType.None,
            TimeoutMs = DefaultTimeoutMs,
            Capture = new CameraCaptureConfig(),
            ReconnectPolicy = new ReconnectPolicyConfig(),
            Ui = new CameraUiConfig(),
            Connection = null
        };
    }
}
