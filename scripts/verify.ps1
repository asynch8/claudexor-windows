$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot -Parent
$localSdk = Join-Path $repoRoot '.tools/dotnet/dotnet.exe'
$sdk = if (Test-Path -LiteralPath $localSdk) { $localSdk } else { (Get-Command dotnet -ErrorAction Stop).Source }
$env:DOTNET_CLI_HOME = Join-Path $repoRoot '.tools/dotnet-home'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
Push-Location $repoRoot
try {
    & $sdk build src/Claudexor.Windows --configuration Release --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Windows build failed.' }
    & $sdk run --project tests/Claudexor.Client.Tests --configuration Release
    if ($LASTEXITCODE -ne 0) { throw 'Client checks failed.' }
    $application = 'src/Claudexor.Windows/bin/Release/net10.0-windows/Claudexor.Windows.dll'
    & $sdk $application --preview --verify-ui
    if ($LASTEXITCODE -ne 0) { throw 'UI checks failed.' }
    Get-Content artifacts/ui-checks.txt
    $scenes = @(
        @{ Name = 'dark'; Flags = @() },
        @{ Name = 'light-workspace'; Flags = @('--light', '--workspace') },
        @{ Name = 'narrow'; Flags = @('--narrow', '--empty') },
        @{ Name = 'settings'; Flags = @('--settings') },
        @{ Name = 'options'; Flags = @('--options') },
        @{ Name = 'accounts'; Flags = @('--accounts') },
        @{ Name = 'attachments'; Flags = @('--attachments') }
    )
    foreach ($scene in $scenes) {
        $sceneFlags = $scene.Flags
        & $sdk $application --preview @sceneFlags --render "artifacts/preview-$($scene.Name).png"
        if ($LASTEXITCODE -ne 0) { throw "Render failed: $($scene.Name)" }
    }
    Write-Output 'Build, client checks, UI checks, and seven WPF renders passed. Screenshots are in artifacts/.'
} finally { Pop-Location }
