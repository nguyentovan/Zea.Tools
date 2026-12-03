param(
    [string] $ZeaCoreRoot = (Join-Path $PSScriptRoot '../../../Zea.Core'),
    [string] $Output = (Join-Path $PSScriptRoot '../../artifacts/verification/core-ui-migration/checks')
)

$ErrorActionPreference = 'Stop'
$toolsRoot = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$coreRoot = (Resolve-Path $ZeaCoreRoot).Path
$outputRoot = [IO.Path]::GetFullPath($Output)
New-Item -ItemType Directory -Path $outputRoot -Force | Out-Null
$project = Join-Path $PSScriptRoot 'UiChecks.csproj'
$log = Join-Path $outputRoot 'ui-checks.log'

& dotnet build $project --configuration Release -m:1 '-p:RestoreDisableParallel=true' "-p:ZeaCoreRoot=$coreRoot" 2>&1 |
    Tee-Object -FilePath $log
if ($LASTEXITCODE -ne 0) { throw "UI check build failed with exit code $LASTEXITCODE." }
& dotnet run --project $project --configuration Release --no-build --no-restore "-p:ZeaCoreRoot=$coreRoot" -- $toolsRoot $coreRoot $outputRoot 2>&1 |
    Tee-Object -FilePath $log -Append
if ($LASTEXITCODE -ne 0) { throw "UI checks failed with exit code $LASTEXITCODE." }
