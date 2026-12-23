param(
    [string]$CodexPath,
    [switch]$Restart,
    [switch]$CheckOnly
)
$ErrorActionPreference = 'Stop'
# Prefer a complete npm package; the desktop app's bundled CLI is not standalone.
if (-not $CodexPath) {
    $npmCommand = Get-Command npm.cmd -ErrorAction SilentlyContinue
    if ($npmCommand) {
        $packageRoot = & $npmCommand.Source root -g
        if ($LASTEXITCODE -eq 0) {
            $entry = Join-Path ($packageRoot | Select-Object -Last 1) '@openai/codex/bin/codex.js'
            if (Test-Path -LiteralPath $entry -PathType Leaf) { $CodexPath = $entry }
        }
    }
}
if (-not $CodexPath -or -not (Test-Path -LiteralPath $CodexPath -PathType Leaf) -or [IO.Path]::GetExtension($CodexPath) -notin @('.exe', '.js')) {
    throw 'Install the standalone package in Windows using npm.cmd install -g @openai/codex@latest, or supply -CodexPath for a packaged CLI.'
}
$CodexPath = (Resolve-Path -LiteralPath $CodexPath).Path
if ($CodexPath -like '*\OpenAI\Codex\bin\*') {
    throw 'The desktop-bundled Codex binary is not a standalone package. Install @openai/codex with Windows npm.'
}
if ([IO.Path]::GetExtension($CodexPath) -eq '.js') { & node.exe $CodexPath --version }
else { & $CodexPath --version }
if ($LASTEXITCODE -ne 0) { throw 'The selected Codex executable failed its version check.' }
Write-Output "Packaged Codex: $CodexPath"
if ($CheckOnly) { return }
$daemonCommand = (Get-Command claudexor.cmd -ErrorAction Stop).Source
$previousCodexBin = $env:CLAUDEXOR_CODEX_BIN
try {
    $env:CLAUDEXOR_CODEX_BIN = $CodexPath
    if ($Restart) {
        & $daemonCommand daemon stop
        if ($LASTEXITCODE -ne 0) { throw 'Daemon stop failed; no replacement daemon was started.' }
    }
    & $daemonCommand daemon start
    if ($LASTEXITCODE -ne 0) { throw 'Daemon start failed.' }
    if (-not $Restart) { Write-Output 'If a daemon was already running, rerun with -Restart when no tasks are active so it inherits the Codex path.' }
} finally { $env:CLAUDEXOR_CODEX_BIN = $previousCodexBin }
