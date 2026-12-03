[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $PublishDirectory,
    [Parameter(Mandatory)] [string] $Version,
    [string] $ReleasesDirectory
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Require-File([string] $Directory, [string] $Name) {
    $path = Join-Path $Directory $Name
    if (!(Test-Path -LiteralPath $path -PathType Leaf) -or (Get-Item -LiteralPath $path).Length -eq 0) {
        throw "Missing or empty release file: $path"
    }
}

function Reject-LegacyTheme([string] $Name, [string] $Content = '') {
    if ($Name -match 'Material(?:3)?\.Avalonia' -or $Content -match 'Material(?:3)?\.Avalonia') {
        throw "Release contains the removed Material theme: $Name"
    }
}

function Require-ReadyToRun([IO.Stream] $Stream, [string] $Name) {
    $pe = [Reflection.PortableExecutable.PEReader]::new($Stream, [Reflection.PortableExecutable.PEStreamOptions]::LeaveOpen)
    try {
        $corHeader = $pe.PEHeaders.CorHeader
        if (!$corHeader -or $corHeader.ManagedNativeHeaderDirectory.Size -lt 4 -or $corHeader.ManagedNativeHeaderDirectory.RelativeVirtualAddress -eq 0) {
            throw "Release assembly is not ReadyToRun: $Name"
        }
        $header = $pe.GetSectionData($corHeader.ManagedNativeHeaderDirectory.RelativeVirtualAddress).GetReader()
        if ($header.ReadUInt32() -ne 0x00525452) { throw "Release assembly has no ReadyToRun signature: $Name" }
    } finally {
        $pe.Dispose()
    }
}

function Invoke-SqlTool([string] $Name, [string[]] $Arguments, [string] $InputText, [int] $ExpectedExitCode = 0) {
    $start = [Diagnostics.ProcessStartInfo]::new((Join-Path $PublishDirectory "$Name.exe"))
    $start.WorkingDirectory = [IO.Path]::GetFullPath($PublishDirectory)
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardInput = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    foreach ($argument in $Arguments) { $start.ArgumentList.Add($argument) }
    $process = [Diagnostics.Process]::Start($start)
    try {
        $outputTask = $process.StandardOutput.ReadToEndAsync()
        $errorTask = $process.StandardError.ReadToEndAsync()
        $process.StandardInput.Write($InputText)
        $process.StandardInput.Close()
        if (!$process.WaitForExit(30000)) {
            $process.Kill($true)
            throw "$Name timed out."
        }
        $output = $outputTask.GetAwaiter().GetResult()
        $errorText = $errorTask.GetAwaiter().GetResult()
        if ($process.ExitCode -ne $ExpectedExitCode) { throw "$Name failed with exit code $($process.ExitCode): $errorText" }
        if ($ExpectedExitCode -ne 0) {
            if ($output.Length -ne 0 -or [string]::IsNullOrWhiteSpace($errorText)) {
                throw "$Name must reject the request using stderr without SQL output."
            }
            return $errorText
        }
        if ([string]::IsNullOrWhiteSpace($output)) { throw "$Name returned no output." }
        return $output
    } finally {
        $process.Dispose()
    }
}

foreach ($name in @(
    'Zea.Tweakr.exe', 'Zea.Tweakr.dll', 'Zea.Tweakr.runtimeconfig.json', 'Zea.Tweakr.deps.json',
    'Zea.SqlFormat.exe', 'Zea.SqlFormat.dll', 'Zea.SqlFormat.runtimeconfig.json', 'Zea.SqlFormat.deps.json', 'Zea.Sql.Core.dll',
    'Zea.SqlLogConvert.exe', 'Zea.SqlLogConvert.dll', 'Zea.SqlLogConvert.runtimeconfig.json', 'Zea.SqlLogConvert.deps.json',
    'coreclr.dll', 'hostfxr.dll', 'hostpolicy.dll', 'Velopack.dll', 'Avalonia.Themes.Fluent.dll', 'LICENSE', 'THIRD-PARTY-NOTICES.md',
    'licenses/Antlr.txt', 'licenses/DBeaver.txt', 'licenses/RightWay.txt', 'licenses/ScriptDom.txt', 'licenses/SQLFluff.txt', 'licenses/Velopack.txt',
    'Zea.Core.Avalonia.dll', 'Zea.Core.Avalonia.Desktop.dll',
    'licenses/Zea.Core.Avalonia.txt', 'licenses/Zea.Core.Avalonia.NOTICE.md',
    'licenses/Avalonia-MIT.txt', 'licenses/Ant-Design-MIT.txt', 'licenses/Google-Material-Apache-2.0.txt',
    'licenses/Roboto.txt', 'licenses/Roboto.NOTICE.txt'
)) {
    Require-File $PublishDirectory $name
}

$readyToRunAssemblies = @('Zea.Tweakr.dll', 'Avalonia.Base.dll', 'Avalonia.Controls.dll', 'Avalonia.Win32.dll')
foreach ($name in $readyToRunAssemblies) {
    $stream = [IO.File]::OpenRead((Join-Path $PublishDirectory $name))
    try { Require-ReadyToRun $stream $name } finally { $stream.Dispose() }
}

foreach ($file in Get-ChildItem -LiteralPath $PublishDirectory -Recurse -File) {
    $content = if ($file.Name -like '*.deps.json') { Get-Content -LiteralPath $file.FullName -Raw } else { '' }
    Reject-LegacyTheme $file.Name $content
}
$appDependencies = Get-Content -LiteralPath (Join-Path $PublishDirectory 'Zea.Tweakr.deps.json') -Raw
if ($appDependencies -notmatch '"Avalonia\.Themes\.Fluent/') { throw 'Published app does not depend on official Fluent.' }

foreach ($name in @('Zea.Tweakr', 'Zea.SqlFormat', 'Zea.SqlLogConvert')) {
    $runtime = Get-Content -LiteralPath (Join-Path $PublishDirectory "$name.runtimeconfig.json") -Raw | ConvertFrom-Json
    if (!$runtime.runtimeOptions.PSObject.Properties['includedFrameworks']) { throw "$name is not self-contained." }
    $actualVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $PublishDirectory "$name.dll")).ProductVersion.Split('+')[0]
    if ($actualVersion -ne $Version) { throw "$name version $actualVersion does not match $Version." }
}

