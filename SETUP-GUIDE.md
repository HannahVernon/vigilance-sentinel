# Setup Guide

This guide covers installing Vigilance Sentinel as a scheduled task on Windows or a cron job on Linux, including service account creation and file system permissions.

## Windows Setup

### 1. Create a dedicated service account

Using a dedicated local account isolates the SMTP credentials in the config files from other services on the machine.  Avoid using `NETWORK SERVICE`, which is a shared identity; any other service running as `NETWORK SERVICE` would be able to read your config files.

Open an elevated PowerShell prompt:

```powershell
$password = Read-Host -AsSecureString -Prompt "Enter password for svc-sentinel"
New-LocalUser -Name "svc-sentinel" `
    -Password $password `
    -Description "Vigilance Sentinel monitoring service" `
    -PasswordNeverExpires `
    -UserMayNotChangePassword

# Grant "Log on as a batch job" so Task Scheduler can run the task.
# This requires the local security policy (secpol.msc) or ntrights.exe.
# The simplest approach is to add the user to the task manually (see
# step 3), which automatically grants the right when you save the task.
```

The account does not need:

- Interactive logon rights
- Membership in any groups (the default `Users` group is fine)
- Network access to other machines (unless your SMTP relay requires Windows authentication)

### 2. Publish the application

```powershell
dotnet publish src\VigilanceSentinel\VigilanceSentinel.csproj `
    --configuration Release `
    --runtime win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -o C:\tools\vigilance-sentinel
```

Create the directory structure and copy a site config:

```powershell
New-Item -ItemType Directory -Path C:\tools\vigilance-sentinel\sites -Force
New-Item -ItemType Directory -Path C:\tools\vigilance-sentinel\state -Force
New-Item -ItemType Directory -Path C:\tools\vigilance-sentinel\logs -Force

Copy-Item samples\example-site.json C:\tools\vigilance-sentinel\sites\my-site.json
```

Edit `C:\tools\vigilance-sentinel\sites\my-site.json` with your site's URLs, SMTP settings, and alert thresholds.

### 3. Set file system permissions

Remove inherited permissions and grant access only to the service account and administrators:

```powershell
# Remove inheritance and clear existing ACEs
icacls "C:\tools\vigilance-sentinel" /inheritance:r

# Administrators get full control (recursive)
icacls "C:\tools\vigilance-sentinel" /grant:r "BUILTIN\Administrators:(OI)(CI)F"

# Service account: read + execute on root (for the exe and lock file)
icacls "C:\tools\vigilance-sentinel" /grant:r "svc-sentinel:(OI)(CI)RX"

# Service account: modify on state/ and logs/ (read, write, create, delete)
icacls "C:\tools\vigilance-sentinel\state" /grant:r "svc-sentinel:(OI)(CI)M"
icacls "C:\tools\vigilance-sentinel\logs" /grant:r "svc-sentinel:(OI)(CI)M"

# Service account: read-only on sites/ (config files contain SMTP credentials)
icacls "C:\tools\vigilance-sentinel\sites" /grant:r "svc-sentinel:(OI)(CI)R"
```

The lock file (`.vigilance-sentinel.lock`) is created in the root directory.  The `RX` permission on the root is sufficient because `DeleteOnClose` handles cleanup; if the lock file is orphaned, the service account can overwrite it on next run.

**Why not NETWORK SERVICE?**  `NT AUTHORITY\NETWORK SERVICE` is a shared identity.  Every Windows service configured to run as `NETWORK SERVICE` shares the same security token.  If any other service on the machine is compromised, the attacker inherits access to your SMTP credentials.  A dedicated local account limits the exposure to Vigilance Sentinel alone.

### 4. Create the scheduled task

Open Task Scheduler (`taskschd.msc`) or use PowerShell:

```powershell
$action = New-ScheduledTaskAction `
    -Execute "C:\tools\vigilance-sentinel\VigilanceSentinel.exe" `
    -WorkingDirectory "C:\tools\vigilance-sentinel"

$trigger = New-ScheduledTaskTrigger `
    -Once `
    -At (Get-Date) `
    -RepetitionInterval (New-TimeSpan -Minutes 5) `
    -RepetitionDuration ([System.TimeSpan]::MaxValue)

$principal = New-ScheduledTaskPrincipal `
    -UserId "svc-sentinel" `
    -LogonType ServiceAccount `
    -RunLevel Limited

