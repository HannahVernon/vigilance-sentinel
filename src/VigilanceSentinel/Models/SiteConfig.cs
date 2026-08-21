using System.Text.Json.Serialization;

namespace VigilanceSentinel.Models;

public sealed class SiteConfig
{
    [JsonPropertyName("siteName")]
    public string SiteName { get; set; } = string.Empty;

    [JsonPropertyName("wpCron")]
    public WpCronConfig WpCron { get; set; } = new();

    [JsonPropertyName("healthCheck")]
    public HealthCheckConfig HealthCheck { get; set; } = new();

    [JsonPropertyName("ssl")]
    public SslConfig Ssl { get; set; } = new();

    [JsonPropertyName("contentFreshness")]
    public ContentFreshnessConfig ContentFreshness { get; set; } = new();

    [JsonPropertyName("alerts")]
    public AlertConfig Alerts { get; set; } = new();

    [JsonPropertyName("smtp")]
    public SmtpConfig Smtp { get; set; } = new();

    [JsonPropertyName("logging")]
    public LoggingConfig Logging { get; set; } = new();
}

public sealed class WpCronConfig
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    [JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;

    [JsonPropertyName("timeoutSeconds")]
    public int TimeoutSeconds { get; set; } = 30;
}

public sealed class HealthCheckConfig
{
    [JsonPropertyName("internalUrl")]
    public string InternalUrl { get; set; } = string.Empty;

    [JsonPropertyName("internalHostHeader")]
    public string? InternalHostHeader { get; set; }

    [JsonPropertyName("externalUrl")]
    public string ExternalUrl { get; set; } = string.Empty;

    [JsonPropertyName("timeoutSeconds")]
    public int TimeoutSeconds { get; set; } = 30;

    [JsonPropertyName("responseTimeThresholdMs")]
    public int ResponseTimeThresholdMs { get; set; } = 5000;
}

public sealed class SslConfig
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    [JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;

    [JsonPropertyName("expiryWarningDays")]
    public int ExpiryWarningDays { get; set; } = 14;
}

public sealed class ContentFreshnessConfig
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    /* WordPress REST endpoint returning the newest published post, newest
       first, for example:
       https://example.com/wp-json/wp/v2/posts?per_page=1&orderby=date&order=desc&_fields=id,date_gmt,title,link
       date_gmt must be among the requested fields. */
    [JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;

    /* IANA or Windows time zone identifier deciding what "today" means and how
       the cutoff below is read, for example "America/Chicago".  .NET accepts
       IANA identifiers on Windows as well as Linux.  Empty means UTC. */
    [JsonPropertyName("timeZone")]
    public string TimeZone { get; set; } = string.Empty;

    /* Local time by which the day's post is expected, as HH:mm.  Before this
       the check always passes; from here on it fails until something has been
       published on the current local date. */
    [JsonPropertyName("expectPostByLocalTime")]
    public string ExpectPostByLocalTime { get; set; } = "11:00";

    [JsonPropertyName("timeoutSeconds")]
    public int TimeoutSeconds { get; set; } = 30;
}

public sealed class AlertConfig
{
    [JsonPropertyName("consecutiveFailuresBeforeAlert")]
    public int ConsecutiveFailuresBeforeAlert { get; set; } = 3;

    [JsonPropertyName("cooldownMinutes")]
    public int CooldownMinutes { get; set; } = 60;
}

public sealed class SmtpConfig
{
    [JsonPropertyName("host")]
    public string Host { get; set; } = string.Empty;

    [JsonPropertyName("port")]
    public int Port { get; set; } = 587;

    [JsonPropertyName("useTls")]
    public bool UseTls { get; set; } = true;

    [JsonPropertyName("username")]
    public string Username { get; set; } = string.Empty;

    [JsonPropertyName("password")]
    public string Password { get; set; } = string.Empty;

    [JsonPropertyName("from")]
    public string From { get; set; } = string.Empty;

    [JsonPropertyName("to")]
    public string To { get; set; } = string.Empty;
}

public sealed class LoggingConfig
{
    [JsonPropertyName("retentionDays")]
    public int RetentionDays { get; set; } = 30;
}
