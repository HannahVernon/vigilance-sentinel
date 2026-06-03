using System.Diagnostics;
using VigilanceSentinel.Models;

namespace VigilanceSentinel.Services;

public sealed class CronTrigger
{
    private readonly HttpClient _httpClient;

    public CronTrigger(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<CheckResult> TriggerAsync(string siteName, WpCronConfig config)
    {
        var result = new CheckResult
        {
            SiteName = siteName,
            CheckType = "wp_cron"
        };

        if (!config.Enabled)
        {
            result.Success = true;
            result.Message = "wp-cron trigger disabled in config";
            return result;
        }

        try
        {
            var cronUrl = config.Url;

            if (!cronUrl.Contains("doing_wp_cron="))
            {
                var separator = cronUrl.Contains('?') ? '&' : '?';
                var timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;
                cronUrl = $"{cronUrl}{separator}doing_wp_cron={timestamp:F10}";
            }

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(config.TimeoutSeconds));
            var stopwatch = Stopwatch.StartNew();
            using var response = await _httpClient.GetAsync(cronUrl, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            stopwatch.Stop();

            result.StatusCode = (int)response.StatusCode;
            result.ResponseTimeMs = stopwatch.ElapsedMilliseconds;
            result.Success = response.IsSuccessStatusCode;
            result.Message = $"wp-cron triggered: HTTP {result.StatusCode} in {result.ResponseTimeMs}ms";
        }
        catch (TaskCanceledException)
        {
            result.Success = false;
            result.Message = $"wp-cron timed out after {config.TimeoutSeconds}s";
        }
        catch (HttpRequestException ex)
        {
            result.Success = false;
            result.Message = $"wp-cron connection failed: {ex.Message}";
        }

        return result;
    }
}
