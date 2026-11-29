[CmdletBinding()]
param([Parameter(Mandatory)][string] $OutputDirectory)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $OutputDirectory) { throw 'Use a new capture directory.' }
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
function Get-ProductionSnapshot {
    $source = @(& git -C $root ls-files --cached --others --exclude-standard -- src Directory.Build.props Directory.Build.local.props Directory.Packages.props NuGet.Config)
    if ($LASTEXITCODE -ne 0) { throw 'Cannot enumerate source files.' }
    if (Test-Path -LiteralPath (Join-Path $root 'Directory.Build.local.props') -PathType Leaf) { $source += 'Directory.Build.local.props' }
    @($source | Sort-Object -Unique | Where-Object {
        $_ -notmatch '[\\/](bin|obj)[\\/]' -and (Test-Path -LiteralPath (Join-Path $root $_) -PathType Leaf)
    } | ForEach-Object {
        [pscustomobject]@{ Path = $_; Sha256 = (Get-FileHash -LiteralPath (Join-Path $root $_) -Algorithm SHA256).Hash }
    })
}
$head = @(& git -C $root rev-parse --verify 'HEAD^{commit}')
if ($LASTEXITCODE -ne 0 -or $head.Count -ne 1 -or $head[0] -notmatch '^[0-9a-fA-F]{40}([0-9a-fA-F]{24})?$') { throw 'Cannot capture without a valid git HEAD.' }
$dirty = @(& git -C $root status --porcelain).Count -ne 0
if ($LASTEXITCODE -ne 0) { throw 'Cannot resolve repository state.' }
$dotnetVersion = @(& dotnet --version)
if ($LASTEXITCODE -ne 0 -or $dotnetVersion.Count -ne 1) { throw 'Cannot resolve .NET SDK version.' }
$sourceHashes = @(Get-ProductionSnapshot)
$binaryDirectory = Join-Path $OutputDirectory 'publish'
$buildLog = Join-Path $OutputDirectory 'build.log'
& dotnet publish (Join-Path $root 'src/Zea.SqlFormat/Zea.SqlFormat.csproj') -c Release --self-contained false -p:NuGetAudit=false -p:UseSharedCompilation=false -o $binaryDirectory *> $buildLog
if ($LASTEXITCODE -ne 0) { throw "Formatter publish failed. See $buildLog." }
$after = @(Get-ProductionSnapshot)
if ((ConvertTo-Json -InputObject $sourceHashes -Depth 5 -Compress) -cne (ConvertTo-Json -InputObject $after -Depth 5 -Compress)) {
    throw 'Production source files changed during capture.'
}
$files = @(Get-ChildItem -LiteralPath $binaryDirectory -Recurse -File | Sort-Object FullName | ForEach-Object {
    [pscustomobject]@{ Path = [IO.Path]::GetRelativePath($OutputDirectory, $_.FullName); Sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash }
})
[ordered]@{ SchemaVersion = 1; Configuration = 'Release'; SelfContained = $false; HeadSha = $head[0];
    Dirty = $dirty; CapturedUtc = [DateTimeOffset]::UtcNow.ToString('o');
    DotnetVersion = $dotnetVersion[0]; Formatter = 'publish/Zea.SqlFormat.dll'; SourceFiles = $sourceHashes; Files = $files } |
    ConvertTo-Json -Depth 8 | Set-Content (Join-Path $OutputDirectory 'manifest.json') -Encoding utf8
Write-Output "Captured Release formatter at $OutputDirectory"
