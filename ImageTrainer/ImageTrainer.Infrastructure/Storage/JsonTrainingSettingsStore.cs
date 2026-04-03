using ImageTrainer.Models;
using ImageTrainer.Services.Interfaces;
using System.Text.Json;
using System.Text.Json.Serialization;
namespace ImageTrainer.Infrastructure.Storage;

public sealed class JsonTrainingSettingsStore : JsonStoreBase<TrainingSettingsRoot>, ITrainingSettingsStore
{
    public JsonTrainingSettingsStore(string? filePath = null)
        : base("TrainingSettings.json", filePath)
    {
    }

    protected override TrainingSettingsRoot CreateDefaultValue()
    {
        return new TrainingSettingsRoot
        {
            TrainingMode = TrainingExecutionMode.Unified,
            ExcludedSlots = [],
            Augmentation = new AugmentationSettings
            {
                Enabled = true,
                Options = CreateDefaultAugmentationOptions()
            },
            HyperParameters = new HyperParameterSettings(),
            Model = new ModelSelectionSettings(),
            DatasetSplit = new DatasetSplitSettings(),
            EarlyStopping = new EarlyStoppingSettings(),
            Checkpoints = new CheckpointSettings()
        };
    }

    protected override TrainingSettingsRoot Normalize(TrainingSettingsRoot value)
    {
        value.SchemaVersion = string.IsNullOrWhiteSpace(value.SchemaVersion) ? "1.0" : value.SchemaVersion;
        value.TrainingMode = Enum.IsDefined(typeof(TrainingExecutionMode), value.TrainingMode)
            ? value.TrainingMode
            : TrainingExecutionMode.Unified;
        value.ExcludedSlots ??= [];
        value.ExcludedSlots = value.ExcludedSlots
            .Where(slot => slot is >= 1 and <= 4)
            .Distinct()
            .OrderBy(slot => slot)
            .ToList();
        value.Augmentation ??= new AugmentationSettings();
        value.Augmentation.Options ??= [];
        var defaultOptions = CreateDefaultAugmentationOptions();
        if (value.Augmentation.Options.Count == 0)
        {
            value.Augmentation.Options = defaultOptions;
        }
        else
        {
            var nextOrder = 1;
            foreach (var option in value.Augmentation.Options)
            {
                option.Name = string.IsNullOrWhiteSpace(option.Name) ? $"Augment{nextOrder}" : option.Name.Trim();
                option.Category = string.IsNullOrWhiteSpace(option.Category) ? "Custom" : option.Category.Trim();
                option.Order = option.Order <= 0 ? nextOrder : option.Order;
                option.Probability = Math.Clamp(option.Probability, 0.0, 1.0);
                option.Strength = Math.Clamp(option.Strength, 0.0, 1.0);
                nextOrder++;
            }

            var existingKeys = value.Augmentation.Options
                .Select(x => NormalizeOptionName(x.Name))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var defaultOption in defaultOptions)
            {
                if (existingKeys.Contains(NormalizeOptionName(defaultOption.Name)))
                {
                    continue;
                }

                defaultOption.Order = nextOrder++;
                value.Augmentation.Options.Add(defaultOption);
            }

            value.Augmentation.Options = value.Augmentation.Options
                .OrderBy(x => x.Order)
                .ToList();
        }

        value.HyperParameters ??= new HyperParameterSettings();
        value.Model ??= new ModelSelectionSettings();
        value.DatasetSplit ??= new DatasetSplitSettings();
        value.EarlyStopping ??= new EarlyStoppingSettings();
        value.Checkpoints ??= new CheckpointSettings();
        value.Model.ModelName = string.IsNullOrWhiteSpace(value.Model.ModelName)
            ? "ResNet18"
            : value.Model.ModelName.Trim();
        value.HyperParameters.Optimizer = string.IsNullOrWhiteSpace(value.HyperParameters.Optimizer)
            ? "Adam"
            : value.HyperParameters.Optimizer.Trim();

        if (!IsValidSplit(value.DatasetSplit))
        {
            value.DatasetSplit = new DatasetSplitSettings();
        }

        if (value.HyperParameters.BatchSize <= 0)
        {
            value.HyperParameters.BatchSize = 16;
        }

        if (value.HyperParameters.LearningRate <= 0)
        {
            value.HyperParameters.LearningRate = 0.001;
        }

        if (value.HyperParameters.Epochs <= 0)
        {
            value.HyperParameters.Epochs = 100;
        }

        if (value.Model.InputWidth <= 0)
        {
            value.Model.InputWidth = 224;
        }

        if (value.Model.InputHeight <= 0)
        {
            value.Model.InputHeight = 224;
        }

