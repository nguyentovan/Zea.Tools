[CmdletBinding()]
param(
    [ValidateSet('core', 'integration', 'runtime', 'all')][string] $Group = 'all',
    [ValidateSet('Release')][string] $Configuration = 'Release',
    [string[]] $Check,
    [string] $OutputDirectory,
    [string] $PythonPath,
    [string] $FixturesPath
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
Set-StrictMode -Version Latest
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
if (!$OutputDirectory) {
    $OutputDirectory = Join-Path $root ('.audit/refactor-sql-mvvm/R00/unit/' + [guid]::NewGuid().ToString('N'))
}
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $OutputDirectory) { throw 'Use a new output directory.' }
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
trap {
    $failure = [ordered]@{ SchemaVersion = 1; Status = 'FAIL'; Complete = $true; HarnessError = $_.Exception.Message }
    $failure | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $OutputDirectory 'harness-error.json') -Encoding utf8
    Write-Error -Message $_.Exception.Message -ErrorAction Continue
    exit 1
}
if (!$PythonPath -and (Test-Path (Join-Path $root '.audit/refactor-sql-mvvm/python'))) {
    $PythonPath = Join-Path $root '.audit/refactor-sql-mvvm/python'
}
if ($PythonPath) { $PythonPath = [IO.Path]::GetFullPath($PythonPath) }
if (!$FixturesPath) { $FixturesPath = Join-Path $root 'scripts/SqlFormatChecks/fixtures.json' }
$FixturesPath = [IO.Path]::GetFullPath($FixturesPath)
$pwsh = (Get-Process -Id $PID).Path

function Invoke-Captured {
    param([string] $Id, [string] $Executable, [string[]] $Arguments, [int] $TimeoutSeconds = 1800)
    if ($Executable -eq $pwsh) {
        if ($Arguments.Count -lt 3 -or $Arguments[0] -ne '-NoProfile' -or $Arguments[1] -ne '-File') { throw 'PowerShell checks require a literal script path.' }
        $scriptRequest = Join-Path $OutputDirectory ($Id + '.script.json')
        $parameters = [ordered]@{}
        for ($index = 3; $index -lt $Arguments.Count; $index += 2) {
            if ($index + 1 -ge $Arguments.Count -or !$Arguments[$index].StartsWith('-')) { throw 'PowerShell checks require named value parameters.' }
            $parameters.Add($Arguments[$index].TrimStart('-'), $Arguments[$index + 1])
        }
        [ordered]@{ Script = (Join-Path $root $Arguments[2]); Parameters = $parameters } |
            ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $scriptRequest -Encoding utf8
        $Arguments = @('-NoProfile', '-File', (Join-Path $PSScriptRoot 'Invoke-PowerShellCheck.ps1'), '-RequestPath', $scriptRequest)
    }
    $request = Join-Path $OutputDirectory ($Id + '.command.json')
    $resultPath = Join-Path $OutputDirectory ($Id + '.result.json')
    [ordered]@{ Id = $Id; Executable = $Executable; Arguments = $Arguments; WorkingDirectory = $root;
        TimeoutSeconds = $TimeoutSeconds; Stdout = (Join-Path $OutputDirectory ($Id + '.stdout.log'));
        Stderr = (Join-Path $OutputDirectory ($Id + '.stderr.log')); Result = $resultPath } |
        ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $request -Encoding utf8
    & dotnet $harness --run-command $request | Out-Host
    $helperExit = $LASTEXITCODE
    if (!(Test-Path -LiteralPath $resultPath -PathType Leaf)) { throw "Process helper produced no result for $Id." }
    $result = Get-Content -LiteralPath $resultPath -Raw | ConvertFrom-Json
    if ($helperExit -ne 0 -and $result.Status -eq 'PASS') { throw "Process helper failed after reporting success for $Id." }
    $result
}

