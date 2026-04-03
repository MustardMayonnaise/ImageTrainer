using System.Text.Json;
using System.Text.Json.Serialization;
using ImageTrainer.Models;

namespace ImageTrainer.Configuration;

public sealed class CameraSlotConfigJsonConverter : JsonConverter<CameraSlotConfig>
{
    public override CameraSlotConfig Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        var root = document.RootElement;

        var model = new CameraSlotConfig
        {
            SlotNumber = ReadInt32(root, "SlotNumber", 0),
            SlotName = ReadString(root, "SlotName", string.Empty),
            Enabled = ReadBoolean(root, "Enabled", false),
            Role = ReadString(root, "Role", string.Empty),
            DisplayName = ReadString(root, "DisplayName", string.Empty),
            TimeoutMs = ReadInt32(root, "TimeoutMs", 5000),
            ReconnectPolicy = ReadObject(root, "ReconnectPolicy", new ReconnectPolicyConfig(), options),
            Capture = ReadObject(root, "Capture", new CameraCaptureConfig(), options),
            Ui = ReadObject(root, "Ui", new CameraUiConfig(), options)
        };

        if (root.TryGetProperty("Type", out var typeElement))
        {
            var rawType = typeElement.GetString();
            model.RawTypeValue = rawType;
            if (!Enum.TryParse(rawType, true, out CameraType parsedType))
            {
                model.Type = CameraType.None;
                model.TypeParseFailed = true;
                model.ValidationError = $"Invalid CameraType value: '{rawType}'";
            }
            else
            {
                model.Type = parsedType;
            }
        }

        if (root.TryGetProperty("Connection", out var connectionElement))
        {
            model.Connection = model.Type switch
            {
                CameraType.Uvc => connectionElement.Deserialize<UvcConnectionConfig>(options),
                CameraType.BaslerGigE => connectionElement.Deserialize<BaslerConnectionConfig>(options),
                _ => null
            };
        }

        return model;
    }

    public override void Write(Utf8JsonWriter writer, CameraSlotConfig value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteNumber("SlotNumber", value.SlotNumber);
        writer.WriteString("SlotName", value.SlotName);
        writer.WriteBoolean("Enabled", value.Enabled);
        writer.WriteString("Type", value.Type.ToString());
        writer.WriteString("Role", value.Role);
        writer.WriteString("DisplayName", value.DisplayName);
        writer.WriteNumber("TimeoutMs", value.TimeoutMs);

        writer.WritePropertyName("ReconnectPolicy");
        JsonSerializer.Serialize(writer, value.ReconnectPolicy, options);

        writer.WritePropertyName("Capture");
        JsonSerializer.Serialize(writer, value.Capture, options);

        writer.WritePropertyName("Ui");
        JsonSerializer.Serialize(writer, value.Ui, options);

        writer.WritePropertyName("Connection");
        switch (value.Connection)
        {
            case UvcConnectionConfig uvc:
                JsonSerializer.Serialize(writer, uvc, options);
                break;
            case BaslerConnectionConfig basler:
                JsonSerializer.Serialize(writer, basler, options);
                break;
            default:
                writer.WriteNullValue();
                break;
        }

        writer.WriteEndObject();
    }

    private static int ReadInt32(JsonElement root, string name, int defaultValue)
    {
        if (!root.TryGetProperty(name, out var value))
        {
            return defaultValue;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetInt32(out var v) => v,
            JsonValueKind.String when int.TryParse(value.GetString(), out var v) => v,
            _ => defaultValue
        };
    }

    private static bool ReadBoolean(JsonElement root, string name, bool defaultValue)
    {
        if (!root.TryGetProperty(name, out var value))
        {
            return defaultValue;
        }

        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String when bool.TryParse(value.GetString(), out var v) => v,
            _ => defaultValue
        };
    }

    private static string ReadString(JsonElement root, string name, string defaultValue)
    {
        if (!root.TryGetProperty(name, out var value))
        {
            return defaultValue;
        }

        return value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? defaultValue
            : defaultValue;
    }

    private static T ReadObject<T>(JsonElement root, string name, T defaultValue, JsonSerializerOptions options)
    {
        if (!root.TryGetProperty(name, out var value))
        {
            return defaultValue;
        }

        return value.Deserialize<T>(options) ?? defaultValue;
    }
}
