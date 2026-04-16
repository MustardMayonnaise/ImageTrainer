using System.Diagnostics;
using System.IO;
using System.Net.Http;
using Serilog;

namespace ImageTrainer.Services;

public sealed class TrainingBackendProcessService : IAsyncDisposable
{
    private static readonly Uri HealthUri = new("http://127.0.0.1:8000/health");

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly HttpClient _healthClient = new()
    {
        Timeout = TimeSpan.FromSeconds(2)
    };

    private Process? _ownedProcess;

    public async Task EnsureRunningAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (await IsHealthyAsync(cancellationToken))
            {
                Log.Information("Training backend already healthy.");
                return;
            }

            if (!IsPythonLikeProcessRunning())
            {
                StartBackendProcess();
            }
            else
            {
                Log.Warning("Python process was found but backend health check is not ready yet.");
            }

            await WaitUntilHealthyAsync(TimeSpan.FromSeconds(25), cancellationToken);

            if (!await IsHealthyAsync(cancellationToken))
            {
                throw new InvalidOperationException("Training backend startup failed. /health did not return ok.");
            }

            Log.Information("Training backend is ready.");
        }
        finally
        {
            _gate.Release();
        }
    }

    private static bool IsPythonLikeProcessRunning()
    {
        return Process.GetProcessesByName("python").Length > 0
               || Process.GetProcessesByName("python3").Length > 0
               || Process.GetProcessesByName("uvicorn").Length > 0;
    }

    private void StartBackendProcess()
    {
        var appMainPath = Path.Combine(AppContext.BaseDirectory, "app", "main.py");
        if (!File.Exists(appMainPath))
        {
            throw new FileNotFoundException($"Python backend entry not found: {appMainPath}");
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = "python",
            Arguments = "-m uvicorn app.main:app --host 127.0.0.1 --port 8000",
            WorkingDirectory = AppContext.BaseDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        var process = new Process
        {
            StartInfo = startInfo,
            EnableRaisingEvents = true
        };

        process.OutputDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data))
            {
                Log.Information("[TrainPy] {Message}", e.Data);
            }
        };

        process.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data))
            {
                Log.Error("[TrainPy] {Message}", e.Data);
            }
        };

        if (!process.Start())
        {
            process.Dispose();
            throw new InvalidOperationException("Failed to start python backend process.");
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        _ownedProcess = process;
        Log.Information("Started training backend process. PID={Pid}", process.Id);
    }

    private async Task<bool> IsHealthyAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var response = await _healthClient.GetAsync(HealthUri, cancellationToken);
            return response.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    private async Task WaitUntilHealthyAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < timeout)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (await IsHealthyAsync(cancellationToken))
            {
                return;
            }

            await Task.Delay(500, cancellationToken);
        }
    }

    public async ValueTask DisposeAsync()
    {
        _healthClient.Dispose();
        _gate.Dispose();

        if (_ownedProcess is null)
        {
            return;
        }

        try
        {
            if (!_ownedProcess.HasExited)
            {
                _ownedProcess.Kill(entireProcessTree: true);
                await _ownedProcess.WaitForExitAsync();
            }
        }
        catch
        {
            // Ignore shutdown exceptions.
        }
        finally
        {
            _ownedProcess.Dispose();
            _ownedProcess = null;
        }
    }
}
