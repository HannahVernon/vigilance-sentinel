using VigilanceSentinel.Models;

namespace VigilanceSentinel.Services;

public sealed class LogService
{
    private readonly string _logsDirectory;

    public LogService(string baseDirectory)
    {
        _logsDirectory = Path.Combine(baseDirectory, "logs");
        Directory.CreateDirectory(_logsDirectory);
    }

    public void Log(string siteName, string level, string message)
    {
        var fileName = $"{siteName}-{DateTime.UtcNow:yyyy-MM-dd}.log";
        var filePath = Path.Combine(_logsDirectory, fileName);
        var sanitized = SanitizeLogMessage(message);
        var line = $"{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ssZ} [{level}] {sanitized}{Environment.NewLine}";
        File.AppendAllText(filePath, line);
    }

    public void LogCheckResult(CheckResult result)
    {
        var status = result.Success ? "OK" : "FAIL";
        var details = new List<string> { $"check={result.CheckType}", $"status={status}" };

        if (result.StatusCode.HasValue)
            details.Add($"httpStatus={result.StatusCode.Value}");

        if (result.ResponseTimeMs.HasValue)
            details.Add($"responseMs={result.ResponseTimeMs.Value}");

        if (!string.IsNullOrEmpty(result.Message))
            details.Add($"msg={result.Message}");

        Log(result.SiteName, result.Success ? "INFO" : "WARN", string.Join(" ", details));
    }

    public void PurgeOldLogs(string siteName, int retentionDays)
    {
        var cutoff = DateTime.UtcNow.AddDays(-retentionDays);
        var pattern = $"{siteName}-*.log";

        foreach (var file in Directory.GetFiles(_logsDirectory, pattern))
        {
            var fileName = Path.GetFileNameWithoutExtension(file);
            var datePart = fileName.Substring(siteName.Length + 1);

            if (DateTime.TryParseExact(datePart, "yyyy-MM-dd",
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None,
                out var fileDate) && fileDate < cutoff)
            {
                try
                {
                    File.Delete(file);
                }
                catch (IOException)
                {
                    /* file may be locked; skip and retry next run */
                }
            }
        }
    }

    private static string SanitizeLogMessage(string message)
    {
        return message
            .Replace("\r", " ")
            .Replace("\n", " ");
    }
}
