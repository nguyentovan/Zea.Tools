[CmdletBinding()]
param([Parameter(Mandatory)][string] $HarnessPath, [Parameter(Mandatory)][string] $OutputDirectory)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
Set-StrictMode -Version Latest
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$HarnessPath = (Resolve-Path -LiteralPath $HarnessPath).Path
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $OutputDirectory) { throw 'Use a new runner evidence directory.' }
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
$pwsh = (Get-Process -Id $PID).Path
$controls = [Collections.Generic.List[string]]::new()

function Assert([bool] $Condition, [string] $Message) {
    if (!$Condition) { throw $Message }
}

function Start-Control([string] $Id, [string[]] $Arguments, [int] $TimeoutSeconds = 30, [string] $StaleArtifact) {
    $directory = Join-Path $OutputDirectory $Id
    New-Item -ItemType Directory -Path $directory | Out-Null
    $requestPath = Join-Path $directory 'command.json'
    $request = [ordered]@{ Id = $Id; Executable = $pwsh; Arguments = $Arguments; WorkingDirectory = $root;
        TimeoutSeconds = $TimeoutSeconds; Stdout = (Join-Path $directory 'stdout.bin'); Stderr = (Join-Path $directory 'stderr.bin');
        Result = (Join-Path $directory 'result.json') }
    $request | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $requestPath -Encoding utf8
    if ($StaleArtifact) { [IO.File]::WriteAllBytes($request[$StaleArtifact], [byte[]]@(1, 2, 3)) }
    $info = [Diagnostics.ProcessStartInfo]::new('dotnet')
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $info.ArgumentList.Add($HarnessPath)
    $info.ArgumentList.Add('--run-command')
    $info.ArgumentList.Add($requestPath)
    $process = [Diagnostics.Process]::new()
    $process.StartInfo = $info
    Assert $process.Start() 'Could not start controlled helper.'
    $stdout = [IO.MemoryStream]::new()
    $stderr = [IO.MemoryStream]::new()
    [pscustomobject]@{ Process = $process; Request = $request; RequestPath = $requestPath; Directory = $directory;
        Stdout = $stdout; Stderr = $stderr; StdoutTask = $process.StandardOutput.BaseStream.CopyToAsync($stdout);
        StderrTask = $process.StandardError.BaseStream.CopyToAsync($stderr) }
}

function Stop-Control($Control) {
    try {
        if (!$Control.Process.HasExited) {
            $Control.Process.Kill($true)
            Assert $Control.Process.WaitForExit(10000) 'Controlled helper did not exit.'
        }
        $tasks = [Threading.Tasks.Task[]]@($Control.StdoutTask, $Control.StderrTask)
        Assert ([Threading.Tasks.Task]::WaitAll($tasks, 10000)) 'Controlled helper console pipes did not close.'
    }
    finally {
        $Control.Process.Dispose()
        $Control.Stdout.Dispose()
        $Control.Stderr.Dispose()
    }
}

function Complete-Control($Control, [int] $ExpectedExit = 0) {
    Assert $Control.Process.WaitForExit(45000) 'Controlled helper exceeded its external deadline.'
    Assert ($Control.Process.ExitCode -eq $ExpectedExit) "Unexpected helper exit $($Control.Process.ExitCode) for $($Control.Request.Id). See $($Control.Request.Stderr)."
    $tasks = [Threading.Tasks.Task[]]@($Control.StdoutTask, $Control.StderrTask)
    Assert ([Threading.Tasks.Task]::WaitAll($tasks, 5000)) 'Controlled helper console pipes did not close.'
    Get-Content -LiteralPath $Control.Request.Result -Raw | ConvertFrom-Json
}

function Read-SharedBytes([string] $Path) {
    if (!(Test-Path -LiteralPath $Path -PathType Leaf)) { return [byte[]]@() }
    $stream = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
    $copy = [IO.MemoryStream]::new()
    try { $stream.CopyTo($copy); return $copy.ToArray() }
    finally { $stream.Dispose(); $copy.Dispose() }
}

