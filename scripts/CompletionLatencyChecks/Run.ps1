[CmdletBinding()]
param(
    [string] $OutputDirectory,
    [ValidateRange(7, 30)] [int] $Runs = 7,
    [ValidateRange(1, 30)] [int] $WarmupCycles = 3,
    [ValidateRange(20, 5000)] [int] $TargetMilliseconds = 200,
    [ValidateRange(1, 10000)] [int] $MaximumCycles = 512,
    [string] $PackagesPath,
    [switch] $ValidateOnly
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
Set-StrictMode -Version Latest
$latencyRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$latencyAudit = [IO.Path]::GetFullPath((Join-Path $latencyRoot 'artifacts/performance/sql-completion'))
if (!$OutputDirectory) {
    $OutputDirectory = Join-Path $latencyAudit ('latency-' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
}
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if (![IO.Path]::GetFileName($OutputDirectory).StartsWith('latency-') -or
    [IO.Path]::GetDirectoryName($OutputDirectory) -ne $latencyAudit) {
    throw 'Use a latency-* directory directly under artifacts/performance/sql-completion.'
}
if (Test-Path -LiteralPath $OutputDirectory) { throw 'Use a new output directory for each run.' }
New-Item -ItemType Directory -Path $OutputDirectory | Out-Null
$started = [DateTimeOffset]::UtcNow
if (!$PackagesPath) { $PackagesPath = Join-Path $latencyRoot '../packages' }
$PackagesPath = (Resolve-Path -LiteralPath $PackagesPath).Path
$head = @(& git -C $latencyRoot rev-parse --verify 'HEAD^{commit}')
if ($LASTEXITCODE -ne 0 -or $head.Count -ne 1 -or $head[0] -notmatch '^[0-9a-fA-F]{40}([0-9a-fA-F]{24})?$') { throw 'Cannot resolve measured source HEAD.' }
$dirty = @(& git -C $latencyRoot status --porcelain).Count -ne 0
if ($LASTEXITCODE -ne 0) { throw 'Cannot resolve measured source state.' }
$dotnetVersion = (& dotnet --version).Trim()
if ($LASTEXITCODE -ne 0) { throw 'Cannot resolve .NET SDK version.' }

function Get-LatencyMachine {
    $snapshot = [ordered]@{ Utc = [DateTimeOffset]::UtcNow; LogicalProcessors = [Environment]::ProcessorCount }
    try {
        $snapshot.Processor = @(Get-CimInstance -ClassName Win32_Processor -ErrorAction Stop |
            Select-Object Name, NumberOfCores, NumberOfLogicalProcessors, LoadPercentage)
        $snapshot.Computer = Get-CimInstance -ClassName Win32_ComputerSystem -ErrorAction Stop |
            Select-Object NumberOfProcessors, NumberOfLogicalProcessors, TotalPhysicalMemory
    } catch {
        $snapshot.CimUnavailable = $_.Exception.Message
    }
    try {
        $snapshot.CumulativeCpuProcesses = @(Get-Process | Sort-Object CPU -Descending | Select-Object -First 8 Id, ProcessName, CPU)
        $snapshot.DesktopProcesses = @(Get-Process | Where-Object ProcessName -match '^(Zea\.Tweakr|ssms|dbeaver|Codex)$' | Select-Object Id, ProcessName, CPU)
        $snapshot.ProcessInventoryScope = 'Accessible process namespace. Desktop apps outside the runner sandbox may be absent.'
    } catch {
        $snapshot.ProcessInventoryUnavailable = $_.Exception.Message
    }
    return $snapshot
}

function Get-LatencySources {
    $latencyFiles = @(& git -C $latencyRoot ls-files --cached --others --exclude-standard -- src/Zea.Sql.Core src/Zea.SqlFormat scripts/CompletionLatencyChecks scripts/SqlFormatChecks Directory.Build.props Directory.Build.local.props Directory.Packages.props NuGet.Config global.json)
    if ($LASTEXITCODE -ne 0) { throw 'Cannot enumerate measured build inputs.' }
    if (Test-Path -LiteralPath (Join-Path $latencyRoot 'Directory.Build.local.props') -PathType Leaf) { $latencyFiles += 'Directory.Build.local.props' }
    return @($latencyFiles | Sort-Object -Unique | Where-Object {
        $_ -notmatch '[\\/](bin|obj)[\\/]' -and (Test-Path -LiteralPath (Join-Path $latencyRoot $_) -PathType Leaf)
    } | ForEach-Object {
        [pscustomobject]@{ Path = $_; Sha256 = (Get-FileHash -LiteralPath (Join-Path $latencyRoot $_) -Algorithm SHA256).Hash }
    })
}

function Invoke-LatencyCommand([string] $Id, [string] $Executable, [string[]] $Arguments) {
    $request = Join-Path $OutputDirectory ($Id + '.command.json')
    $result = Join-Path $OutputDirectory ($Id + '.result.json')
    [ordered]@{ Id = $Id; Executable = $Executable; Arguments = $Arguments; WorkingDirectory = $latencyRoot;
        TimeoutSeconds = 1800; Stdout = (Join-Path $OutputDirectory ($Id + '.log'));
        Stderr = (Join-Path $OutputDirectory ($Id + '.stderr.log')); Result = $result } |
        ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $request -Encoding utf8
    & dotnet $latencyHarness --run-command $request | Out-Host
    $helperExit = $LASTEXITCODE
    $observed = Get-Content -LiteralPath $result -Raw | ConvertFrom-Json
    if ($helperExit -ne 0 -or $observed.Status -ne 'PASS') { throw "Owned command $Id failed. See $result." }
}

$latencySources = Get-LatencySources
$latencySources | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'sources-before.json') -Encoding utf8
$latencyPublish = Join-Path $OutputDirectory 'publish'
$latencyArtifacts = Join-Path $OutputDirectory 'build'
$latencyConfig = Join-Path $OutputDirectory 'NuGet.Offline.Config'
$latencyPackages = [Security.SecurityElement]::Escape($PackagesPath)
@"
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources><clear /></packageSources>
  <config><add key="globalPackagesFolder" value="$latencyPackages" /></config>
</configuration>
"@ | Set-Content -LiteralPath $latencyConfig -Encoding utf8
& dotnet build (Join-Path $latencyRoot 'scripts/SqlFormatChecks/SqlFormatChecks.csproj') -c Release -m:1 -nr:false -p:NuGetAudit=false -p:UseSharedCompilation=false "-p:RestoreConfigFile=$latencyConfig" *> (Join-Path $OutputDirectory 'helper-build.log')
if ($LASTEXITCODE -ne 0) { throw 'Owned-process helper build failed. See helper-build.log.' }
$latencyHarness = (& dotnet msbuild (Join-Path $latencyRoot 'scripts/SqlFormatChecks/SqlFormatChecks.csproj') -nologo -p:Configuration=Release -getProperty:TargetPath).Trim()
if ($LASTEXITCODE -ne 0) { throw 'Cannot resolve owned-process helper.' }
$latencyArguments = @(
    'publish', (Join-Path $PSScriptRoot 'CompletionLatencyChecks.csproj'), '--configuration', 'Release',
    '--runtime', 'win-x64', '--self-contained', 'true', '--output', $latencyPublish,
    '--artifacts-path', $latencyArtifacts, "-p:RestoreConfigFile=$latencyConfig",
    '-p:PublishSelfContained=true', '-p:PublishSingleFile=false', '-p:PublishTrimmed=false',
    '-p:PublishReadyToRun=true', '-p:UseSharedCompilation=false', '-p:NuGetAudit=false', '-m:1', '-nodeReuse:false', '--nologo'
)
Invoke-LatencyCommand 'build' 'dotnet' $latencyArguments
$publishedFiles = @(Get-ChildItem -LiteralPath $latencyPublish -Recurse -File | Sort-Object FullName | ForEach-Object {
    [pscustomobject]@{ Path = [IO.Path]::GetRelativePath($latencyPublish, $_.FullName); Sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash }
})
$publishedFiles | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'published-files.json') -Encoding utf8