function Get-SourceSnapshot {
    $files = @(& git -C $root ls-files --cached --others --exclude-standard)
    if ($LASTEXITCODE -ne 0) { throw 'Cannot fingerprint repository files.' }
    if (Test-Path -LiteralPath (Join-Path $root 'Directory.Build.local.props') -PathType Leaf) { $files += 'Directory.Build.local.props' }
    foreach ($relative in @('tests/Zea.SqlFormat', 'tests/Zea.SqlLogConvert', 'tests/Zea.SqlIntegration', 'tests/Zea.Tweakr')) {
        $directory = Join-Path $root $relative
        if (Test-Path -LiteralPath $directory) {
            $pending = [Collections.Generic.Stack[string]]::new()
            $pending.Push($directory)
            while ($pending.Count) {
                foreach ($entry in Get-ChildItem -LiteralPath $pending.Pop()) {
                    if ($entry.PSIsContainer) {
                        if ($entry.Name -notin @('bin', 'obj') -and !($entry.Attributes -band [IO.FileAttributes]::ReparsePoint)) { $pending.Push($entry.FullName) }
                    }
                    else { $files += [IO.Path]::GetRelativePath($root, $entry.FullName) }
                }
            }
        }
    }
    @($files | Sort-Object -Unique | Where-Object {
        $_ -notmatch '[\\/](bin|obj)[\\/]' -and (Test-Path -LiteralPath (Join-Path $root $_) -PathType Leaf)
    } | ForEach-Object {
        [pscustomobject]@{ Path = $_; Sha256 = (Get-FileHash -LiteralPath (Join-Path $root $_) -Algorithm SHA256).Hash }
    })
}

function New-Check {
    param([string] $Id, [string] $Membership, [string] $Executable, [string[]] $Arguments,
        [string[]] $Required = @(), [string[]] $DependsOn = @('solution-build'), [bool] $Oracle = $false)
    [pscustomobject]@{ Id = $Id; Group = $Membership; Executable = $Executable; Arguments = $Arguments;
        Required = $Required; DependsOn = $DependsOn; Oracle = $Oracle }
}