function Assert-Exited([string] $IdentityPath) {
    $identity = Get-Content -LiteralPath $IdentityPath -Raw | ConvertFrom-Json
    Assert ($identity.Pid -gt 0 -and $identity.StartTimeUtcTicks -gt 0) 'Controlled child identity is invalid.'
    try { $process = [Diagnostics.Process]::GetProcessById($identity.Pid) }
    catch [ArgumentException] { return }
    try {
        try {
            $null = $process.SafeHandle
            $started = $process.StartTime.ToUniversalTime().Ticks
        }
        catch {
            if ($process.HasExited) { return }
            throw
        }
        if ($started -ne $identity.StartTimeUtcTicks) { return }
        Assert ($process.WaitForExit(5000)) 'A controlled child survived the observed helper exit and five-second cleanup wait.'
    }
    finally { $process.Dispose() }
}

$probePath = Join-Path $OutputDirectory 'probe.ps1'
@'
param([string] $Directory, [string] $Mode)
$ErrorActionPreference = 'Stop'
$identity = [ordered]@{ Pid = $PID; StartTimeUtcTicks = (Get-Process -Id $PID).StartTime.ToUniversalTime().Ticks }
$identity | ConvertTo-Json | Set-Content (Join-Path $Directory ($Mode + '.identity.json')) -Encoding utf8
$stdout = [Console]::OpenStandardOutput()
$stderr = [Console]::OpenStandardError()
$stdout.Write([byte[]]@(0, 255, 226, 130, 172, 10)); $stdout.Flush()
$stderr.Write([byte[]]@(69, 0, 254, 10)); $stderr.Flush()
if ($Mode -eq 'inherited') {
    $info = [Diagnostics.ProcessStartInfo]::new((Get-Process -Id $PID).Path)
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    foreach ($argument in @('-NoProfile', '-File', $PSCommandPath, '-Directory', $Directory, '-Mode', 'descendant')) { $info.ArgumentList.Add($argument) }
    $child = [Diagnostics.Process]::Start($info)
    $deadline = [DateTime]::UtcNow.AddSeconds(10)
    while (!(Test-Path (Join-Path $Directory 'descendant.identity.json'))) {
        if ([DateTime]::UtcNow -gt $deadline) { throw 'Descendant did not start.' }
        Start-Sleep -Milliseconds 20
    }
    $child.Dispose()
    exit 0
}
if ($Mode -in @('timeout', 'descendant')) { Start-Sleep -Seconds 25; exit 0 }
$deadline = [DateTime]::UtcNow.AddSeconds(15)
while (!(Test-Path (Join-Path $Directory 'release'))) {
    if ([DateTime]::UtcNow -gt $deadline) { throw 'Streaming probe was not released.' }
    Start-Sleep -Milliseconds 20
}
$stdout.Write([byte[]]@(70, 10)); $stdout.Flush()
$stderr.Write([byte[]]@(71, 10)); $stderr.Flush()
'@ | Set-Content -LiteralPath $probePath -Encoding utf8

$directory = Join-Path $OutputDirectory 'streaming'
$control = Start-Control 'streaming' @('-NoProfile', '-File', $probePath, '-Directory', $directory, '-Mode', 'streaming')
try {
    $deadline = [DateTime]::UtcNow.AddSeconds(10)
    do {
        $earlyOut = @(Read-SharedBytes $control.Request.Stdout)
        $earlyError = @(Read-SharedBytes $control.Request.Stderr)
        if ($earlyOut.Count -eq 6 -and $earlyError.Count -eq 4) { break }
        Start-Sleep -Milliseconds 25
    } while (!$control.Process.HasExited -and [DateTime]::UtcNow -lt $deadline)
    Assert (!$control.Process.HasExited -and $earlyOut.Count -eq 6 -and $earlyError.Count -eq 4) 'Command output was not visible while its child was still running.'
    New-Item -ItemType File -Path (Join-Path $directory 'release') | Out-Null
    $result = Complete-Control $control
    Assert ($result.Status -eq 'PASS') 'Streaming command did not pass.'
    $expectedOut = [Convert]::ToHexString([byte[]]@(0, 255, 226, 130, 172, 10, 70, 10))
    $expectedError = [Convert]::ToHexString([byte[]]@(69, 0, 254, 10, 71, 10))
    Assert ([Convert]::ToHexString([IO.File]::ReadAllBytes($control.Request.Stdout)) -ceq $expectedOut) 'Streaming changed stdout bytes.'
    Assert ([Convert]::ToHexString([IO.File]::ReadAllBytes($control.Request.Stderr)) -ceq $expectedError) 'Streaming changed stderr bytes.'
    Assert ([Convert]::ToHexString($control.Stdout.ToArray()) -ceq $expectedOut) 'Console progress changed stdout bytes.'
    Assert ([Convert]::ToHexString($control.Stderr.ToArray()) -ceq $expectedError) 'Console progress changed stderr bytes.'
    $controls.Add('raw output is visible before child exit and remains exact in files and console')
}
finally { Stop-Control $control }

