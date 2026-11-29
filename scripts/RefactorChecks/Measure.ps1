[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $BaselineDirectory,
    [Parameter(Mandatory)][string] $CandidateDirectory,
    [ValidateRange(7, 30)][int] $Runs = 7,
    [ValidateRange(1, 5)][int] $Warmup = 1,
    [string] $FixturesPath,
    [string] $OutputDirectory
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
Set-StrictMode -Version Latest
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$BaselineDirectory = (Resolve-Path -LiteralPath $BaselineDirectory).Path
$CandidateDirectory = (Resolve-Path -LiteralPath $CandidateDirectory).Path
if ($BaselineDirectory -eq $CandidateDirectory) { throw 'Baseline and candidate must be separate captures.' }
if (!$OutputDirectory) { $OutputDirectory = Join-Path $root ('.audit/refactor-sql-mvvm/R00/perf/' + [guid]::NewGuid().ToString('N')) }
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $OutputDirectory) { throw 'Use a new measurement directory.' }
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
if (!$FixturesPath) { $FixturesPath = Join-Path $root 'scripts/SqlFormatChecks/fixtures.json' }
$FixturesPath = (Resolve-Path -LiteralPath $FixturesPath).Path
$fixtureHash = (Get-FileHash -LiteralPath $FixturesPath -Algorithm SHA256).Hash