$sha = (& git -C $root rev-parse --verify HEAD).Trim()
if ($LASTEXITCODE -ne 0 -or $sha -notmatch '^[0-9a-fA-F]{40}([0-9a-fA-F]{24})?$') { throw 'Cannot resolve repository HEAD.' }
$dirty = @(& git -C $root status --porcelain).Count -ne 0
if ($LASTEXITCODE -ne 0) { throw 'Cannot resolve repository state.' }
$before = @(Get-SourceSnapshot)
$before | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $OutputDirectory 'source-before.json') -Encoding utf8
& dotnet build (Join-Path $root 'scripts/SqlFormatChecks/SqlFormatChecks.csproj') -c Release -m:1 -nr:false -p:NuGetAudit=false -p:UseSharedCompilation=false *> (Join-Path $OutputDirectory 'bootstrap.log')
if ($LASTEXITCODE -ne 0) { throw 'Could not build the owned-process helper. See bootstrap.log.' }
$harness = (& dotnet msbuild (Join-Path $root 'scripts/SqlFormatChecks/SqlFormatChecks.csproj') -nologo -p:Configuration=Release -getProperty:TargetPath).Trim()
if ($LASTEXITCODE -ne 0) { throw 'Could not resolve the owned-process helper.' }
$resolve = Invoke-Captured 'resolve-formatter' 'dotnet' @('msbuild', 'src/Zea.SqlFormat/Zea.SqlFormat.csproj', '-nologo', '-p:Configuration=Release', '-getProperty:TargetPath')
if ($resolve.Status -ne 'PASS') { throw 'Could not resolve formatter TargetPath. See resolve-formatter logs.' }
$formatter = [IO.Path]::ChangeExtension(([IO.File]::ReadAllText($resolve.Stdout)).Trim(), '.exe')
$checks = [Collections.Generic.List[object]]::new()
$checks.Add((New-Check 'solution-build' 'always' 'dotnet' @('build', 'Zea.Tweakr.slnx', '-c', $Configuration, '-m:1', '-p:UseSharedCompilation=false', '-p:NuGetAudit=false') -Required @('Zea.Tweakr.slnx') -DependsOn @()))
$checks.Add((New-Check 'format-fixtures' 'core' 'dotnet' @('run', '--project', 'scripts/SqlFormatChecks', '-c', $Configuration, '-p:NuGetAudit=false', '-p:UseSharedCompilation=false', '--', '--formatter', $formatter, '--fixtures', $FixturesPath, '--check-selectors', 'true', '--report', (Join-Path $OutputDirectory 'format-fixtures.json')) -Required @('scripts/SqlFormatChecks/SqlFormatChecks.csproj', $FixturesPath)))
foreach ($entry in @(
    @('completion', 'core', 'CompletionChecks'), @('grammar', 'core', 'CompletionGrammarChecks'),
    @('policy', 'core', 'CompletionPolicyChecks'), @('prediction', 'core', 'CompletionPredictionChecks'),
    @('host', 'integration', 'CompletionHostChecks'), @('schema', 'integration', 'CompletionSchemaChecks'),
    @('postgres-schema', 'integration', 'PostgreSqlSchemaChecks'), @('native', 'integration', 'NativeCompletionChecks'),
    @('presentation', 'runtime', 'PresentationChecks'),
    @('startup', 'runtime', 'StartupChecks'), @('updater', 'runtime', 'UpdateChecks')
)) {
    $project = 'scripts/' + $entry[2]
    $checks.Add((New-Check $entry[0] $entry[1] 'dotnet' @('run', '--project', $project, '-c', $Configuration, '-p:NuGetAudit=false', '-p:UseSharedCompilation=false', '-p:BuildInParallel=false') -Required @($project + '/' + $entry[2] + '.csproj')))
}
$checks.Add((New-Check 'tsql-cli' 'core' $pwsh @('-NoProfile', '-File', 'tests/Zea.SqlFormat/tsql/Test-TsqlFormatCli.ps1', '-FormatterPath', $formatter) -Required @('tests/Zea.SqlFormat/tsql/Test-TsqlFormatCli.ps1')))
$checks.Add((New-Check 'tsql-corpus' 'core' $pwsh @('-NoProfile', '-File', 'scripts/RefactorChecks/Invoke-TsqlCorpus.ps1', '-FormatterPath', $formatter, '-ReportPath', (Join-Path $OutputDirectory 'tsql-corpus.json')) -Required @('tests/Zea.SqlFormat/tsql/RunTsqlFormatCorpus.cs', 'tests/Zea.SqlFormat/tsql/Format.sql', 'tests/Zea.SqlFormat/tsql/FormatCorpus.expected.tsv')))
$checks.Add((New-Check 'tsql-full-regression' 'core' $pwsh @('-NoProfile', '-File', 'tests/Zea.SqlFormat/tsql/Test-TsqlRegression.ps1', '-FormatParallelism', '1') -Required @('tests/Zea.SqlFormat/tsql/Test-TsqlRegression.ps1', 'tests/Zea.SqlLogConvert/tsql/ConvertCorpus.log.gz')))
$pgOutput = Join-Path $OutputDirectory 'formatted-postgres.sql'
$checks.Add((New-Check 'postgres-corpus' 'core' 'dotnet' @('run', '-c', 'Release', '--file', 'tests/Zea.SqlFormat/postgres/RunPostgresFormatCorpus.cs', '-p:NuGetAudit=false', '--', $formatter, '--output', $pgOutput, '--report', (Join-Path $OutputDirectory 'postgres-corpus.json')) -Required @('tests/Zea.SqlFormat/postgres/RunPostgresFormatCorpus.cs', 'tests/Zea.SqlFormat/postgres/Format.sql', 'tests/Zea.SqlFormat/postgres/CaseMap.json')))
$pythonArguments = @('tests/Zea.SqlFormat/postgres/tools/VerifyPostgresFormatting.py', '--candidate', $pgOutput, '--formatter', $formatter, '--report', (Join-Path $OutputDirectory 'postgres-oracle.json'))
if ($PythonPath) { $pythonArguments += @('--python-path', $PythonPath) }
$checks.Add((New-Check 'postgres-oracle' 'core' 'python' $pythonArguments -Required @('tests/Zea.SqlFormat/postgres/tools/VerifyPostgresFormatting.py') -DependsOn @('postgres-corpus') -Oracle $true))
$pgFocused = @('-NoProfile', '-File', 'tests/Zea.SqlFormat/postgres/Test-PostgresFormatCli.ps1', '-FormatterPath', $formatter, '-ReportPath', (Join-Path $OutputDirectory 'postgres-focused.json'))
if ($PythonPath) { $pgFocused += @('-PythonPath', $PythonPath) }
$checks.Add((New-Check 'postgres-focused' 'core' $pwsh $pgFocused -Required @('tests/Zea.SqlFormat/postgres/Test-PostgresFormatCli.ps1', 'tests/Zea.SqlFormat/postgres/PostgresFormatCases.json') -Oracle $true))
$checks.Add((New-Check 'desktop-sql' 'integration' $pwsh @('-NoProfile', '-File', 'tests/Zea.SqlIntegration/Test-DesktopSql.ps1', '-Configuration', $Configuration) -Required @('tests/Zea.SqlIntegration/Test-DesktopSql.ps1')))

