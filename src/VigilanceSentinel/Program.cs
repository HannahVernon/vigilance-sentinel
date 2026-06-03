using System.Text.Json;
using VigilanceSentinel.Models;
using VigilanceSentinel.Services;

namespace VigilanceSentinel;

public static class Program
{
    /* Exit codes:
       0 = all checks passed
       1 = one or more checks failed (monitored site issue)
       2 = application/configuration error */

    private static readonly JsonSerializerOptions ConfigOptions = new()
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public static async Task<int> Main(string[] args)
    {
        var baseDirectory = DetermineBaseDirectory(args);
        var lockPath = Path.Combine(baseDirectory, ".vigilance-sentinel.lock");

        FileStream? lockFile = null;
        try
        {
            lockFile = AcquireLock(lockPath);
        }
        catch (IOException)
        {
            Console.Error.WriteLine("Another instance is already running. Exiting.");
            return 2;
        }

        try
        {
            return await RunAsync(baseDirectory);
        }
        finally
        {
            lockFile?.Dispose();
            TryDeleteLock(lockPath);
        }
    }

    private static async Task<int> RunAsync(string baseDirectory)
    {
        var logService = new LogService(baseDirectory);
        var sitesDirectory = Path.Combine(baseDirectory, "sites");

        if (!Directory.Exists(sitesDirectory))
        {
            Console.Error.WriteLine($"Sites directory not found: {sitesDirectory}");
            Console.Error.WriteLine("Create a 'sites' directory with one or more JSON config files.");
            return 2;
        }

        var configFiles = Directory.GetFiles(sitesDirectory, "*.json");
        if (configFiles.Length == 0)
        {
            Console.Error.WriteLine($"No site configuration files found in: {sitesDirectory}");
            return 2;
        }

        var stateService = new StateService(baseDirectory);
        var alertService = new AlertService(logService);

        using var httpClient = new HttpClient
        {
            Timeout = TimeSpan.FromMinutes(5)
        };

        var healthChecker = new HealthChecker(httpClient);
        var cronTrigger = new CronTrigger(httpClient);
        var sslChecker = new SslChecker();
        var siteChecker = new SiteChecker(healthChecker, cronTrigger, sslChecker, logService);

        var anyFailure = false;
        var anyError = false;

        foreach (var configFile in configFiles)
        {
            SiteConfig config;
            try
            {
                var json = await File.ReadAllTextAsync(configFile);
                config = JsonSerializer.Deserialize<SiteConfig>(json, ConfigOptions)!;
            }
            catch (Exception ex) when (ex is JsonException or IOException)
            {
                Console.Error.WriteLine($"Error reading config {Path.GetFileName(configFile)}: {ex.Message}");
                anyError = true;
                continue;
            }

            if (string.IsNullOrEmpty(config.SiteName))
            {
                config.SiteName = Path.GetFileNameWithoutExtension(configFile);
            }

            var state = stateService.Load(config.SiteName);

            try
            {
                var results = await siteChecker.RunChecksAsync(config);

                foreach (var result in results)
                {
                    logService.LogCheckResult(result);

                    if (!result.Success)
                    {
                        anyFailure = true;
                    }
                }

                alertService.EvaluateAndAlert(config, state, results);

                state.LastRunUtc = DateTime.UtcNow;
                stateService.Save(state);

                logService.PurgeOldLogs(config.SiteName, config.Logging.RetentionDays);
            }
            catch (Exception ex)
            {
                logService.Log(config.SiteName, "ERROR", $"Unhandled error: {ex.Message}");
                Console.Error.WriteLine($"Error processing site {config.SiteName}: {ex.Message}");
                anyError = true;
            }
        }

        if (anyError) return 2;
        if (anyFailure) return 1;
        return 0;
    }

    private static string DetermineBaseDirectory(string[] args)
    {
        if (args.Length > 0 && Directory.Exists(args[0]))
        {
            return Path.GetFullPath(args[0]);
        }

        return AppContext.BaseDirectory;
    }

    private static FileStream AcquireLock(string lockPath)
    {
        return new FileStream(
            lockPath,
            FileMode.OpenOrCreate,
            FileAccess.ReadWrite,
            FileShare.None,
            bufferSize: 1,
            FileOptions.DeleteOnClose);
    }

    private static void TryDeleteLock(string lockPath)
    {
        try
        {
            if (File.Exists(lockPath))
                File.Delete(lockPath);
        }
        catch (IOException)
        {
            /* lock file cleanup is best-effort */
        }
    }
}
