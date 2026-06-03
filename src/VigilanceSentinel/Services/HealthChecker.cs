using System.Diagnostics;
using VigilanceSentinel.Models;

namespace VigilanceSentinel.Services;

public sealed class HealthChecker
{
    private readonly HttpClient _httpClient;

    public HealthChecker(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<CheckResult> CheckAsync(
        string siteName,
        string checkType,
        string url,
        int timeoutSeconds,
        string? hostHeader = null)
    {
        var result = new CheckResult
        {
            SiteName = siteName,
            CheckType = checkType
        };

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
            using var request = new HttpRequestMessage(HttpMethod.Get, url);

            if (!string.IsNullOrEmpty(hostHeader))
            {
                request.Headers.Host = hostHeader;
            }

            var stopwatch = Stopwatch.StartNew();
            using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            stopwatch.Stop();

            result.StatusCode = (int)response.StatusCode;
            result.ResponseTimeMs = stopwatch.ElapsedMilliseconds;
            result.Success = response.IsSuccessStatusCode;
            result.Message = result.Success
                ? $"HTTP {result.StatusCode} in {result.ResponseTimeMs}ms"
                : $"HTTP {result.StatusCode} in {result.ResponseTimeMs}ms";
        }
        catch (TaskCanceledException)
        {
            result.Success = false;
            result.Message = $"Request timed out after {timeoutSeconds}s";
        }
        catch (HttpRequestException ex)
        {
            result.Success = false;
            result.Message = $"Connection failed: {ex.Message}";
        }

        return result;
    }
}
