namespace ImageTrainer.Models;

public static class CameraSlotTextDefaults
{
    public const string DefaultRole = "General";
    public const string DefaultPreviewPlaceholder = "미리보기 대기 중";

    public static bool IsLegacyRole(string? role)
    {
        return role switch
        {
            "Top Camera" => true,
            "Side Camera" => true,
            "Barcode Camera" => true,
            "Reserve Camera" => true,
            _ => false
        };
    }

    public static bool IsLegacyDisplayName(string? displayName)
    {
        return displayName switch
        {
            "Top Inspection Camera" => true,
            "Side Basler Camera" => true,
            "Disabled Slot" => true,
            _ => false
        };
    }

    public static bool IsLegacyPlaceholder(string? placeholder)
    {
        return placeholder switch
        {
            "Preview is not running" => true,
            "TopCameraPreview" => true,
            "SideBaslerPreview" => true,
            "NotInUse" => true,
            "UnconfiguredSlot" => true,
            "Top camera preview" => true,
            "Side Basler preview" => true,
            "Not in use" => true,
            "Unconfigured slot" => true,
            _ => false
        };
    }
}