function Read-Capture([string] $Directory) {
    $manifest = Get-Content -LiteralPath (Join-Path $Directory 'manifest.json') -Raw | ConvertFrom-Json
    if ($manifest.SchemaVersion -ne 1 -or $manifest.Configuration -ne 'Release' -or $manifest.Files.Count -eq 0) {
        throw 'Unsupported or empty capture manifest.'
    }
    foreach ($entry in $manifest.Files) {
        $path = [IO.Path]::GetFullPath((Join-Path $Directory $entry.Path))
        if (!$path.StartsWith($Directory + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
            throw 'Capture file escapes its directory.'
        }
        if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -cne $entry.Sha256) { throw "Capture hash mismatch for $($entry.Path)." }
    }
    $formatter = [IO.Path]::GetFullPath((Join-Path $Directory $manifest.Formatter))
    if (!$formatter.StartsWith($Directory + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Formatter escapes capture directory.' }
    $capturedPaths = @($manifest.Files | ForEach-Object { [IO.Path]::GetFullPath((Join-Path $Directory $_.Path)) })
    if ($formatter -notin $capturedPaths) { throw 'Formatter is absent from the capture file manifest.' }
    [pscustomobject]@{ Directory = $Directory; Manifest = $manifest; Formatter = $formatter }
}

function Get-Median([double[]] $Values) {
    $ordered = @($Values | Sort-Object)
    $middle = [int][Math]::Floor($ordered.Count / 2)
    if ($ordered.Count % 2) { return $ordered[$middle] }
    ($ordered[$middle - 1] + $ordered[$middle]) / 2
}

$baseline = Read-Capture $BaselineDirectory
$candidate = Read-Capture $CandidateDirectory
if ($baseline.Manifest.DotnetVersion -cne $candidate.Manifest.DotnetVersion) { throw 'Captures use different .NET SDK versions.' }
& dotnet build (Join-Path $root 'scripts/SqlFormatChecks/SqlFormatChecks.csproj') -c Release -p:NuGetAudit=false -p:UseSharedCompilation=false *> (Join-Path $OutputDirectory 'harness-build.log')
if ($LASTEXITCODE -ne 0) { throw 'Could not build format observation harness.' }
$harness = (& dotnet msbuild (Join-Path $root 'scripts/SqlFormatChecks/SqlFormatChecks.csproj') -nologo -p:Configuration=Release -getProperty:TargetPath).Trim()
if ($LASTEXITCODE -ne 0) { throw 'Could not resolve observation harness.' }
$observations = [Collections.Generic.List[object]]::new()
$baselineProof = $null
for ($trial = -$Warmup; $trial -lt $Runs; $trial++) {
    $order = if ($trial -lt 0 -or $trial % 2 -eq 0) { @('baseline', 'candidate') } else { @('candidate', 'baseline') }
    foreach ($side in $order) {
        $capture = if ($side -eq 'baseline') { $baseline } else { $candidate }
        $name = "$side-$trial"
        $reportPath = Join-Path $OutputDirectory ($name + '.json')
        & dotnet $harness --formatter $capture.Formatter --fixtures $FixturesPath --report $reportPath *> (Join-Path $OutputDirectory ($name + '.log'))
        if ($LASTEXITCODE -ne 0) { throw "Fixture validation failed for $name. No timing verdict is valid." }
        $report = Get-Content -LiteralPath $reportPath -Raw | ConvertFrom-Json
        if ($report.Status -ne 'PASS' -or $report.CompletedCases -ne $report.ExpectedCases -or $report.ExpectedCases -eq 0) { throw "Incomplete validation for $name." }
        if (@($report.Cases | Where-Object ExitCode -eq 0).Count -eq 0) { throw 'No successful formatting cases were measured.' }
        $proof = @($report.Cases | ForEach-Object { "$($_.Id)|$($_.ExitCode)|$($_.OutputBytes)|$($_.OutputSha256)|$($_.Idempotent)" }) -join "`n"
        if ($null -eq $baselineProof) { $baselineProof = $proof }
        if ($proof -cne $baselineProof) { throw 'Compared work differs in results, counts or checksum.' }
        if ($trial -ge 0) {
            foreach ($case in $report.Cases | Where-Object ExitCode -eq 0) {
                $observations.Add([pscustomobject]@{ Side = $side; Trial = $trial; Case = $case.Id; Milliseconds = $case.ElapsedMilliseconds })
            }
        }
    }
}
$sameSource = (ConvertTo-Json -InputObject $baseline.Manifest.SourceFiles -Depth 5 -Compress) -ceq (ConvertTo-Json -InputObject $candidate.Manifest.SourceFiles -Depth 5 -Compress)
$comparisons = @($observations | Group-Object Case | ForEach-Object {
    $before = @($_.Group | Where-Object Side -eq 'baseline' | ForEach-Object Milliseconds)
    $after = @($_.Group | Where-Object Side -eq 'candidate' | ForEach-Object Milliseconds)
    if ($before.Count -ne $Runs -or $after.Count -ne $Runs) { throw 'A measured case is missing trial samples.' }
    $b = Get-Median $before
    $h = Get-Median $after
    $spread = [Math]::Max((($before | Measure-Object -Maximum).Maximum - ($before | Measure-Object -Minimum).Minimum), (($after | Measure-Object -Maximum).Maximum - ($after | Measure-Object -Minimum).Minimum))
    $delta = $h - $b
    $budget = [Math]::Max(0.2 * $b, 25)
    $status = if ($sameSource -or [Math]::Abs($delta) -le $spread) { 'INCONCLUSIVE' } elseif ($delta -gt $budget) { 'FAIL' } else { 'PASS' }
    [pscustomobject]@{ Case = $_.Name; Unit = 'milliseconds per cold executable invocation'; BaselineMedian = $b; CandidateMedian = $h;
        BaselineSamples = $before; CandidateSamples = $after; TrialSpread = $spread; AllowedIncrease = $budget; Status = $status }
})
if ($comparisons.Count -eq 0) { throw 'No timing comparisons were produced.' }
Read-Capture $BaselineDirectory | Out-Null
Read-Capture $CandidateDirectory | Out-Null
if ((Get-FileHash -LiteralPath $FixturesPath -Algorithm SHA256).Hash -cne $fixtureHash) { throw 'Fixtures changed during measurement.' }
$status = if (@($comparisons | Where-Object Status -eq 'FAIL').Count) { 'FAIL' } elseif (@($comparisons | Where-Object Status -eq 'INCONCLUSIVE').Count) { 'INCONCLUSIVE' } else { 'PASS' }
[ordered]@{ SchemaVersion = 1; Status = $status; RunsPerSide = $Runs; WarmupPerSide = $Warmup; SameProductionSource = $sameSource;
    Baseline = $baseline.Manifest; Candidate = $candidate.Manifest; FixturesSha256 = $fixtureHash; Comparisons = $comparisons;
    Limiter = 'Not profiled. This is a cold-process calibration, not evidence of an engine or UI speedup.';
    MissingMetrics = @('engine API', 'allocations', 'input-to-popup', 'startup-to-ready', 'settings apply', 'shutdown', 'schema refresh', 'idle CPU') } |
    ConvertTo-Json -Depth 12 | Set-Content (Join-Path $OutputDirectory 'report.json') -Encoding utf8
Write-Output "$status cold formatter calibration. Report $OutputDirectory"
if ($status -eq 'FAIL') { exit 1 }
if ($status -eq 'INCONCLUSIVE') { exit 2 }
exit 0