foreach ($artifact in @('Stdout', 'Stderr', 'Result')) {
    $id = 'stale-' + $artifact.ToLowerInvariant()
    $directory = Join-Path $OutputDirectory $id
    $control = Start-Control $id @('-NoProfile', '-File', $probePath, '-Directory', $directory, '-Mode', 'streaming') -StaleArtifact $artifact
    try {
        Assert $control.Process.WaitForExit(10000) 'Stale artifacts did not stop command startup.'
        Assert ($control.Process.ExitCode -ne 0) 'A stale command artifact was accepted.'
        Assert ([Convert]::ToHexString([IO.File]::ReadAllBytes($control.Request[$artifact])) -ceq '010203') 'A stale command artifact was overwritten.'
        Assert (!(Test-Path (Join-Path $directory 'streaming.identity.json'))) 'A command started before its stale artifacts were rejected.'
        $controls.Add("existing $artifact artifact prevents command execution and is not overwritten")
    }
    finally { Stop-Control $control }
}

foreach ($mode in @('timeout', 'inherited')) {
    $directory = Join-Path $OutputDirectory $mode
    $limit = if ($mode -eq 'timeout') { 3 } else { 30 }
    $control = Start-Control $mode @('-NoProfile', '-File', $probePath, '-Directory', $directory, '-Mode', $mode) -TimeoutSeconds $limit
    try {
        $result = Complete-Control $control -ExpectedExit 1
        Assert ($result.Status -eq 'FAIL') 'A process cleanup failure must fail the command.'
        Assert ((Get-Item -LiteralPath $control.Request.Stdout).Length -ge 6 -and (Get-Item -LiteralPath $control.Request.Stderr).Length -ge 4) 'A process cleanup failure lost partial output.'
        $reason = if ($mode -eq 'timeout') { 'Process timed out' } else { 'Child output pipes remained open' }
        Assert ($result.Reason -match $reason) "Unexpected $mode failure reason."
        Assert-Exited (Join-Path $directory ($mode + '.identity.json'))
        if ($mode -eq 'inherited') { Assert-Exited (Join-Path $directory 'descendant.identity.json') }
        $controls.Add("$mode failure retains partial bytes and children have exited after the helper exit")
    }
    finally { Stop-Control $control }
}

foreach ($kind in @('expected-native-failure', 'explicit-exit')) {
    $script = Join-Path $OutputDirectory ($kind + '.ps1')
    $body = if ($kind -eq 'explicit-exit') { 'exit 7' } else {
        @'
param([string] $Native)
$ErrorActionPreference = 'Stop'
& $Native -NoProfile -Command 'exit 23'
if ($LASTEXITCODE -ne 23) { throw 'The controlled native failure was not observed.' }
Write-Output 'ASSERTED'
'@
    }
    Set-Content -LiteralPath $script -Value $body -Encoding utf8
    $request = Join-Path $OutputDirectory ($kind + '.script.json')
    $parameters = if ($kind -eq 'explicit-exit') { @{} } else { @{ Native = $pwsh } }
    @{ Script = $script; Parameters = $parameters } | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $request -Encoding utf8
    $control = Start-Control $kind @('-NoProfile', '-File', (Join-Path $PSScriptRoot 'Invoke-PowerShellCheck.ps1'), '-RequestPath', $request)
    try {
        $expected = if ($kind -eq 'explicit-exit') { 1 } else { 0 }
        $result = Complete-Control $control -ExpectedExit $expected
        if ($kind -eq 'explicit-exit') { Assert ($result.ExitCode -eq 7 -and $result.Status -eq 'FAIL') 'An explicit script exit was swallowed.' }
        else { Assert ($result.ExitCode -eq 0 -and $result.Status -eq 'PASS') 'An asserted native failure failed its script.' }
        $controls.Add("PowerShell wrapper preserves $kind behavior")
    }
    finally { Stop-Control $control }
}

