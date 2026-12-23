param(
    [switch]$Preview,
    [switch]$Light,
    [switch]$Workspace
)

$ErrorActionPreference = 'Stop'
$localSdk = Join-Path $PSScriptRoot '.tools/dotnet/dotnet.exe'
$sdk = if (Test-Path -LiteralPath $localSdk) { $localSdk } else { (Get-Command dotnet -ErrorAction Stop).Source }
$env:DOTNET_CLI_HOME = Join-Path $PSScriptRoot '.tools/dotnet-home'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$appArgs = @()
if ($Preview) { $appArgs += '--preview' }
if ($Light) { $appArgs += '--light' }
if ($Workspace) { $appArgs += '--workspace' }
& $sdk run --project (Join-Path $PSScriptRoot 'src/Claudexor.Windows') --configuration Release -- @appArgs
exit $LASTEXITCODE
