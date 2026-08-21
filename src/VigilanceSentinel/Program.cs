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
        var argList = new List<string>(args);

        if (argList.Any(a => a is "--help" or "-?" or "-h" or "/?" or "/h"))
        {
            PrintUsage();
            return 0;
        }

        var verbosity = Verbosity.Normal;
        if (argList.RemoveAll(a => a is "--verbose" or "-v") > 0)
        {
            verbosity = Verbosity.Verbose;
        }
        else if (argList.RemoveAll(a => a is "--quiet" or "-q") > 0)
        {
            verbosity = Verbosity.Quiet;
        }

        var console = new ConsoleWriter(verbosity);
        console.Banner(GetVersion());

        var baseDirectory = DetermineBaseDirectory(argList);
        console.Debug($"Base directory resolved to: {baseDirectory}");
        console.Debug($"Verbosity: {verbosity}");

        var lockPath = Path.Combine(baseDirectory, ".vigilance-sentinel.lock");

        FileStream? lockFile = null;
        try
        {
            lockFile = AcquireLock(lockPath);
            console.Debug("Lock acquired");
        }
        catch (IOException)
        {
            console.Error("Another instance is already running. Exiting.");
            return 2;
        }

        try
        {
            return await RunAsync(baseDirectory, console);
        }
        finally
        {
            lockFile?.Dispose();
            TryDeleteLock(lockPath);
        }
    }

    private static async Task<int> RunAsync(string baseDirectory, ConsoleWriter console)
    {
        var logService = new LogService(baseDirectory);
        var sitesDirectory = Path.Combine(baseDirectory, "sites");

        if (!Directory.Exists(sitesDirectory))
        {
            console.Error($"Sites directory not found: {sitesDirectory}");
            console.Error("Create a 'sites' directory with one or more JSON config files.");
            return 2;
        }

        var configFiles = Directory.GetFiles(sitesDirectory, "*.json");
        if (configFiles.Length == 0)
        {
            console.Error($"No site configuration files found in: {sitesDirectory}");
            return 2;
        }

        console.Info($"Base directory: {baseDirectory}");
        console.Info($"Sites found:    {configFiles.Length}");
        console.BlankLine();

        var stateService = new StateService(baseDirectory);
        var alertService = new AlertService(logService, console);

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
        var contentFreshnessChecker = new ContentFreshnessChecker(httpClient);
        var siteChecker = new SiteChecker(healthChecker, cronTrigger, sslChecker, contentFreshnessChecker, logService);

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
                console.Debug($"Reading config: {Path.GetFileName(configFile)} ({fileInfo.Length} bytes)");

                if (fileInfo.Length > 1_048_576)
                {
                    console.Error($"Config file too large (>{1}MB): {Path.GetFileName(configFile)}");
                    anyError = true;
                    continue;
                }

                var json = await File.ReadAllTextAsync(configFile);
                config = JsonSerializer.Deserialize<SiteConfig>(json, ConfigOptions)!;
            }
            catch (Exception ex) when (ex is JsonException or IOException)
            {
                console.Error($"Error reading config {Path.GetFileName(configFile)}: {ex.Message}");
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
                console.Error($"Invalid siteName in config: {Path.GetFileName(configFile)}");
                anyError = true;
                continue;
            }

            console.SiteHeader(config.SiteName, siteIndex, configFiles.Length);
            console.Debug($"wp-cron={config.WpCron.Enabled}, internal={!string.IsNullOrEmpty(config.HealthCheck.InternalUrl)}, external={!string.IsNullOrEmpty(config.HealthCheck.ExternalUrl)}, ssl={config.Ssl.Enabled}, daily-post={config.ContentFreshness.Enabled}");

            var state = stateService.Load(config.SiteName);

            try
            {
                var results = await siteChecker.RunChecksAsync(config);

                foreach (var result in results)
                {
                    logService.LogCheckResult(result);
                    console.CheckResult(result);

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
                console.Error($"Error processing site {config.SiteName}: {ex.Message}");
                anyError = true;
            }

            console.BlankLine();
        }

        console.Summary(anyError, anyFailure);

        if (anyError) return 2;
        if (anyFailure) return 1;
        return 0;
    }

    private static string DetermineBaseDirectory(List<string> args)
    {
        if (args.Count > 0 && Directory.Exists(args[0]))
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

    private static string GetVersion()
    {
        return typeof(Program).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            is [System.Reflection.AssemblyInformationalVersionAttribute attr]
            ? attr.InformationalVersion
            : "1.0.0";
    }

    private static void PrintUsage()
    {
        Console.WriteLine($"Vigilance Sentinel v{GetVersion()}");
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
        Console.WriteLine("  --verbose, -v     Show additional diagnostic output.");
        Console.WriteLine("  --quiet, -q       Suppress all output except errors.");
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
        Console.WriteLine("  daily_post        Confirms today's post was published by a cutoff time.");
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
        Console.WriteLine("  VigilanceSentinel C:\\tools\\sentinel --verbose");
        Console.WriteLine("  VigilanceSentinel --quiet");
        Console.WriteLine();
        Console.WriteLine("See samples/ for example configuration files.");
        Console.WriteLine("https://code.hannahvernon.com/hannah-vernon/vigilance-sentinel");
    }
}