$formatted = Invoke-SqlTool 'Zea.SqlFormat' @('--dialect', 'tsql') 'select 1 as value'
if ($formatted -notmatch '(?is)SELECT\s+1\s+AS\s+value') { throw 'Published formatter did not format the sample SQL.' }
$postgres = Invoke-SqlTool 'Zea.SqlFormat' @('--dialect', 'postgres') 'select 1,2;'
if ($postgres -cne "select 1`n    ,2;") { throw 'Published PostgreSQL formatter changed the expected layout.' }
foreach ($selector in @('PostgreSQL', 'PGSQL')) {
    $postgresAlias = Invoke-SqlTool 'Zea.SqlFormat' @('--dialect', $selector) 'select 1,2;'
    if ($postgresAlias -cne $postgres) { throw 'Published PostgreSQL alias does not use the same formatter.' }
}
foreach ($selector in @('SQLSERVER', 'Mssql', 'T-SQL')) {
    $tsqlAlias = Invoke-SqlTool 'Zea.SqlFormat' @('--dialect', $selector) 'select 1 as value'
    if ($tsqlAlias -cne $formatted) { throw 'Published SQL Server alias does not use the same formatter.' }
}
$dialects = Invoke-SqlTool 'Zea.SqlFormat' @('--dialects') ''
if ($dialects -cne "postgres`r`ntsql`r`n") {
    throw 'Published formatter must advertise exactly postgres then tsql.'
}
foreach ($selector in @('zea-unsupported', 'mysql', 'oracle', 'sqlite', '', ' ', ' tsql', 'postgres ')) {
    $rejected = Invoke-SqlTool 'Zea.SqlFormat' @('--dialect', $selector) 'select 1;' -ExpectedExitCode 2
    if ($rejected -notmatch 'Unsupported SQL dialect') { throw 'Published formatter did not reject an unsupported selector.' }
}
$converted = Invoke-SqlTool 'Zea.SqlLogConvert' @() "PreparedStatement: [select @param0 as value]`nParameters: [@param0=[VALUE,7]]`nTypes: [@param0=[Int32, System.Int32]]"
if ($converted -notmatch '(?is)select\s+7\s+as\s+value') { throw 'Published log converter did not substitute the sample parameter.' }

