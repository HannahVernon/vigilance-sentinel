using System.Text.Json.Serialization;

namespace VigilanceSentinel.Models;

public sealed class CheckResult
{
    public string SiteName { get; set; } = string.Empty;
    public string CheckType { get; set; } = string.Empty;
    public bool Success { get; set; }
    public int? StatusCode { get; set; }
    public long? ResponseTimeMs { get; set; }
    public string? Message { get; set; }
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
}