$fixtures = Join-Path $OutputDirectory 'rejected-only.json'
@(@{ Id = 'controlled-rejection'; Dialect = 'tsql'; Mode = 'normal'; Input = ''; ExpectedOutput = ''; ExpectedExitCode = 1;
    DiagnosticContains = 'Invalid or duplicate option' }) | ConvertTo-Json -AsArray | Set-Content -LiteralPath $fixtures -Encoding utf8
$dotnetVersion = (& dotnet --version).Trim()
foreach ($side in @('baseline', 'candidate')) {
    $capture = Join-Path $OutputDirectory $side
    New-Item -ItemType Directory -Path $capture | Out-Null
    $files = @(Get-ChildItem -LiteralPath (Split-Path $HarnessPath) -File | Where-Object Extension -in @('.dll', '.json') | ForEach-Object {
        Copy-Item -LiteralPath $_.FullName -Destination $capture
        [pscustomobject]@{ Path = $_.Name; Sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash }
    })
    @{ SchemaVersion = 1; Configuration = 'Release'; Files = $files; Formatter = (Split-Path $HarnessPath -Leaf);
        DotnetVersion = $dotnetVersion; SourceFiles = @(@{ Path = 'controlled-source'; Sha256 = $side }) } |
        ConvertTo-Json -Depth 6 | Set-Content (Join-Path $capture 'manifest.json') -Encoding utf8
}
$measurementOutput = Join-Path $OutputDirectory 'rejected-measurement'
$control = Start-Control 'no-successful-work' @('-NoProfile', '-File', (Join-Path $PSScriptRoot 'Measure.ps1'),
    '-BaselineDirectory', (Join-Path $OutputDirectory 'baseline'), '-CandidateDirectory', (Join-Path $OutputDirectory 'candidate'),
    '-FixturesPath', $fixtures, '-OutputDirectory', $measurementOutput) -TimeoutSeconds 90
try {
    $result = Complete-Control $control -ExpectedExit 1
    $stderr = [IO.File]::ReadAllText($control.Request.Stderr)
    Assert ($result.Status -eq 'FAIL' -and $stderr.Contains('No successful formatting cases were measured.')) 'Rejected-only fixtures did not fail the work-completed guard.'
    Assert (!(Test-Path (Join-Path $measurementOutput 'report.json'))) 'Rejected-only fixtures produced a timing verdict.'
    $observation = Get-Content (Join-Path $measurementOutput 'baseline--1.json') -Raw | ConvertFrom-Json
    Assert ($observation.Status -eq 'PASS' -and $observation.Cases[0].ExitCode -eq 1) 'The controlled rejection did not pass its fixture assertion.'
    $controls.Add('expected rejection fixtures pass validation but cannot produce a timing verdict')
}
finally { Stop-Control $control }