if ($ReleasesDirectory) {
    Require-File $ReleasesDirectory 'releases.stable.json'
    $feed = Get-Content -LiteralPath (Join-Path $ReleasesDirectory 'releases.stable.json') -Raw | ConvertFrom-Json
    $assets = @($feed.Assets | Where-Object { $_.Type -eq 'Full' -and $_.Version -eq $Version })
    if ($assets.Count -ne 1) { throw "Expected one full package for $Version in the stable feed." }
    foreach ($asset in $feed.Assets) {
        if ($asset.PackageId -ne 'Zea.Tweakr.App') { throw 'The update feed contains an unexpected package ID.' }
        if ([IO.Path]::GetFileName($asset.FileName) -ne $asset.FileName) { throw 'Feed contains a non-local asset name.' }
        Require-File $ReleasesDirectory $asset.FileName
        $package = Join-Path $ReleasesDirectory $asset.FileName
        if ((Get-Item -LiteralPath $package).Length -ne $asset.Size) { throw 'Package size does not match the update feed.' }
        if ((Get-FileHash -LiteralPath $package -Algorithm SHA1).Hash -ne $asset.SHA1) { throw 'Package checksum does not match the update feed.' }
        if ($asset.PSObject.Properties['SHA256'] -and $asset.SHA256 -and (Get-FileHash -LiteralPath $package -Algorithm SHA256).Hash -ne $asset.SHA256) {
            throw 'Package SHA256 checksum does not match the update feed.'
        }
    }
    $portableArchives = @(Get-ChildItem -LiteralPath $ReleasesDirectory -Filter '*-Portable.zip' -File)
    if ($portableArchives.Count -ne 1) { throw 'Expected one portable ZIP.' }
    if (@(Get-ChildItem -LiteralPath $ReleasesDirectory -Filter '*Setup*' -File).Count -ne 0) { throw 'Portable release must not contain an installer.' }
    $zip = [IO.Compression.ZipFile]::OpenRead($portableArchives[0].FullName)
    try {
        $entries = @($zip.Entries.FullName)
        foreach ($required in @(
            'Zea.Tweakr.exe', 'Update.exe', '.portable', 'current/Zea.Tweakr.exe',
            'current/Zea.SqlFormat.exe', 'current/Zea.SqlFormat.runtimeconfig.json', 'current/Zea.Sql.Core.dll',
            'current/Zea.SqlLogConvert.exe', 'current/Zea.SqlLogConvert.runtimeconfig.json',
            'current/Zea.Tweakr.deps.json',
            'current/THIRD-PARTY-NOTICES.md', 'current/LICENSE',
            'current/licenses/Antlr.txt', 'current/licenses/DBeaver.txt', 'current/licenses/RightWay.txt',
            'current/licenses/ScriptDom.txt', 'current/licenses/SQLFluff.txt', 'current/licenses/Velopack.txt',
            'current/Avalonia.Themes.Fluent.dll', 'current/Zea.Core.Avalonia.dll', 'current/Zea.Core.Avalonia.Desktop.dll',
            'current/licenses/Zea.Core.Avalonia.txt', 'current/licenses/Zea.Core.Avalonia.NOTICE.md',
            'current/licenses/Avalonia-MIT.txt', 'current/licenses/Ant-Design-MIT.txt', 'current/licenses/Google-Material-Apache-2.0.txt',
            'current/licenses/Roboto.txt', 'current/licenses/Roboto.NOTICE.txt'
        )) {
            if ($entries -notcontains $required) { throw "Portable ZIP is missing $required." }
        }
        foreach ($name in $readyToRunAssemblies) {
            $entry = $zip.GetEntry("current/$name")
            if (!$entry) { throw "Portable ZIP is missing current/$name." }
            $stream = $entry.Open()
            $buffer = [IO.MemoryStream]::new()
            try {
                $stream.CopyTo($buffer)
                $buffer.Position = 0
                Require-ReadyToRun $buffer "current/$name"
            } finally {
                $buffer.Dispose()
                $stream.Dispose()
            }
        }
        foreach ($entry in $zip.Entries) {
            Reject-LegacyTheme $entry.FullName
            if ($entry.FullName -like '*.deps.json') {
                $reader = [IO.StreamReader]::new($entry.Open())
                try { $content = $reader.ReadToEnd() } finally { $reader.Dispose() }
                Reject-LegacyTheme $entry.FullName $content
                if ($entry.FullName -eq 'current/Zea.Tweakr.deps.json' -and $content -notmatch '"Avalonia\.Themes\.Fluent/') {
                    throw 'Portable app does not depend on official Fluent.'
                }
            }
        }
    } finally {
        $zip.Dispose()
    }
}
Write-Host 'Published executables, ReadyToRun assemblies, runtime files, versions and licenses passed verification.'
