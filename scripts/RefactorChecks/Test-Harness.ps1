[CmdletBinding()]
param([string] $OutputDirectory, [switch] $RunnerOnly, [string] $FormatterPath)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
if (!$OutputDirectory) { $OutputDirectory = Join-Path $root ('.audit/refactor-sql-mvvm/R00/mutation/' + [guid]::NewGuid().ToString('N')) }
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $OutputDirectory) { throw 'Use a new evidence directory.' }
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
& dotnet build (Join-Path $root 'scripts/SqlFormatChecks/SqlFormatChecks.csproj') -c Release -p:NuGetAudit=false -p:UseSharedCompilation=false
if ($LASTEXITCODE -ne 0) { throw 'Harness build failed.' }
$harness = (& dotnet msbuild (Join-Path $root 'scripts/SqlFormatChecks/SqlFormatChecks.csproj') -nologo -p:Configuration=Release -getProperty:TargetPath).Trim()
if ($LASTEXITCODE -ne 0) { throw 'Could not resolve harness.' }
& (Join-Path $PSScriptRoot 'Test-Runner.ps1') -HarnessPath $harness -OutputDirectory (Join-Path $OutputDirectory 'runner')
if ($RunnerOnly) {
    [ordered]@{ Status = 'PASS'; RunnerReport = 'runner/report.json'; FixtureControls = 'NOT_RUN' } |
        ConvertTo-Json -Depth 5 | Set-Content (Join-Path $OutputDirectory 'report.json') -Encoding utf8
    Write-Output "PASS controlled runner checks. Report $OutputDirectory"
    exit 0
}
if (!$FormatterPath) {
    $FormatterPath = (& dotnet msbuild (Join-Path $root 'src/Zea.SqlFormat/Zea.SqlFormat.csproj') -nologo -p:Configuration=Release -getProperty:TargetPath).Trim()
    if ($LASTEXITCODE -ne 0) { throw 'Could not resolve formatter.' }
}
$formatter = (Resolve-Path -LiteralPath $FormatterPath).Path
$original = Join-Path $root 'scripts/SqlFormatChecks/fixtures.json'
$cases = Get-Content -LiteralPath $original -Raw | ConvertFrom-Json
$validReport = Join-Path $OutputDirectory 'valid.json'
& dotnet $harness --formatter $formatter --fixtures $original --report $validReport
if ($LASTEXITCODE -ne 0) { throw 'Unmodified expectations must pass before mutation.' }
$mutated = Join-Path $OutputDirectory 'mutated.json'
$caseId = $cases[0].Id
$cases[0].ExpectedOutput = 'WRONG ' + $cases[0].ExpectedOutput
$cases | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $mutated -Encoding utf8
$mutationReport = Join-Path $OutputDirectory 'mutation-report.json'
& dotnet $harness --formatter $formatter --fixtures $mutated --report $mutationReport
if ($LASTEXITCODE -eq 0) { throw 'A wrong SQL expectation must fail.' }
$report = Get-Content -LiteralPath $mutationReport -Raw | ConvertFrom-Json
$failed = @($report.Cases | Where-Object Status -eq 'FAIL')
if ($failed.Count -ne 1 -or $failed[0].Id -cne $caseId -or $failed[0].Failure -notmatch 'Stdout differs') {
    throw 'Mutation did not fail at the changed SQL assertion.'
}
foreach ($kind in @('empty', 'duplicate')) {
    $path = Join-Path $OutputDirectory ($kind + '-fixtures.json')
    $data = if ($kind -eq 'empty') { '[]' } else { ConvertTo-Json -InputObject @($cases[0], $cases[0]) -Depth 8 }
    Set-Content -LiteralPath $path -Value $data -Encoding utf8
    & dotnet $harness --formatter $formatter --fixtures $path --report (Join-Path $OutputDirectory ($kind + '-report.json'))
    if ($LASTEXITCODE -eq 0) { throw "Invalid $kind fixture set must not pass." }
}
[ordered]@{ Status = 'PASS'; MutationCase = $caseId; ValidReport = $validReport; MutationReport = $mutationReport;
    RunnerReport = 'runner/report.json';
    Controls = @('unmodified fixture set passes', 'wrong SQL fails at changed case', 'empty set fails', 'duplicate IDs fail') } |
    ConvertTo-Json -Depth 5 | Set-Content (Join-Path $OutputDirectory 'report.json') -Encoding utf8
Write-Output "PASS format fixture mutation controls. Report $OutputDirectory"
exit 0
