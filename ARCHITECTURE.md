# Architecture

## Overview

Vigilance Sentinel is a .NET 8+ console application that runs as a scheduled task to monitor one or more web sites.  It performs health checks, triggers WordPress cron jobs, monitors SSL certificate expiry, and sends email alerts when problems are detected.

## Directory Layout

```
vigilance-sentinel/
  VigilanceSentinel.exe          Single-file executable
  sites/                         Per-site JSON configuration files
    sqlserverscience.json
    other-site.json
  state/                         Per-site state files (auto-created)
    sqlserverscience.state.json
  logs/                          Per-site daily log files (auto-created)
    sqlserverscience-2026-06-03.log
  samples/                       Example configuration files
    example-site.json
```

## Source Layout

```
src/
  VigilanceSentinel/
    Program.cs                   Entry point, config discovery, orchestration
    Models/
      SiteConfig.cs              Configuration deserialization models
      SiteState.cs               State persistence models
      CheckResult.cs             Result of a single check
    Services/
      SiteChecker.cs             Orchestrates all checks for one site
      HealthChecker.cs           HTTP health checks (internal + external)
      SslChecker.cs              TLS certificate expiry inspection
      CronTrigger.cs             WordPress wp-cron.php trigger
      AlertService.cs            Email alerting with cooldown and recovery
      StateService.cs            State file read/write with atomic save
      LogService.cs              Structured file logging with retention
tests/
  VigilanceSentinel.Tests/       Unit tests (xUnit)
```

## Execution Flow

1. **Startup** - determine base directory (from CLI arg or executable location)
2. **Lock** - acquire exclusive file lock to prevent overlapping runs
3. **Discover** - find all `*.json` files in `sites/` directory
4. **For each site:**
   a. Load configuration from JSON
   b. Load state from `state/{siteName}.state.json`
   c. Run checks: wp-cron trigger, internal health, external health, SSL expiry
   d. Log each check result to `logs/{siteName}-{date}.log`
   e. Evaluate alert conditions (consecutive failures, cooldown, recovery)
   f. Send email alerts if thresholds are met
   g. Save updated state (atomic write via temp file + rename)
   h. Purge log files older than retention period
5. **Exit** - return exit code (0=ok, 1=site failures, 2=app error)

## Key Design Decisions

**Zero external dependencies.**  All functionality uses built-in .NET libraries: `System.Text.Json` for config/state, `System.Net.Http` for health checks, `System.Net.Security` for TLS inspection, `System.Net.Mail` for SMTP.  This minimizes supply chain risk.

**Scheduled task, not a service.**  The application exits after each run.  State is persisted to JSON files between runs.  This simplifies deployment and avoids Windows Service or systemd management.

**Single-instance lock.**  A file lock (`FileShare.None`) prevents overlapping runs if a previous execution takes longer than the schedule interval.

**Per-check alert state.**  Each check type (wp_cron, internal_health, external_health, ssl_expiry) tracks its own consecutive failure count and cooldown independently.  This prevents an SSL warning from suppressing a health check alert.

**Atomic state writes.**  State files are written to a temp file first, then renamed.  This prevents corruption if the process is interrupted during a write.

## Dependencies

**Runtime:** .NET 8.0 or later

**NuGet packages:** None (zero external dependencies)

**Test dependencies:** xUnit, Microsoft.NET.Test.Sdk (test project only)
