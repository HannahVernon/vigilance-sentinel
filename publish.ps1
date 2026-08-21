<#
.SYNOPSIS
    Publishes Vigilance Sentinel as a self-contained single-file executable.

.DESCRIPTION
    Wraps the dotnet publish invocation used to produce deployable binaries, so
    a developer does not have to remember the flag combination.  Output goes to
    the publish/ folder in the repository root, which is gitignored.

    By default the script runs the test suite first and publishes for the
    current operating system.  The produced binary is self-contained, so the
    target machine does not need a .NET runtime installed.

    This mirrors the Release workflow in .forgejo/workflows/release.yml.

    Trimming is deliberately not used.  IL trimming disables reflection-based
    serialization, and both the site config and the state files are bound with
    System.Text.Json reflection.  A trimmed build compiles with IL2026 warnings
    and then throws on startup:

        System.InvalidOperationException: Reflection-based serialization has
        been disabled for this application.

    Enabling it would require a JsonSerializerContext source generator for
    SiteConfig and SiteState.  Until that exists, do not add PublishTrimmed
    here or in the release workflow.

.PARAMETER Runtime
    Runtime identifier to publish for: win-x64, linux-x64, linux-arm64,
    osx-x64, osx-arm64, or all.  Defaults to the current operating system.

.PARAMETER Configuration
    Build configuration.  Defaults to Release.

.PARAMETER OutputPath
    Root output folder.  Defaults to publish/ in the repository root.  Each
    runtime is published into its own subfolder.

.PARAMETER SkipTests
    Skip the test run.  Tests run first by default so a failing build does not
    produce an artifact.

.PARAMETER Clean
    Delete the output folder before publishing, so nothing stale is left behind
    from an earlier run.

.EXAMPLE
    .\publish.ps1

    Runs the tests, then publishes for the current operating system to
    publish/win-x64 (on Windows).

.EXAMPLE
    .\publish.ps1 -Runtime all -Clean

    Removes the output folder, then publishes for every supported runtime.

.EXAMPLE
    .\publish.ps1 -Runtime linux-x64 -SkipTests

    Publishes for Linux without running the tests first.

.NOTES
    The publish/ folder is gitignored.  Nothing this script writes is intended
    to be committed.
#>
[CmdletBinding()]
param (
    [ValidateSet('win-x64', 'linux-x64', 'linux-arm64', 'osx-x64', 'osx-arm64', 'all')]
    [string] $Runtime,

    [ValidateSet('Release', 'Debug')]
    [string] $Configuration = 'Release',

    [string] $OutputPath,

    [switch] $SkipTests,

    [switch] $Clean
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$project = Join-Path $repoRoot 'src\VigilanceSentinel\VigilanceSentinel.csproj'

if (-not (Test-Path $project)) {
    throw "Project not found at $project.  Run this script from the repository root."
}

if (-not $OutputPath) {
    $OutputPath = Join-Path $repoRoot 'publish'
}

# Default to the operating system this script is running on.
if (-not $Runtime) {
    if ($IsLinux) {
        $Runtime = 'linux-x64'
    }
    elseif ($IsMacOS) {
        $Runtime = 'osx-x64'
    }
    else {
        $Runtime = 'win-x64'
    }
}

$runtimeList = if ($Runtime -eq 'all') {
    @('win-x64', 'linux-x64', 'linux-arm64', 'osx-x64', 'osx-arm64')
}
else {
    @($Runtime)
}

# Read the version so the console output names what was built.
$version = 'unknown'
$versionMatch = Select-String -Path $project -Pattern '<Version>(.*?)</Version>' | Select-Object -First 1
if ($versionMatch) {
    $version = $versionMatch.Matches[0].Groups[1].Value
}

Write-Host ''
Write-Host "Vigilance Sentinel publish" -ForegroundColor Cyan
Write-Host ('-' * 50)
Write-Host "  Version       : $version"
Write-Host "  Configuration : $Configuration"
Write-Host "  Runtimes      : $($runtimeList -join ', ')"
Write-Host "  Output        : $OutputPath"
Write-Host ''

if ($Clean -and (Test-Path $OutputPath)) {
    Write-Host "Cleaning $OutputPath" -ForegroundColor Yellow
    Remove-Item $OutputPath -Recurse -Force
}

if (-not $SkipTests) {
    Write-Host "Running tests..." -ForegroundColor Cyan
    dotnet test $repoRoot --configuration $Configuration --nologo

    if ($LASTEXITCODE -ne 0) {
        throw "Tests failed with exit code $LASTEXITCODE.  Nothing was published."
    }

    Write-Host ''
}

$published = New-Object System.Collections.ArrayList

foreach ($rid in $runtimeList) {
    $target = Join-Path $OutputPath $rid

    Write-Host "Publishing $rid..." -ForegroundColor Cyan

    $publishArgs = @(
        'publish'
        $project
        '--configuration', $Configuration
        '--runtime', $rid
        '--self-contained', 'true'
        '-p:PublishSingleFile=true'
        '--output', $target
        '--nologo'
    )

    dotnet @publishArgs

    if ($LASTEXITCODE -ne 0) {
        throw "Publish failed for $rid with exit code $LASTEXITCODE."
    }

    $exeName = if ($rid -like 'win-*') { 'VigilanceSentinel.exe' } else { 'VigilanceSentinel' }
    $exePath = Join-Path $target $exeName

    if (Test-Path $exePath) {
        $sizeMb = [math]::Round((Get-Item $exePath).Length / 1MB, 1)
        [void] $published.Add([pscustomobject] @{
            Runtime = $rid
            Path    = $exePath
            SizeMB  = $sizeMb
        })
    }
    else {
        Write-Warning "Expected executable not found at $exePath"
    }

    Write-Host ''
}

Write-Host ('-' * 50)
Write-Host "Published:" -ForegroundColor Green

foreach ($item in $published) {
    Write-Host ("  {0,-14} {1,6} MB  {2}" -f $item.Runtime, $item.SizeMB, $item.Path)
}

Write-Host ''
Write-Host "Next steps:" -ForegroundColor Cyan
Write-Host "  1. Copy the executable to the target machine's install folder."
Write-Host "  2. Ensure a sites/*.json config exists next to it."
Write-Host "  3. Run it once with --verbose to confirm every check reports."
Write-Host "     See SETUP-GUIDE.md for scheduled task and permission setup."
Write-Host ''