$settings = New-ScheduledTaskSettingsSet `
    -StartWhenAvailable `
    -DontStopOnIdleEnd `
    -ExecutionTimeLimit (New-TimeSpan -Minutes 10) `
    -MultipleInstances IgnoreNew

Register-ScheduledTask `
    -TaskName "Vigilance Sentinel" `
    -Action $action `
    -Trigger $trigger `
    -Principal $principal `
    -Settings $settings `
    -Description "Site monitoring: health checks, SSL expiry, wp-cron trigger, daily post verification"
```

You will be prompted for the `svc-sentinel` password.  This also automatically grants the account the "Log on as a batch job" right.

### 5. Verify

Run the task manually from Task Scheduler or PowerShell:

```powershell
Start-ScheduledTask -TaskName "Vigilance Sentinel"
```

Check the output:

```powershell
# View the most recent log file
Get-Content C:\tools\vigilance-sentinel\logs\*.log | Select-Object -Last 20

# Or run interactively with verbose output
C:\tools\vigilance-sentinel\VigilanceSentinel.exe --verbose
```

### Alternative: Local System

If creating a dedicated account is not practical, `NT AUTHORITY\SYSTEM` is acceptable.  SYSTEM has broad access to the machine already, so granting it access to the config directory does not meaningfully expand the attack surface.  Replace `svc-sentinel` with `SYSTEM` in the ACL commands and use `-UserId "SYSTEM"` in the scheduled task principal.

---

## Linux Setup

### 1. Create a dedicated service account

```sh
sudo useradd --system --no-create-home --shell /usr/sbin/nologin svc-sentinel
```

### 2. Publish the application

```sh
dotnet publish src/VigilanceSentinel/VigilanceSentinel.csproj \
    --configuration Release \
    --runtime linux-x64 \
    --self-contained true \
    -p:PublishSingleFile=true \
    -o /opt/vigilance-sentinel
```

Create the directory structure:

```sh
sudo mkdir -p /opt/vigilance-sentinel/{sites,state,logs}
sudo cp samples/example-site.json /opt/vigilance-sentinel/sites/my-site.json
```

Edit `/opt/vigilance-sentinel/sites/my-site.json` with your configuration.

### 3. Set file system permissions

```sh
# Ownership: root owns the install, service account owns writable dirs
sudo chown -R root:root /opt/vigilance-sentinel
sudo chown -R svc-sentinel:svc-sentinel /opt/vigilance-sentinel/state
sudo chown -R svc-sentinel:svc-sentinel /opt/vigilance-sentinel/logs

# Permissions: restrict access
sudo chmod 755 /opt/vigilance-sentinel
sudo chmod 755 /opt/vigilance-sentinel/VigilanceSentinel
sudo chmod 750 /opt/vigilance-sentinel/sites
sudo chgrp svc-sentinel /opt/vigilance-sentinel/sites
sudo chmod 640 /opt/vigilance-sentinel/sites/*.json
sudo chgrp svc-sentinel /opt/vigilance-sentinel/sites/*.json
sudo chmod 700 /opt/vigilance-sentinel/state
sudo chmod 700 /opt/vigilance-sentinel/logs
```

The service account can read the configs (group read) and write to `state/` and `logs/`, but other users cannot access the SMTP credentials.

### 4. Create the cron job

```sh
sudo crontab -u svc-sentinel -e
```

Add:

```
*/5 * * * * /opt/vigilance-sentinel/VigilanceSentinel /opt/vigilance-sentinel --quiet
```

The `--quiet` flag suppresses stdout so cron does not generate mail on every successful run.  Errors still go to stderr and will be captured by cron's default mail behavior.

### 5. Verify

```sh
sudo -u svc-sentinel /opt/vigilance-sentinel/VigilanceSentinel /opt/vigilance-sentinel --verbose
```

---

## Service Account Comparison

Account | Isolation | Credential exposure | Complexity
--------|-----------|--------------------|-----------
Dedicated local user (`svc-sentinel`) | High | Only this service can read configs | Create user, set password
Local System (`SYSTEM` / `root`) | Low | Any SYSTEM/root process can read configs | No setup needed
NETWORK SERVICE | Low | Any NETWORK SERVICE process can read configs | No setup needed
gMSA (domain environments) | High | Unique machine-managed identity | Requires Active Directory
