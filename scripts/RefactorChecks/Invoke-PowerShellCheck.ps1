[CmdletBinding()]
param([Parameter(Mandatory)][string] $RequestPath)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$encoding = [Text.UTF8Encoding]::new($false)
[Console]::InputEncoding = $encoding
[Console]::OutputEncoding = $encoding
$OutputEncoding = $encoding
$request = Get-Content -LiteralPath $RequestPath -Raw | ConvertFrom-Json -AsHashtable
$scriptPath = (Resolve-Path -LiteralPath $request.Script).Path
$scriptParameters = $request.Parameters
$LASTEXITCODE = 0
& $scriptPath @scriptParameters
if (!$?) {
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    exit 1
}
exit 0
