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
