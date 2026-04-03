using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using ImageTrainer.Models;
using ImageTrainer.Services.Interfaces;
using Serilog;

namespace ImageTrainer.Services.Implementations;

public sealed class TrainingApiClient : ITrainingApiClient, IDisposable
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly HttpClient _httpClient;

    public TrainingApiClient()
    {
        _httpClient = new HttpClient
        {
            BaseAddress = new Uri("http://localhost:8000"),
            Timeout = TimeSpan.FromSeconds(30)
        };
    }

    public async Task<TrainingHealthResponse> GetHealthAsync(CancellationToken cancellationToken = default)
    {
        Log.Debug("Training API GET /health");
        return await GetAsync<TrainingHealthResponse>("/health", cancellationToken);
    }

    public async Task<TrainingJobCreateResponse> CreateJobAsync(TrainingJobCreateRequest request, CancellationToken cancellationToken = default)
    {
        Log.Information("Training API POST /train/jobs JobName={JobName} DatasetRoot={DatasetRoot}", request.JobName, request.Dataset.RootPath);
        using var response = await _httpClient.PostAsJsonAsync("/train/jobs", request, SerializerOptions, cancellationToken);
        return await ReadResponseAsync<TrainingJobCreateResponse>(response, cancellationToken);
    }

    public async Task<TrainingJobStateResponse> GetJobStateAsync(string jobId, CancellationToken cancellationToken = default)
    {
        Log.Debug("Training API GET /train/jobs/{JobId}", jobId);
        return await GetAsync<TrainingJobStateResponse>($"/train/jobs/{jobId}", cancellationToken);
    }

    public async Task<TrainingMetricHistoryResponse> GetMetricsAsync(string jobId, CancellationToken cancellationToken = default)
    {
        Log.Debug("Training API GET /train/jobs/{JobId}/metrics", jobId);
        return await GetAsync<TrainingMetricHistoryResponse>($"/train/jobs/{jobId}/metrics", cancellationToken);
    }

    public async Task<TrainingCancelResponse> CancelJobAsync(string jobId, CancellationToken cancellationToken = default)
    {
        Log.Warning("Training API POST /train/jobs/{JobId}/cancel", jobId);
        using var response = await _httpClient.PostAsync($"/train/jobs/{jobId}/cancel", content: null, cancellationToken);
        return await ReadResponseAsync<TrainingCancelResponse>(response, cancellationToken);
    }

    public async Task<TrainingResultResponse> GetResultAsync(string jobId, CancellationToken cancellationToken = default)
    {
        Log.Debug("Training API GET /train/jobs/{JobId}/result", jobId);
        return await GetAsync<TrainingResultResponse>($"/train/jobs/{jobId}/result", cancellationToken);
    }

    public async Task<TrainingCheckpointsResponse> GetCheckpointsAsync(string jobId, CancellationToken cancellationToken = default)
    {
        Log.Debug("Training API GET /train/jobs/{JobId}/checkpoints", jobId);
        return await GetAsync<TrainingCheckpointsResponse>($"/train/jobs/{jobId}/checkpoints", cancellationToken);
    }

    public void Dispose()
    {
        _httpClient.Dispose();
    }

    private async Task<T> GetAsync<T>(string url, CancellationToken cancellationToken)
    {
        using var response = await _httpClient.GetAsync(url, cancellationToken);
        return await ReadResponseAsync<T>(response, cancellationToken);
    }

    private static async Task<T> ReadResponseAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var payload = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var detail = TryExtractDetail(payload);
            Log.Error("Training API error. StatusCode={StatusCode} Detail={Detail}", (int)response.StatusCode, detail);
            throw new HttpRequestException($"Training API error ({(int)response.StatusCode}): {detail}");
        }

        var parsed = JsonSerializer.Deserialize<T>(payload, SerializerOptions);
        if (parsed is null)
        {
            throw new InvalidOperationException("Training API response is empty.");
        }

        return parsed;
    }

    private static string TryExtractDetail(string payload)
    {
        if (string.IsNullOrWhiteSpace(payload))
        {
            return "Empty response";
        }

        try
        {
            using var document = JsonDocument.Parse(payload);
            if (document.RootElement.TryGetProperty("detail", out var detailElement))
            {
                return detailElement.GetString() ?? payload;
            }
        }
        catch
        {
            // Ignore parse errors and return raw payload.
        }

        return payload;
    }
}