$captureProbe = Join-Path $OutputDirectory 'capture-probe.ps1'
@'
param([string] $CaptureScript, [string] $Directory, [string] $Mode)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$global:RefactorCaptureMode = $Mode
$global:RefactorCaptureFixtureRoot = $Directory
New-Item -ItemType Directory -Path (Join-Path $Directory 'scripts/RefactorChecks'), (Join-Path $Directory 'src/bin') -Force | Out-Null
Copy-Item -LiteralPath $CaptureScript -Destination (Join-Path $Directory 'scripts/RefactorChecks/Capture-Formatter.ps1')
Set-Content (Join-Path $Directory 'src/Probe.cs') 'controlled source'
Set-Content (Join-Path $Directory 'src/bin/ignored.dll') 'controlled output'
Set-Content (Join-Path $Directory 'Directory.Build.props') '<Project />'
Set-Content (Join-Path $Directory 'Directory.Build.local.props') '<Project><PropertyGroup><Controlled>true</Controlled></PropertyGroup></Project>'
function git {
    $global:LASTEXITCODE = 0
    if ($args -contains 'rev-parse') {
        if ($global:RefactorCaptureMode -eq 'invalid-head') { $global:LASTEXITCODE = 128; return 'HEAD' }
        return '0123456789abcdef0123456789abcdef01234567'
    }
    if ($args -contains 'ls-files') {
        'src/Probe.cs', 'src/bin/ignored.dll', 'Directory.Build.props'
        if (Test-Path (Join-Path $global:RefactorCaptureFixtureRoot 'src/Added.cs')) { 'src/Added.cs' }
    }
}
function dotnet {
    $global:LASTEXITCODE = 0
    if ($args[0] -eq '--version') { return '10.0.100' }
    if ($args[0] -ne 'publish') { throw 'Unexpected controlled dotnet invocation.' }
    $destination = $args[[array]::IndexOf($args, '-o') + 1]
    New-Item -ItemType Directory -Path $destination -Force | Out-Null
    Set-Content (Join-Path $destination 'Zea.SqlFormat.dll') 'controlled binary'
    if ($global:RefactorCaptureMode -eq 'source-added') { Set-Content (Join-Path $global:RefactorCaptureFixtureRoot 'src/Added.cs') 'new controlled source' }
}
& (Join-Path $Directory 'scripts/RefactorChecks/Capture-Formatter.ps1') -OutputDirectory (Join-Path $Directory 'capture')
'@ | Set-Content -LiteralPath $captureProbe -Encoding utf8

foreach ($mode in @('stable', 'invalid-head', 'source-added')) {
    $directory = Join-Path $OutputDirectory ('capture-fixture-' + $mode)
    $control = Start-Control ('capture-' + $mode) @('-NoProfile', '-File', $captureProbe,
        '-CaptureScript', (Join-Path $PSScriptRoot 'Capture-Formatter.ps1'), '-Directory', $directory, '-Mode', $mode)
    try {
        $expected = if ($mode -eq 'stable') { 0 } else { 1 }
        $result = Complete-Control $control -ExpectedExit $expected
        $manifestPath = Join-Path $directory 'capture/manifest.json'
        if ($mode -eq 'stable') {
            $manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
            Assert ($manifest.HeadSha -ceq '0123456789abcdef0123456789abcdef01234567') 'Capture did not preserve its verified HEAD.'
            $local = @($manifest.SourceFiles | Where-Object Path -eq 'Directory.Build.local.props')
            Assert ($local.Count -eq 1 -and $local[0].Sha256 -ceq (Get-FileHash (Join-Path $directory 'Directory.Build.local.props') -Algorithm SHA256).Hash) 'Capture omitted an ignored local build override.'
            Assert ('src/bin/ignored.dll' -notin $manifest.SourceFiles.Path) 'Capture fingerprinted a build output directory.'
        }
        else {
            $reason = if ($mode -eq 'invalid-head') { 'Cannot capture without a valid git HEAD' } else { 'Production source files changed during capture' }
            Assert ([IO.File]::ReadAllText($control.Request.Stderr).Contains($reason)) "Capture did not reject $mode at the expected guard."
            Assert (!(Test-Path $manifestPath)) 'An invalid capture produced a manifest.'
        }
        $controls.Add("controlled capture $mode exercises the HEAD, ignored build override and complete source-list guards")
    }
    finally { Stop-Control $control }
}

[ordered]@{ SchemaVersion = 1; Status = 'PASS'; Controls = $controls.ToArray();
    ProcessCleanup = 'Children were observed exited after helper exit. The lifetime job closes when the helper exits.' } |
    ConvertTo-Json -Depth 5 | Set-Content (Join-Path $OutputDirectory 'report.json') -Encoding utf8
Write-Output "PASS $($controls.Count) controlled runner checks. Report $OutputDirectory"
