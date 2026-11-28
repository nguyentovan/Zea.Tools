[CmdletBinding()]
param(
    [string] $OutputDirectory,
    [ValidateRange(5, 30)] [int] $Runs = 7,
    [ValidateRange(1, 30)] [int] $WarmupCycles = 3,
    [ValidateRange(20, 5000)] [int] $TargetMilliseconds = 200,
    [ValidateRange(1, 10000)] [int] $MaximumCycles = 512
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$latencyRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$latencyAudit = [IO.Path]::GetFullPath((Join-Path $latencyRoot '.audit/sql-completion'))
if (!$OutputDirectory) {
    $OutputDirectory = Join-Path $latencyAudit ('latency-' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
}
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if (![IO.Path]::GetFileName($OutputDirectory).StartsWith('latency-') -or
    [IO.Path]::GetDirectoryName($OutputDirectory) -ne $latencyAudit) {
    throw 'Use a latency-* directory directly under .audit/sql-completion.'
}
if (Test-Path -LiteralPath $OutputDirectory) { throw 'Use a new output directory for each run.' }
New-Item -ItemType Directory -Path $OutputDirectory | Out-Null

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
    return $snapshot
}

function Get-LatencySources {
    $latencyFiles = @(Get-ChildItem -LiteralPath (Join-Path $latencyRoot 'src/Zea.SqlFormat/Completion') -File -Filter '*.cs') +
        @(Get-ChildItem -LiteralPath $PSScriptRoot -File)
    return @($latencyFiles | Sort-Object FullName | ForEach-Object {
        [pscustomobject]@{ Path = [IO.Path]::GetRelativePath($latencyRoot, $_.FullName); Sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash }
    })
}

$latencySources = Get-LatencySources
$latencySources | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'sources-before.json') -Encoding utf8
$latencyPublish = Join-Path $OutputDirectory 'publish'
$latencyArtifacts = Join-Path $OutputDirectory 'build'
$latencyConfig = Join-Path $OutputDirectory 'NuGet.Offline.Config'
$latencyPackages = [Security.SecurityElement]::Escape([IO.Path]::GetFullPath((Join-Path $latencyRoot '../packages')))
@"
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources><clear /></packageSources>
  <config><add key="globalPackagesFolder" value="$latencyPackages" /></config>
</configuration>
"@ | Set-Content -LiteralPath $latencyConfig -Encoding utf8
$latencyArguments = @(
    'publish', (Join-Path $PSScriptRoot 'CompletionLatencyChecks.csproj'), '--configuration', 'Release',
    '--runtime', 'win-x64', '--self-contained', 'true', '--output', $latencyPublish,
    '--artifacts-path', $latencyArtifacts, "-p:RestoreConfigFile=$latencyConfig",
    '-p:PublishSelfContained=true', '-p:PublishSingleFile=false', '-p:PublishTrimmed=false',
    '-p:PublishReadyToRun=true', '-p:NuGetAudit=false', '-m:1', '-nodeReuse:false', '--nologo'
)
@{ Executable = 'dotnet'; Arguments = $latencyArguments; OfflineRestore = $true } |
    ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'build-command.json') -Encoding utf8
& dotnet @latencyArguments 2>&1 | Tee-Object -FilePath (Join-Path $OutputDirectory 'build.log')
if ($LASTEXITCODE -ne 0) { throw "Release publish failed with exit code $LASTEXITCODE. See build.log." }

Get-LatencyMachine | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'machine-before.json') -Encoding utf8
$latencyProgramArguments = @(
    '--output', (Join-Path $OutputDirectory 'results.json'), '--runs', "$Runs", '--warmup-cycles', "$WarmupCycles",
    '--target-ms', "$TargetMilliseconds", '--maximum-cycles', "$MaximumCycles"
)
& (Join-Path $latencyPublish 'CompletionLatencyChecks.exe') @latencyProgramArguments 2>&1 |
    Tee-Object -FilePath (Join-Path $OutputDirectory 'run.log')
$latencyExit = $LASTEXITCODE
Get-LatencyMachine | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'machine-after.json') -Encoding utf8
$latencySourcesAfter = Get-LatencySources
$latencySourcesAfter | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'sources-after.json') -Encoding utf8
if (($latencySources | ConvertTo-Json -Depth 5 -Compress) -ne ($latencySourcesAfter | ConvertTo-Json -Depth 5 -Compress)) {
    throw 'A measured source changed during the run. Discard these timings and rerun.'
}
if ($latencyExit -ne 0) { throw "Completion measurement failed with exit code $latencyExit. See results.json and run.log." }
Write-Output "Artifacts saved in $OutputDirectory"
