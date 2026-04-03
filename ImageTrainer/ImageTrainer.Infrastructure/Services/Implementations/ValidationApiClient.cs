using System.Globalization;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using ImageTrainer.Models;
using ImageTrainer.Services.Interfaces;
using Serilog;

namespace ImageTrainer.Services.Implementations;

public sealed class ValidationApiClient : IValidationApiClient, IDisposable
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly HttpClient _httpClient;

    public ValidationApiClient()
    {
        _httpClient = new HttpClient
        {
            BaseAddress = new Uri("http://localhost:8000"),
            Timeout = TimeSpan.FromSeconds(30)
        };
    }

    public async Task<IReadOnlyList<InferenceBestCaseItem>> GetBestCasesAsync(
        string? date = null,
        CancellationToken cancellationToken = default)
    {
        var url = string.IsNullOrWhiteSpace(date)
            ? "/inference/best-cases"
            : $"/inference/best-cases?date={Uri.EscapeDataString(date)}";

        Log.Information("Inference API GET {Url}", url);
        using var response = await _httpClient.GetAsync(url, cancellationToken);
        var payload = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            var detail = TryExtractDetail(payload);
            Log.Error("Inference best-cases failed. StatusCode={StatusCode} Detail={Detail}", (int)response.StatusCode, detail);
            throw new HttpRequestException($"Inference API error ({(int)response.StatusCode}): {detail}");
        }

        var parsed = JsonSerializer.Deserialize<InferenceBestCaseListResponse>(payload, SerializerOptions)
                     ?? new InferenceBestCaseListResponse();

        var sorted = parsed.BestCases
            .OrderByDescending(x => ParseDate(x.Date))
            .ThenByDescending(x => x.JobId, StringComparer.OrdinalIgnoreCase)
            .ToList();

        Log.Information("Inference best-cases loaded. Count={Count}", sorted.Count);
        return sorted;
    }

    public async Task<InferencePredictResponse> PredictAsync(
        InferencePredictRequest request,
        CancellationToken cancellationToken = default)
    {
        var normalizedTopK = Math.Clamp(request.TopK, 1, 20);
        request.TopK = normalizedTopK;

        Log.Information(
            "Inference API POST /inference/predict Model={ModelPath} Image={ImagePath} TopK={TopK}",
            request.BestModelPath,
            request.ImagePath,
            request.TopK);

        using var response = await _httpClient.PostAsJsonAsync("/inference/predict", request, SerializerOptions, cancellationToken);
        var payload = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            var detail = TryExtractDetail(payload);
            Log.Error("Inference predict failed. StatusCode={StatusCode} Detail={Detail}", (int)response.StatusCode, detail);
            throw new HttpRequestException($"Inference API error ({(int)response.StatusCode}): {detail}");
        }

        var parsed = JsonSerializer.Deserialize<InferencePredictResponse>(payload, SerializerOptions)
                     ?? new InferencePredictResponse();
        parsed.RawJson = payload;

        Log.Information(
            "Inference predict completed. PredictedLabel={Label} Confidence={Confidence}",
            parsed.PredictedLabel,
            parsed.Confidence.ToString("0.0000", CultureInfo.InvariantCulture));

        return parsed;
    }

    public void Dispose()
    {
        _httpClient.Dispose();
    }

    private static DateTime ParseDate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return DateTime.MinValue;
        }

        return DateTime.TryParseExact(
            value.Trim(),
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeLocal,
            out var parsed)
            ? parsed
            : DateTime.MinValue;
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

            if (document.RootElement.TryGetProperty("message", out var messageElement))
            {
                return messageElement.GetString() ?? payload;
            }
        }
        catch
        {
            // Ignore parse errors.
        }

        return payload;
    }
}
