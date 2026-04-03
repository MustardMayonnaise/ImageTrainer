using System.Text.Json;

namespace ImageTrainer.Infrastructure.Storage;

public abstract class JsonStoreBase<T> where T : class
{
    private readonly string _fileName;

    private static readonly TimeSpan[] SaveRetryDelays =
    [
        TimeSpan.FromMilliseconds(50),
        TimeSpan.FromMilliseconds(100),
        TimeSpan.FromMilliseconds(200)
    ];

    protected JsonStoreBase(string fileName, string? filePath = null)
    {
        _fileName = fileName;
        FilePath = ResolvePath(fileName, filePath);
        SerializerOptions = CreateSerializerOptions();
    }

    protected string FilePath { get; }

    protected JsonSerializerOptions SerializerOptions { get; }

    public async Task<T> LoadAsync(CancellationToken cancellationToken = default)
    {
        TryRecoverTempFile();

        if (!File.Exists(FilePath))
        {
            TryMigrateLegacyFile();
        }

        if (!File.Exists(FilePath))
        {
            return Normalize(CreateDefaultValue());
        }

        for (var attempt = 0; attempt <= SaveRetryDelays.Length; attempt++)
        {
            try
            {
                await using var stream = new FileStream(
                    FilePath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete);
                var value = await JsonSerializer.DeserializeAsync<T>(stream, SerializerOptions, cancellationToken);
                return Normalize(value ?? CreateDefaultValue());
            }
            catch (JsonException)
            {
                return Normalize(CreateDefaultValue());
            }
            catch (NotSupportedException)
            {
                return Normalize(CreateDefaultValue());
            }
            catch (IOException) when (attempt < SaveRetryDelays.Length)
            {
                await Task.Delay(SaveRetryDelays[attempt], cancellationToken);
            }
            catch (UnauthorizedAccessException) when (attempt < SaveRetryDelays.Length)
            {
                await Task.Delay(SaveRetryDelays[attempt], cancellationToken);
            }
            catch (IOException)
            {
                return Normalize(CreateDefaultValue());
            }
            catch (UnauthorizedAccessException)
            {
                return Normalize(CreateDefaultValue());
            }
        }

        return Normalize(CreateDefaultValue());
    }

    public async Task SaveAsync(T value, CancellationToken cancellationToken = default)
    {
        var directory = Path.GetDirectoryName(FilePath);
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
                    await JsonSerializer.SerializeAsync(stream, value ?? CreateDefaultValue(), SerializerOptions, cancellationToken);
                    await stream.FlushAsync(cancellationToken);
                }

                if (File.Exists(FilePath))
                {
                    File.Replace(tempPath, FilePath, null, true);
                }
                else
                {
                    File.Move(tempPath, FilePath, true);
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

        throw new IOException($"Failed to save JSON store after retries: {FilePath}", lastError);
    }

    protected abstract T CreateDefaultValue();

    protected virtual T Normalize(T value) => value;

    protected virtual JsonSerializerOptions CreateSerializerOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            AllowTrailingCommas = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            WriteIndented = true
        };

        return options;
    }

    private static string ResolvePath(string fileName, string? filePath)
    {
        var installConfigRoot = Path.Combine(AppContext.BaseDirectory, "Configuration");

        if (string.IsNullOrWhiteSpace(filePath))
        {
            return Path.Combine(installConfigRoot, fileName);
        }

        return Path.IsPathRooted(filePath)
            ? filePath
            : Path.Combine(installConfigRoot, filePath);
    }

    private void TryMigrateLegacyFile()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                return;
            }

            var legacyPaths = new[]
            {
                Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "ImageTrainer",
                    "Configuration",
                    _fileName),
                Path.Combine(Environment.CurrentDirectory, "Configuration", _fileName)
            };

            var legacyPath = legacyPaths.FirstOrDefault(File.Exists);
            if (string.IsNullOrWhiteSpace(legacyPath))
            {
                return;
            }

            var directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.Copy(legacyPath, FilePath, overwrite: false);
        }
        catch
        {
            // Ignore migration errors and fallback to defaults.
        }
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

            if (!File.Exists(FilePath))
            {
                var directory = Path.GetDirectoryName(FilePath);
                if (!string.IsNullOrWhiteSpace(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                File.Move(tempPaths[0], FilePath, true);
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
            // Ignore temp recovery errors and continue with normal loading.
        }
    }

    private string CreateUniqueTempPath()
    {
        var directory = Path.GetDirectoryName(FilePath) ?? AppContext.BaseDirectory;
        var fileName = Path.GetFileName(FilePath);
        return Path.Combine(directory, $"{fileName}.tmp.{Guid.NewGuid():N}");
    }

    private List<string> GetTempPaths()
    {
        var directory = Path.GetDirectoryName(FilePath);
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            return [];
        }

        var fileName = Path.GetFileName(FilePath);
        var paths = new List<string>();

        var legacyTempPath = $"{FilePath}.tmp";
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
}