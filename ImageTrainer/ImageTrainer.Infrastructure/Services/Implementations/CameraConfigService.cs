using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using ImageTrainer.Configuration;
using ImageTrainer.Models;
using ImageTrainer.Services.Interfaces;
using ImageTrainer.Validators;

namespace ImageTrainer.Services.Implementations;

public sealed class CameraConfigService : ICameraConfigService
{
    private enum LoadRootStatus
    {
        Loaded,
        MissingFileFallback,
        LockedFileFallback
    }

    private readonly CameraConfigValidator _validator;
    private readonly JsonSerializerOptions _serializerOptions;
    private readonly string _settingsPath;

    private static readonly TimeSpan[] SaveRetryDelays =
    [
        TimeSpan.FromMilliseconds(50),
        TimeSpan.FromMilliseconds(100),
        TimeSpan.FromMilliseconds(200)
    ];

    public event EventHandler? SettingsChanged;

    public CameraConfigService(CameraConfigValidator validator)
    {
        _validator = validator;
        _serializerOptions = CreateSerializerOptions();
        _settingsPath = ResolveSettingsPath();
    }

    public async Task<CameraSettingsLoadResult> LoadAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var (root, messages, _) = await LoadRootAsync(cancellationToken);
            var validation = _validator.ValidateAndNormalize(root);
            return new CameraSettingsLoadResult
            {
                Slots = validation.Slots,
                Messages = messages.Concat(validation.Messages).ToList()
            };
        }
        catch (JsonException ex)
        {
            var fallback = _validator.ValidateAndNormalize(null);
            return new CameraSettingsLoadResult
            {
                Slots = fallback.Slots,
                Messages = new[]
                {
                    $"CameraSettings.json parse failed: {ex.Message}",
                    "Fallback defaults (4 disabled slots) are used."
                }
            };
        }
        catch (Exception ex)
        {
            var fallback = _validator.ValidateAndNormalize(null);
            return new CameraSettingsLoadResult
            {
                Slots = fallback.Slots,
                Messages = new[]
                {
                    $"Camera settings load failed: {ex.Message}",
                    "Fallback defaults (4 disabled slots) are used."
                }
            };
        }
    }

    public async Task<CameraSettingsLoadResult> SaveSlotAsync(CameraSlotConfig slotConfig, CancellationToken cancellationToken = default)
    {
        if (slotConfig.SlotNumber is < 1 or > CameraConfigValidator.FixedSlotCount)
        {
            return await LoadAsync(cancellationToken);
        }

        try
        {
            var (currentRoot, loadMessages, loadStatus) = await LoadRootAsync(cancellationToken);
            if (loadStatus == LoadRootStatus.LockedFileFallback)
            {
                var fallback = _validator.ValidateAndNormalize(currentRoot);
                return new CameraSettingsLoadResult
                {
                    Slots = fallback.Slots,
                    Messages = loadMessages.Concat(new[]
                    {
                        $"Slot {slotConfig.SlotNumber} save failed: camera settings file is locked."
                    }).ToList()
                };
            }

            var current = _validator.ValidateAndNormalize(currentRoot);
            var normalizedCurrent = _validator.ValidateAndNormalize(new CameraSettingsRoot
            {
                CameraSlots = current.Slots.ToList()
            });

            var normalizedIncoming = _validator.ValidateAndNormalize(new CameraSettingsRoot
            {
                CameraSlots = [CloneSlot(slotConfig)]
            });

            var replacement = normalizedIncoming.Slots.FirstOrDefault(x => x.SlotNumber == slotConfig.SlotNumber)
                ?? CreateDefaultSlot(slotConfig.SlotNumber);

            var slotMap = normalizedCurrent.Slots.ToDictionary(x => x.SlotNumber, x => x);
            slotMap[replacement.SlotNumber] = replacement;

            var updatedRoot = new CameraSettingsRoot
            {
                CameraSlots = Enumerable.Range(1, CameraConfigValidator.FixedSlotCount)
                    .Select(slotNumber => slotMap.TryGetValue(slotNumber, out var slot) ? slot : CreateDefaultSlot(slotNumber))
                    .ToList()
            };

            var validation = _validator.ValidateAndNormalize(updatedRoot);
            await SaveRootAsync(new CameraSettingsRoot { CameraSlots = validation.Slots.ToList() }, cancellationToken);

            SettingsChanged?.Invoke(this, EventArgs.Empty);

            return new CameraSettingsLoadResult
            {
                Slots = validation.Slots,
                Messages = loadMessages
                    .Concat(current.Messages)
                    .Concat(normalizedIncoming.Messages)
                    .Concat(validation.Messages)
                    .Concat(new[] { $"Slot {slotConfig.SlotNumber} saved." })
                    .ToList()
            };
        }
        catch (JsonException ex)
        {
            var fallback = _validator.ValidateAndNormalize(null);
            return new CameraSettingsLoadResult
            {
                Slots = fallback.Slots,
                Messages = new[]
                {
                    $"Slot {slotConfig.SlotNumber} save failed: CameraSettings.json parse failed: {ex.Message}",
                    "Please fix the camera settings JSON and try again."
                }
            };
        }
        catch (Exception ex)
        {
            var fallback = await LoadAsync(cancellationToken);
            return new CameraSettingsLoadResult
            {
                Slots = fallback.Slots,
                Messages = fallback.Messages.Concat(new[]
                {
                    $"Slot {slotConfig.SlotNumber} save failed: {ex.Message}"
                }).ToList()
            };
        }
    }

    private static JsonSerializerOptions CreateSerializerOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        };

        options.Converters.Add(new CameraSlotConfigJsonConverter());
        options.Converters.Add(new JsonStringEnumConverter());

        return options;
    }

    private async Task<(CameraSettingsRoot? Root, List<string> Messages, LoadRootStatus Status)> LoadRootAsync(CancellationToken cancellationToken)
    {
        TryRecoverTempFile();

        if (!File.Exists(_settingsPath))
        {
            return (new CameraSettingsRoot { CameraSlots = CreateDefaultSlots() }, new List<string>
            {
                $"CameraSettings.json not found. Fallback defaults are used. Path: {_settingsPath}"
            }, LoadRootStatus.MissingFileFallback);
        }

        for (var attempt = 0; attempt <= SaveRetryDelays.Length; attempt++)
        {
            try
            {
                await using var stream = new FileStream(
                    _settingsPath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete);
                var root = await JsonSerializer.DeserializeAsync<CameraSettingsRoot>(stream, _serializerOptions, cancellationToken);
                return (root, [], LoadRootStatus.Loaded);
            }
            catch (IOException) when (attempt < SaveRetryDelays.Length)
            {
                await Task.Delay(SaveRetryDelays[attempt], cancellationToken);
            }
            catch (UnauthorizedAccessException) when (attempt < SaveRetryDelays.Length)
            {
                await Task.Delay(SaveRetryDelays[attempt], cancellationToken);
            }
        }

        return (new CameraSettingsRoot { CameraSlots = CreateDefaultSlots() }, new List<string>
        {
            $"CameraSettings.json is temporarily locked. Fallback defaults are used. Path: {_settingsPath}"
        }, LoadRootStatus.LockedFileFallback);
    }

    private async Task SaveRootAsync(CameraSettingsRoot root, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(_settingsPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var lastError = default(Exception);
        for (var attempt = 0; attempt <= SaveRetryDelays.Length; attempt++)
        {
            var tempPath = CreateUniqueTempPath();
            try
            {
                await using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
                {
                    await JsonSerializer.SerializeAsync(stream, root, _serializerOptions, cancellationToken);
                    await stream.FlushAsync(cancellationToken);
                }

                if (File.Exists(_settingsPath))
                {
                    File.Replace(tempPath, _settingsPath, null, true);
                }
                else
                {
                    File.Move(tempPath, _settingsPath, true);
                }

                TryDeleteFile(tempPath);
                return;
            }
            catch (IOException ex) when (attempt < SaveRetryDelays.Length)
            {
                lastError = ex;
                TryDeleteFile(tempPath);
                await Task.Delay(SaveRetryDelays[attempt], cancellationToken);
            }
            catch (UnauthorizedAccessException ex) when (attempt < SaveRetryDelays.Length)
            {
                lastError = ex;
                TryDeleteFile(tempPath);
                await Task.Delay(SaveRetryDelays[attempt], cancellationToken);
            }
            catch
            {
                TryDeleteFile(tempPath);
                throw;
            }
        }

        throw new IOException($"Failed to save camera settings after retries: {_settingsPath}", lastError);
    }

    private string ResolveSettingsPath()
    {
        var installPath = Path.Combine(AppContext.BaseDirectory, "Configuration", "CameraSettings.json");
        try
        {
            var legacyAppDataPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ImageTrainer",
                "Configuration",
                "CameraSettings.json");

            if (File.Exists(installPath))
            {
                return installPath;
            }

            var directory = Path.GetDirectoryName(installPath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            if (File.Exists(legacyAppDataPath))
            {
                File.Copy(legacyAppDataPath, installPath, overwrite: false);
                return installPath;
            }

            var bundledPath = FindBundledSettingsPath();
            if (!string.IsNullOrWhiteSpace(bundledPath) && File.Exists(bundledPath))
            {
                if (!Path.GetFullPath(bundledPath).Equals(Path.GetFullPath(installPath), StringComparison.OrdinalIgnoreCase))
                {
                    File.Copy(bundledPath, installPath, overwrite: false);
                }

                return installPath;
            }

            var defaultRoot = new CameraSettingsRoot { CameraSlots = CreateDefaultSlots() };
            File.WriteAllText(installPath, JsonSerializer.Serialize(defaultRoot, _serializerOptions));
            return installPath;
        }
        catch
        {
            return installPath;
        }
    }

    private static string? FindBundledSettingsPath()
    {
        var candidates = new List<string>
        {
            Path.Combine(AppContext.BaseDirectory, "Configuration", "CameraSettings.json"),
            Path.Combine(Environment.CurrentDirectory, "Configuration", "CameraSettings.json")
        };

        var current = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 8 && current is not null; i++)
        {
            candidates.Add(Path.Combine(current.FullName, "Configuration", "CameraSettings.json"));
            candidates.Add(Path.Combine(current.FullName, "ImageTrainer", "Configuration", "CameraSettings.json"));
            current = current.Parent;
        }

        return candidates.FirstOrDefault(File.Exists);
    }

    private static List<CameraSlotConfig> CreateDefaultSlots()
    {
        return Enumerable.Range(1, CameraConfigValidator.FixedSlotCount)
            .Select(CreateDefaultSlot)
            .ToList();
    }

    private static CameraSlotConfig CreateDefaultSlot(int slotNumber)
    {
        return new CameraSlotConfig
        {
            SlotNumber = slotNumber,
            SlotName = $"Slot{slotNumber}",
            DisplayName = $"Slot{slotNumber}",
            Role = CameraSlotTextDefaults.DefaultRole,
            Enabled = false,
            Type = CameraType.None,
            TimeoutMs = CameraConfigValidator.DefaultTimeoutMs,
            ReconnectPolicy = new ReconnectPolicyConfig(),
            Capture = new CameraCaptureConfig(),
            Ui = new CameraUiConfig
            {
                PlaceholderText = CameraSlotTextDefaults.DefaultPreviewPlaceholder
            },
            Connection = null
        };
    }

    private void TryRecoverTempFile()
    {
        try
        {
            var tempPaths = GetTempPaths();
            if (tempPaths.Count == 0)
            {
                return;
            }

            if (!File.Exists(_settingsPath))
            {
                var directory = Path.GetDirectoryName(_settingsPath);
                if (!string.IsNullOrWhiteSpace(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                File.Move(tempPaths[0], _settingsPath, true);
                foreach (var orphan in tempPaths.Skip(1))
                {
                    TryDeleteFile(orphan);
                }
                return;
            }

            foreach (var tempPath in tempPaths)
            {
                TryDeleteFile(tempPath);
            }
        }
        catch
        {
            // Ignore recovery failure and continue with base file.
        }
    }

    private string CreateUniqueTempPath()
    {
        var directory = Path.GetDirectoryName(_settingsPath) ?? AppContext.BaseDirectory;
        var fileName = Path.GetFileName(_settingsPath);
        return Path.Combine(directory, $"{fileName}.tmp.{Guid.NewGuid():N}");
    }

    private List<string> GetTempPaths()
    {
        var directory = Path.GetDirectoryName(_settingsPath);
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            return [];
        }

        var fileName = Path.GetFileName(_settingsPath);
        var paths = new List<string>();

        var legacyTempPath = $"{_settingsPath}.tmp";
        if (File.Exists(legacyTempPath))
        {
            paths.Add(legacyTempPath);
        }

        paths.AddRange(Directory.GetFiles(directory, $"{fileName}.tmp.*"));

        return paths
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .ToList();
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Ignore cleanup failures.
        }
    }

    private static CameraSlotConfig CloneSlot(CameraSlotConfig source)
    {
        return new CameraSlotConfig
        {
            SlotNumber = source.SlotNumber,
            SlotName = source.SlotName,
            Enabled = source.Enabled,
            Type = source.Type,
            Role = source.Role,
            DisplayName = source.DisplayName,
            TimeoutMs = source.TimeoutMs,
            ReconnectPolicy = new ReconnectPolicyConfig
            {
                Enabled = source.ReconnectPolicy.Enabled,
                MaxRetryCount = source.ReconnectPolicy.MaxRetryCount,
                RetryIntervalMs = source.ReconnectPolicy.RetryIntervalMs
            },
            Capture = new CameraCaptureConfig
            {
                Width = source.Capture.Width,
                Height = source.Capture.Height,
                Fps = source.Capture.Fps
            },
            Ui = new CameraUiConfig
            {
                ShowPreview = source.Ui.ShowPreview,
                PlaceholderText = source.Ui.PlaceholderText
            },
            Connection = source.Connection switch
            {
                UvcConnectionConfig uvc => new UvcConnectionConfig
                {
                    CameraIndex = uvc.CameraIndex,
                    ApiPreference = uvc.ApiPreference,
                    PreferredDeviceName = uvc.PreferredDeviceName,
                    PreferredHardwareId = uvc.PreferredHardwareId,
                    AutoExposure = uvc.AutoExposure,
                    Exposure = uvc.Exposure,
                    AutoFocus = uvc.AutoFocus,
                    Focus = uvc.Focus,
                    BufferSize = uvc.BufferSize
                },
                BaslerConnectionConfig basler => new BaslerConnectionConfig
                {
                    SerialNumber = basler.SerialNumber,
                    DeviceUserId = basler.DeviceUserId,
                    IpAddress = basler.IpAddress,
                    TriggerMode = basler.TriggerMode,
                    ExposureTime = basler.ExposureTime,
                    Gain = basler.Gain,
                    PacketSize = basler.PacketSize,
                    InterPacketDelay = basler.InterPacketDelay,
                    HeartbeatTimeout = basler.HeartbeatTimeout
                },
                _ => null
            }
        };
    }
}