$selected = @($checks | Where-Object { $_.Group -eq 'always' -or $Group -eq 'all' -or $_.Group -eq $Group })
if ($Check) {
    foreach ($id in $Check) { if ($id -notin $selected.Id) { throw "Unknown check $id for group $Group." } }
    $selected = @($selected | Where-Object { $_.Id -eq 'solution-build' -or $_.Id -in $Check })
    foreach ($step in $selected) {
        foreach ($dependency in $step.DependsOn) { if ($dependency -notin $selected.Id) { throw "Include dependency $dependency for $($step.Id)." } }
    }
}
$results = [Collections.Generic.List[object]]::new()
$failed = $false
$oraclePrerequisite = $null
foreach ($step in $selected) {
    $missing = @($step.Required | Where-Object {
        $path = if ([IO.Path]::IsPathRooted($_)) { $_ } else { Join-Path $root $_ }
        !(Test-Path -LiteralPath $path -PathType Leaf)
    })
    $reason = $null
    $status = $null
    if ($missing.Count) { $status = 'BLOCKED'; $reason = 'Missing prerequisite files: ' + ($missing -join ', ') }
    elseif ($failed) { $status = 'NOT_RUN'; $reason = 'Stopped after the first executed failure.' }
    elseif (@($step.DependsOn | Where-Object { $_ -notin @($results | Where-Object Status -eq 'PASS' | ForEach-Object Id) }).Count) {
        $status = 'BLOCKED'; $reason = 'A dependency did not pass.'
    }
    elseif (!(Get-Command $step.Executable -ErrorAction SilentlyContinue)) { $status = 'BLOCKED'; $reason = 'Missing executable: ' + $step.Executable }
    elseif ($step.Oracle) {
        if ($null -eq $oraclePrerequisite) {
            $oraclePrerequisite = Invoke-Captured 'python-prerequisite' 'python' @('-c', 'import sys; sys.path.insert(0, sys.argv[1]); import importlib.metadata as m; assert m.version("sqlglot") == "30.30.0"; assert m.version("pglast") == "8.9"', [string] $PythonPath)
        }
        if ($oraclePrerequisite.Status -ne 'PASS') { $status = 'BLOCKED'; $reason = 'Pinned Python oracle dependencies are unavailable. See python-prerequisite logs.' }
    }
    if ($status) {
        $result = [pscustomobject]@{ Id = $step.Id; Status = $status; Reason = $reason; ExitCode = $null; Executable = $step.Executable; Arguments = $step.Arguments }
    }
    else {
        $result = Invoke-Captured $step.Id $step.Executable $step.Arguments
        if ($result.Status -eq 'FAIL') { $failed = $true }
    }
    $results.Add($result)
    Write-Output "$($result.Status) $($step.Id) $($result.Reason)"
    $overall = if ($failed) { 'FAIL' } elseif (@($results | Where-Object Status -eq 'BLOCKED').Count) { 'BLOCKED' } else { 'PASS' }
    [ordered]@{ SchemaVersion = 1; Status = 'RUNNING'; OutcomeSoFar = $overall; Group = $Group; ExplicitSelection = @($Check); FullGroup = !$Check;
        HeadSha = $sha; Dirty = $dirty; Configuration = $Configuration; OperatingSystem = [Runtime.InteropServices.RuntimeInformation]::OSDescription;
        PowerShellVersion = $PSVersionTable.PSVersion.ToString(); LogicalProcessors = [Environment]::ProcessorCount;
        Results = $results.ToArray(); SourceBefore = 'source-before.json'; Complete = $false } |
        ConvertTo-Json -Depth 12 | Set-Content (Join-Path $OutputDirectory 'report.json') -Encoding utf8
}
$after = @(Get-SourceSnapshot)
$after | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $OutputDirectory 'source-after.json') -Encoding utf8
$sourceChanged = (ConvertTo-Json -InputObject $before -Compress -Depth 5) -cne (ConvertTo-Json -InputObject $after -Compress -Depth 5)
$report = Get-Content (Join-Path $OutputDirectory 'report.json') -Raw | ConvertFrom-Json
$report.Complete = $true
$report.Status = $report.OutcomeSoFar
$report | Add-Member -NotePropertyName SourceChanged -NotePropertyValue $sourceChanged
if ($sourceChanged) { $report.Status = 'FAIL' }
$report | ConvertTo-Json -Depth 12 | Set-Content (Join-Path $OutputDirectory 'report.json') -Encoding utf8
Write-Output "$($report.Status) $OutputDirectory"
if ($report.Status -eq 'PASS') { exit 0 }
if ($report.Status -eq 'BLOCKED') { exit 2 }
exit 1
