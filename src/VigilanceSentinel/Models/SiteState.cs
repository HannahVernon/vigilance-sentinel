using System.Text.Json.Serialization;

namespace VigilanceSentinel.Models;

public sealed class SiteState
{
    [JsonPropertyName("siteName")]
    public string SiteName { get; set; } = string.Empty;

    [JsonPropertyName("checkStates")]
    public Dictionary<string, CheckState> CheckStates { get; set; } = new();

    [JsonPropertyName("lastRunUtc")]
    public DateTime? LastRunUtc { get; set; }
}

public sealed class CheckState
{
    [JsonPropertyName("consecutiveFailures")]
    public int ConsecutiveFailures { get; set; }

    [JsonPropertyName("lastAlertUtc")]
    public DateTime? LastAlertUtc { get; set; }

    [JsonPropertyName("inIncident")]
    public bool InIncident { get; set; }

    [JsonPropertyName("lastSuccessUtc")]
    public DateTime? LastSuccessUtc { get; set; }

    [JsonPropertyName("lastFailureUtc")]
    public DateTime? LastFailureUtc { get; set; }

    [JsonPropertyName("lastMessage")]
    public string? LastMessage { get; set; }
}