        if (string.IsNullOrWhiteSpace(value.Checkpoints.OutputDirectory))
        {
            value.Checkpoints.OutputDirectory = "Checkpoints";
        }

        return value;
    }
    protected override JsonSerializerOptions CreateSerializerOptions()
    {
        var options = base.CreateSerializerOptions();
        options.Converters.Add(new LenientTrainingExecutionModeConverter());
        return options;
    }

    private static List<AugmentationOption> CreateDefaultAugmentationOptions()
    {
        return
        [
            new AugmentationOption { Name = "Rotation", Enabled = true, Probability = 0.7, Strength = 0.45, Order = 1, Category = "Geometric" },
            new AugmentationOption { Name = "FlipHorizontal", Enabled = true, Probability = 0.5, Strength = 1.0, Order = 2, Category = "Geometric" },
            new AugmentationOption { Name = "FlipVertical", Enabled = false, Probability = 0.2, Strength = 1.0, Order = 3, Category = "Geometric" },
            new AugmentationOption { Name = "TranslateX", Enabled = false, Probability = 0.35, Strength = 0.25, Order = 4, Category = "Geometric" },
            new AugmentationOption { Name = "TranslateY", Enabled = false, Probability = 0.35, Strength = 0.25, Order = 5, Category = "Geometric" },
            new AugmentationOption { Name = "Scale", Enabled = false, Probability = 0.4, Strength = 0.3, Order = 6, Category = "Geometric" },
            new AugmentationOption { Name = "Brightness", Enabled = true, Probability = 0.5, Strength = 0.25, Order = 7, Category = "Photometric" },
            new AugmentationOption { Name = "Contrast", Enabled = true, Probability = 0.45, Strength = 0.25, Order = 8, Category = "Photometric" },
            new AugmentationOption { Name = "Gamma", Enabled = false, Probability = 0.35, Strength = 0.2, Order = 9, Category = "Photometric" },
            new AugmentationOption { Name = "HueShift", Enabled = false, Probability = 0.25, Strength = 0.15, Order = 10, Category = "Photometric" },
            new AugmentationOption { Name = "Saturation", Enabled = false, Probability = 0.35, Strength = 0.2, Order = 11, Category = "Photometric" },
            new AugmentationOption { Name = "Blur", Enabled = true, Probability = 0.2, Strength = 0.35, Order = 12, Category = "Filter" },
            new AugmentationOption { Name = "Sharpen", Enabled = false, Probability = 0.25, Strength = 0.3, Order = 13, Category = "Filter" },
            new AugmentationOption { Name = "Noise", Enabled = true, Probability = 0.2, Strength = 0.2, Order = 14, Category = "Filter" },
            new AugmentationOption { Name = "CLAHE", Enabled = false, Probability = 0.25, Strength = 0.2, Order = 15, Category = "Filter" },
            new AugmentationOption { Name = "Cutout", Enabled = false, Probability = 0.2, Strength = 0.2, Order = 16, Category = "Regularization" }
        ];
    }

    private static string NormalizeOptionName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }

        return new string(name.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
    }

    private static bool IsValidSplit(DatasetSplitSettings split)
    {
        var hasPositiveValues = split.TrainRatio > 0 && split.ValidationRatio > 0 && split.TestRatio > 0;
        if (!hasPositiveValues)
        {
            return false;
        }

        var total = split.TrainRatio + split.ValidationRatio + split.TestRatio;
        return Math.Abs(total - 1.0) < 0.01;
    }

    private sealed class LenientTrainingExecutionModeConverter : JsonConverter<TrainingExecutionMode>
    {
        public override TrainingExecutionMode Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.String)
            {
                var raw = reader.GetString();
                if (Enum.TryParse<TrainingExecutionMode>(raw, true, out var parsed) &&
                    Enum.IsDefined(typeof(TrainingExecutionMode), parsed))
                {
                    return parsed;
                }

                return TrainingExecutionMode.Unified;
            }

            if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var rawValue))
            {
                var parsed = (TrainingExecutionMode)rawValue;
                return Enum.IsDefined(typeof(TrainingExecutionMode), parsed)
                    ? parsed
                    : TrainingExecutionMode.Unified;
            }

            return TrainingExecutionMode.Unified;
        }

        public override void Write(Utf8JsonWriter writer, TrainingExecutionMode value, JsonSerializerOptions options)
        {
            var normalized = Enum.IsDefined(typeof(TrainingExecutionMode), value)
                ? value
                : TrainingExecutionMode.Unified;
            writer.WriteStringValue(normalized.ToString());
        }
    }
}