Get-LatencyMachine | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'machine-before.json') -Encoding utf8
$latencyProgramArguments = @(
    '--output', (Join-Path $OutputDirectory 'results.json'), '--runs', "$Runs", '--warmup-cycles', "$WarmupCycles",
    '--target-ms', "$TargetMilliseconds", '--maximum-cycles', "$MaximumCycles", '--validate-only', $ValidateOnly.IsPresent.ToString()
)
Invoke-LatencyCommand 'run' (Join-Path $latencyPublish 'CompletionLatencyChecks.exe') $latencyProgramArguments
Get-LatencyMachine | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'machine-after.json') -Encoding utf8
$latencySourcesAfter = Get-LatencySources
$latencySourcesAfter | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'sources-after.json') -Encoding utf8
if ((ConvertTo-Json -InputObject $latencySources -Depth 5 -Compress) -cne (ConvertTo-Json -InputObject $latencySourcesAfter -Depth 5 -Compress)) {
    throw 'A measured source changed during the run. Discard these timings and rerun.'
}
$observations = Get-Content -LiteralPath (Join-Path $OutputDirectory 'results.json') -Raw | ConvertFrom-Json
$expectedStatus = if ($ValidateOnly) { 'VALIDATION_ONLY' } else { 'VALIDATED_BASELINE' }
if ($observations.status -ne $expectedStatus -or $observations.validation.Count -ne 4 -or
    (!$ValidateOnly -and $observations.runs.Count -ne 12 * $Runs)) { throw 'The measurement result is incomplete.' }
[ordered]@{ SchemaVersion = 1; Status = $expectedStatus; PerformanceVerdict = 'INCONCLUSIVE'; Complete = $true;
    HeadSha = $head[0]; Dirty = $dirty; StartedUtc = $started; EndedUtc = [DateTimeOffset]::UtcNow;
    DotnetVersion = $dotnetVersion; PowerShellVersion = $PSVersionTable.PSVersion.ToString(); PackagesPath = $PackagesPath;
    SourceBefore = 'sources-before.json'; SourceAfter = 'sources-after.json'; SourceChanged = $false;
    PublishedFiles = 'published-files.json'; Results = 'results.json'; OfflineRestore = $true;
    DesktopActivity = 'Ordinary interactive Windows session and background desktop applications are not isolated. See machine snapshots for observed process identities and CPU load.';
    MissingMetricPrerequisites = @('candidate build and equal-work trunk/head trials', 'engine hotspot profile',
        'key-to-popup timestamps with displayed-result validation', 'startup, settings, shutdown, schema and idle CPU production workloads') } |
    ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'manifest.json') -Encoding utf8
Write-Output "Artifacts saved in $OutputDirectory"
exit 0
