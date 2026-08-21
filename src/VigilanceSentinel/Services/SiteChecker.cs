using VigilanceSentinel.Models;

namespace VigilanceSentinel.Services;

public sealed class SiteChecker
{
    private readonly HealthChecker _healthChecker;
    private readonly CronTrigger _cronTrigger;
    private readonly SslChecker _sslChecker;
    private readonly ContentFreshnessChecker _contentFreshnessChecker;
    private readonly LogService _log;

    public SiteChecker(
        HealthChecker healthChecker,
        CronTrigger cronTrigger,
        SslChecker sslChecker,
        ContentFreshnessChecker contentFreshnessChecker,
        LogService log)
    {
        _healthChecker = healthChecker;
        _cronTrigger = cronTrigger;
        _sslChecker = sslChecker;
        _contentFreshnessChecker = contentFreshnessChecker;
        _log = log;
    }

    public async Task<List<CheckResult>> RunChecksAsync(SiteConfig config)
    {
        var results = new List<CheckResult>();

        /* wp-cron trigger */
        if (config.WpCron.Enabled && !string.IsNullOrEmpty(config.WpCron.Url))
        {
            var cronResult = await _cronTrigger.TriggerAsync(config.SiteName, config.WpCron);
            results.Add(cronResult);
        }

        /* internal health check */
        if (!string.IsNullOrEmpty(config.HealthCheck.InternalUrl))
        {
            var internalResult = await _healthChecker.CheckAsync(
                config.SiteName,
                "internal_health",
                config.HealthCheck.InternalUrl,
                config.HealthCheck.TimeoutSeconds,
                config.HealthCheck.InternalHostHeader);

            if (internalResult.Success
                && internalResult.ResponseTimeMs.HasValue
                && internalResult.ResponseTimeMs.Value > config.HealthCheck.ResponseTimeThresholdMs)
            {
                internalResult.Success = false;
                internalResult.Message += $" (exceeds {config.HealthCheck.ResponseTimeThresholdMs}ms threshold)";
            }

            results.Add(internalResult);
        }

        /* external health check */
        if (!string.IsNullOrEmpty(config.HealthCheck.ExternalUrl))
        {
            var externalResult = await _healthChecker.CheckAsync(
                config.SiteName,
                "external_health",
                config.HealthCheck.ExternalUrl,
                config.HealthCheck.TimeoutSeconds);

            if (externalResult.Success
                && externalResult.ResponseTimeMs.HasValue
                && externalResult.ResponseTimeMs.Value > config.HealthCheck.ResponseTimeThresholdMs)
            {
                externalResult.Success = false;
                externalResult.Message += $" (exceeds {config.HealthCheck.ResponseTimeThresholdMs}ms threshold)";
            }

            results.Add(externalResult);
        }

        /* SSL certificate expiry */
        if (config.Ssl.Enabled && !string.IsNullOrEmpty(config.Ssl.Url))
        {
            var sslResult = await _sslChecker.CheckAsync(config.SiteName, config.Ssl);
            results.Add(sslResult);
        }

        /* Today's post actually published.  Runs after the wp-cron trigger
           above so a post that this run's trigger publishes is seen as
           published rather than missing. */
        if (config.ContentFreshness.Enabled && !string.IsNullOrEmpty(config.ContentFreshness.Url))
        {
            var freshnessResult = await _contentFreshnessChecker.CheckAsync(config.SiteName, config.ContentFreshness);
            results.Add(freshnessResult);
        }

        return results;
    }
}
