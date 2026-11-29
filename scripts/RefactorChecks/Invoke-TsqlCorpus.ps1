[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $FormatterPath,
    [Parameter(Mandatory)][string] $ReportPath
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$directory = Join-Path $root 'tests/Zea.SqlFormat/tsql'
& dotnet run -c Release --file (Join-Path $directory 'RunTsqlFormatCorpus.cs') -p:NuGetAudit=false -- $FormatterPath --parallelism 1 --report $ReportPath
if ($LASTEXITCODE -ne 0) { throw "T-SQL corpus failed. See $ReportPath." }
$report = Get-Content -LiteralPath $ReportPath -Raw | ConvertFrom-Json
$expected = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
foreach ($line in Get-Content -LiteralPath (Join-Path $directory 'FormatCorpus.expected.tsv')) {
    if ($line.StartsWith('#') -or [string]::IsNullOrWhiteSpace($line)) { continue }
    $id, $signature = $line -split "`t", 2
    $expected.Add($id, $signature)
}
if (!$report.results -or $report.results.Count -eq 0) { throw 'T-SQL corpus returned no results.' }
foreach ($case in $report.results) {
    if ($case.checks_failed.Count -ne 0) { throw "T-SQL checks failed for $($case.case)." }
    $signature = $case.expectation
    if ($case.expectation -eq 'snapshot') {
        $signature = '{0} {1} {2}' -f $case.expectation, $case.exit, $case.stdout_sha256
    }
    [string] $saved = ''
    if (!$expected.Remove($case.case, [ref] $saved) -or $signature -cnotin ($saved -split ' \| ')) {
        throw "T-SQL signature mismatch for $($case.case). Expected [$saved], got [$signature]."
    }
}
if ($expected.Count -ne 0) { throw "Missing $($expected.Count) T-SQL cases." }
Write-Output "PASS $($report.results.Count) T-SQL corpus cases against checked-in expectations."
