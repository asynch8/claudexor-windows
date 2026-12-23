# Windows daemon setup

Use Windows PowerShell or PowerShell 7 from the repository root. Install Git for
Windows, the .NET 10 SDK and Node.js with npm. The tested Node version was
24.18.0. Use the same Windows account and Node installation for all steps.

## Install the stock packages

For a new installation with Codex, run the following. Skip installation if
these versions are already present. If upgrading or replacing an existing
daemon, wait until it is idle and stop it first.

```powershell
npm.cmd install -g claudexor@3.22.0 @openai/codex@0.161.0
./scripts/start-windows-daemon.ps1 -CheckOnly
```

The launcher selects the standalone Codex package through
`CLAUDEXOR_CODEX_BIN` for the daemon process. It also accepts
`-CodexPath` with an absolute path to a packaged CLI .js or .exe file.
For a stock daemon without Codex, use `claudexor.cmd daemon start`.

## Optional Windows fixes for 3.22.0

The [patch](../patches/claudexor-3.22.0.patch) changes four compiled files
in the global npm installation. It affects all clients using that daemon.
It hides the Codex quota and effort probes, avoids detached Windows consoles
in the shared process launcher, and gives a settled Codex session with no
active goal or background work two seconds to exit after closing stdin.
Cancellation and timeout retain forced cleanup. An abnormal exit still fails.

Review the patch first. If the daemon is running, check
`claudexor.cmd daemon status`, wait for queued and active work to finish,
then run `claudexor.cmd daemon stop`. Close the Windows client before restart.

```powershell
$package = Join-Path (npm.cmd root -g) 'claudexor'
node ./scripts/daemon-patch.mjs check $package
node ./scripts/daemon-patch.mjs apply $package
node ./scripts/daemon-patch.mjs check $package
```

Expect `patched` on the final check. The tool verifies package versions and
SHA-256 hashes, tests changes on temporary copies, then verifies each write.
Repeating apply is safe. Unknown or mixed files are rejected. Keep any local
edits separately. Reinstalling or updating npm packages can remove these fixes.
Do not apply this patch to newer releases.

## Start and verify

```powershell
./scripts/start-windows-daemon.ps1
claudexor.cmd daemon status
dotnet run --project tests/Claudexor.Client.Tests -- --stock-smoke
./run.ps1
```

The smoke check uses the configured local daemon without sending a model
request. Open **Settings → Harnesses**, choose **Recheck**, then set up
Codex if needed. Use **Ctrl+N**, select **Ask** and **Codex**, and send a
short prompt to test a real run. This consumes subscription quota. Confirm
the reply appears and Run details reports success.

## Roll back

Wait for the daemon to be idle. Run the following from the repository root.

```powershell
$package = Join-Path (npm.cmd root -g) 'claudexor'
claudexor.cmd daemon stop
node ./scripts/daemon-patch.mjs revert $package
node ./scripts/daemon-patch.mjs check $package
./scripts/start-windows-daemon.ps1
```

Expect `stock` after reverting. If an interrupted installation left mixed
files, reinstall the pinned npm package after saving any custom edits.
