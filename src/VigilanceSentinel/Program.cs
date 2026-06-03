using System.Text.Json;
using System.Text.RegularExpressions;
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
        if (args.Length > 0 && (args[0] is "--help" or "-?" or "-h" or "/?" or "/h"))
        {
            PrintUsage();
            return 0;
        }

        PrintBanner();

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
            WriteError($"Sites directory not found: {sitesDirectory}");
            WriteError("Create a 'sites' directory with one or more JSON config files.");
            return 2;
        }

        var configFiles = Directory.GetFiles(sitesDirectory, "*.json");
        if (configFiles.Length == 0)
        {
            WriteError($"No site configuration files found in: {sitesDirectory}");
            return 2;
        }

        WriteInfo($"Base directory: {baseDirectory}");
        WriteInfo($"Sites found:    {configFiles.Length}");
        Console.WriteLine();

        var stateService = new StateService(baseDirectory);
        var alertService = new AlertService(logService);

        using var handler = new HttpClientHandler
        {
            AllowAutoRedirect = false
        };
        using var httpClient = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromMinutes(5)
        };

        var healthChecker = new HealthChecker(httpClient);
        var cronTrigger = new CronTrigger(httpClient);
        var sslChecker = new SslChecker();
        var siteChecker = new SiteChecker(healthChecker, cronTrigger, sslChecker, logService);

        var anyFailure = false;
        var anyError = false;
        var siteIndex = 0;

        foreach (var configFile in configFiles)
        {
            siteIndex++;
            SiteConfig config;
            try
            {
                var fileInfo = new FileInfo(configFile);
                if (fileInfo.Length > 1_048_576)
                {
                    WriteError($"Config file too large (>{1}MB): {Path.GetFileName(configFile)}");
                    anyError = true;
                    continue;
                }

                var json = await File.ReadAllTextAsync(configFile);
                config = JsonSerializer.Deserialize<SiteConfig>(json, ConfigOptions)!;
            }
            catch (Exception ex) when (ex is JsonException or IOException)
            {
                WriteError($"Error reading config {Path.GetFileName(configFile)}: {ex.Message}");
                anyError = true;
                continue;
            }

            if (string.IsNullOrEmpty(config.SiteName))
            {
                config.SiteName = Path.GetFileNameWithoutExtension(configFile);
            }

            config.SiteName = SanitizeSiteName(config.SiteName);
            if (string.IsNullOrEmpty(config.SiteName))
            {
                WriteError($"Invalid siteName in config: {Path.GetFileName(configFile)}");
                anyError = true;
                continue;
            }

            WriteSiteHeader(config.SiteName, siteIndex, configFiles.Length);

            var state = stateService.Load(config.SiteName);

            try
            {
                var results = await siteChecker.RunChecksAsync(config);

                foreach (var result in results)
                {
                    logService.LogCheckResult(result);
                    WriteCheckResult(result);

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
                WriteError($"Error processing site {config.SiteName}: {ex.Message}");
                anyError = true;
            }

            Console.WriteLine();
        }

        WriteSummary(anyError, anyFailure);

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

    private static string SanitizeSiteName(string siteName)
    {
        return Regex.Replace(siteName, @"[^a-zA-Z0-9\-_]", "");
    }

    private static void PrintBanner()
    {
        var version = typeof(Program).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            is [System.Reflection.AssemblyInformationalVersionAttribute attr]
            ? attr.InformationalVersion
            : "1.0.0";

        Console.WriteLine($"Vigilance Sentinel v{version}");
        Console.WriteLine($"Started at {DateTime.Now:yyyy-MM-dd HH:mm:ss} (local)");
        Console.WriteLine(new string('-', 50));
    }

    private static void PrintUsage()
    {
        var version = typeof(Program).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            is [System.Reflection.AssemblyInformationalVersionAttribute attr]
            ? attr.InformationalVersion
            : "1.0.0";

        Console.WriteLine($"Vigilance Sentinel v{version}");
        Console.WriteLine();
        Console.WriteLine("USAGE:");
        Console.WriteLine("  VigilanceSentinel [base-directory] [options]");
        Console.WriteLine();
        Console.WriteLine("ARGUMENTS:");
        Console.WriteLine("  base-directory    Path to the working directory containing the");
        Console.WriteLine("                    sites/, state/, and logs/ folders.  Defaults to");
        Console.WriteLine("                    the directory containing the executable.");
        Console.WriteLine();
        Console.WriteLine("OPTIONS:");
        Console.WriteLine("  --help, -h, -?    Show this help message and exit.");
        Console.WriteLine();
        Console.WriteLine("DIRECTORY STRUCTURE:");
        Console.WriteLine("  base-directory/");
        Console.WriteLine("    sites/          JSON config files, one per monitored site.");
        Console.WriteLine("    state/          Per-site state files (created automatically).");
        Console.WriteLine("    logs/           Per-site daily log files (created automatically).");
        Console.WriteLine();
        Console.WriteLine("CHECKS PERFORMED:");
        Console.WriteLine("  wp-cron           Triggers the WordPress cron endpoint.");
        Console.WriteLine("  internal_health   HTTP check against the origin server.");
        Console.WriteLine("  external_health   HTTP check against the public URL.");
        Console.WriteLine("  ssl_expiry        TLS certificate expiry inspection.");
        Console.WriteLine();
        Console.WriteLine("ALERTING:");
        Console.WriteLine("  Alerts are sent via SMTP after a configurable number of");
        Console.WriteLine("  consecutive failures (default: 3).  A recovery email is");
        Console.WriteLine("  sent automatically when the check succeeds again.  Repeat");
        Console.WriteLine("  alerts are suppressed during a cooldown period (default: 60 min).");
        Console.WriteLine();
        Console.WriteLine("EXIT CODES:");
        Console.WriteLine("  0    All checks passed.");
        Console.WriteLine("  1    One or more checks failed (site issue).");
        Console.WriteLine("  2    Application or configuration error.");
        Console.WriteLine();
        Console.WriteLine("EXAMPLES:");
        Console.WriteLine("  VigilanceSentinel");
        Console.WriteLine("  VigilanceSentinel C:\\tools\\vigilance-sentinel");
        Console.WriteLine("  VigilanceSentinel /opt/vigilance-sentinel");
        Console.WriteLine();
        Console.WriteLine("See samples/ for example configuration files.");
        Console.WriteLine("https://code.hannahvernon.com/hannah-vernon/vigilance-sentinel");
    }

    private static void WriteSiteHeader(string siteName, int index, int total)
    {
        Console.WriteLine($"[{index}/{total}] Site: {siteName}");
    }

    private static void WriteCheckResult(CheckResult result)
    {
        var symbol = result.Success ? "+" : "!";
        var status = result.Success ? "OK" : "FAIL";
        var detail = result.Message ?? "";

        if (result.ResponseTimeMs.HasValue)
        {
            detail = $"{result.ResponseTimeMs.Value}ms - {detail}";
        }

        Console.Write($"  [{symbol}] {result.CheckType,-20} {status,-4}");
        if (!string.IsNullOrEmpty(detail))
        {
            Console.Write($"  {detail}");
        }
        Console.WriteLine();
    }

    private static void WriteSummary(bool anyError, bool anyFailure)
    {
        Console.WriteLine(new string('-', 50));
        if (anyError)
        {
            Console.WriteLine("Result: ERRORS occurred (exit code 2)");
        }
        else if (anyFailure)
        {
            Console.WriteLine("Result: Some checks FAILED (exit code 1)");
        }
        else
        {
            Console.WriteLine("Result: All checks passed (exit code 0)");
        }
        Console.WriteLine($"Finished at {DateTime.Now:yyyy-MM-dd HH:mm:ss} (local)");
    }

    private static void WriteInfo(string message)
    {
        Console.WriteLine($"  {message}");
    }

    private static void WriteError(string message)
    {
        Console.Error.WriteLine($"  ERROR: {message}");
    }
}
