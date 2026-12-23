# Claudexor for Windows

A WPF port of the desktop UI in `../claudexor/apps/macos`, based on upstream
`3.22.0` at `11123517b029e2907e4f69c6dbb9d35adc8bfdc2`.

The UI follows the source's floating thread sidebar, 680-pixel conversation
measure, message/answer cards, persistent composer, accounts popover, toolbar,
thread workspace, and seven settings tabs. Colors, spacing, corner radii,
product labels, and harness vector marks come from the upstream implementation.

This is an **incomplete port**. Live integration connects to the daemon, creates
threads, submits turns, refreshes run output, and cancels running turns. Rename,
archive/unarchive, and recoverable trash/restore use the engine's lifecycle API.
Run SSE subscriptions resume after disconnects and drive coalesced output/activity
refreshes. Account registration and daemon-hosted subscription login are connected.
Engine settings writes, attachments, and workspace changes are not connected yet.

## Try the UI

```powershell
./run.ps1 -Preview
```

Preview mode uses explicitly labeled local sample conversations and accounts.
You can switch threads, start a draft, try the composer, expand activity,
open the workspace, change appearance, and navigate settings. Preview Send adds
a clearly disclosed local preview turn; it never calls a coding agent.

```powershell
./run.ps1 -Preview -Light -Workspace
```

The launcher uses the repository-local SDK in `.tools/dotnet` if available,
otherwise `dotnet` on PATH. Other machines need the .NET 10 SDK on Windows.
Builds use Release so an older Debug prototype can remain open during development.

## Connect to the engine

For a new Windows installation, follow [Daemon setup and optional Windows fixes](docs/WINDOWS-DAEMON.md).
The client uses the stock control API. The optional patch for Claudexor 3.22.0
addresses console flashes and Codex shutdown failures.

Start an installed engine with `claudexor daemon start`, then run:

```powershell
./run.ps1
```

The app discovers the local daemon on startup. If it is offline, open
**Settings → Connections** to reconnect or supply a loopback endpoint and token.
WSL/remote daemons require a local port forward and manual connection details.

Discovery reads `control-api.json` and the sibling `token` from
`%USERPROFILE%/.claudexor/v3/daemon/`, or `%CLAUDEXOR_CONFIG_DIR%/daemon/`.
Tokens are held in memory. Redirects and HTTP proxy use are disabled.

### Set up accounts

Start with **Settings → Harnesses**. The Harness Doctor & Auth card displays
daemon-host installation, Git, authentication and routing checks before setup.
Use **Recheck** after installing a missing CLI, then **Setup** or **Manage** for
that harness. **Accounts** at the lower left also checks these prerequisites.
Opening Accounts reuses the current connection's account and readiness data.
Select **Recheck** to run fresh checks if readiness is unknown or has changed.
Account creation stays disabled until installation and in-app login support are
verified, and is checked again before any registration request. Optionally name
the account, and click **Add & log in**. Follow the displayed sign-in link/device
code. If the daemon requests a one-time code, paste it into the protected input.
Wait for the daemon's verification result before sending another turn.

Login executes on the daemon host, including when connected through WSL or a
remote tunnel. The harness must be installed there. No vendor credentials are
read from the Windows filesystem. Login jobs refresh every two seconds; closing
the window leaves the daemon job running and **Resume** reattaches to it. Cancel,
extend (when allowed), and termination reconciliation use the daemon setup API.
The account list shows availability, verification source, and disclosed identity.
Enable/disable controls routing; select a harness in the composer to pin a loaded
account, or leave **Automatic** to let the engine choose. Subscription usage
appears in the sidebar and Accounts. Harness setup supports API-key fallback.
Account deletion and auto-switch policy editing remain pending.

The transport negotiates protocol **3** using `/v2/handshake`; `/v2` is the
upstream's intentional route prefix. Recovery-only engines are displayed as
unavailable for product operations. Active runs subscribe from their snapshot
cursor, resume with `Last-Event-ID`, and refresh final content after a terminal
event. Event bursts coalesce into at most four snapshot refreshes per second.
Fallback polling runs every two seconds before a stream attaches and every ten
seconds afterward. The thread list refreshes on connection and local lifecycle
actions; global journal synchronization is still pending.

The first Send creates a thread with the selected registered project (or no
project for Ask). Project paths remain engine-host paths. Composer options map
to the upstream turn request, including mode, primary harness, access, web,
budget, auth route, and Agent strategies. Best-of currently uses two candidates.
A queued response is accepted without inventing a run ID; Stop becomes available
when the engine binds an active run. POST requests carry idempotency keys and
are never automatically retried after an ambiguous failure.

Choose Ask, Plan, or Agent in the composer. For a new projectless draft, choosing
Plan or Agent opens the registered-project picker. Existing threads keep their
original project. Mode changes apply to subsequent turns while the thread stays
open; reopening a thread restores its engine default. If no projects
are registered, choose **Add project…** in the picker. Browse for an existing
local folder or enter a folder path on the engine host, then select **Add project**
to register it and select it for the draft. This registers an existing folder;
it does not create a directory or initialize a Git repository.
The sidebar's Filters menu filters active and archived threads by project and by
creation or update date (today, seven days, or thirty days), sorted newest first
on the selected date field. Filters apply to the loaded thread list and reset on
app restart. Title and content search remain pending.

## Verify

```powershell
./scripts/verify.ps1
```

This builds the app, runs the client contract tests and in-process WPF interaction
checks, and renders six review images into `artifacts/`. Rendering uses the actual
WPF visual tree, not an HTML mockup or an illustration.

Shortcuts: **Ctrl+N** new thread, **Ctrl+,** settings, **Ctrl+Enter** Send.

## Structure and porting status

- `src/Claudexor.Windows`: WPF views, shared theme, controls, presentation state.
- `src/Claudexor.Client`: daemon HTTP transport and discovery.
- `tests/Claudexor.Client.Tests`: executable transport contract checks.
- [Porting map](docs/PORTING.md): upstream source mapping, parity gaps, and validation.
- [Upstream license](licenses/claudexor-MIT.txt): retained for translated UI and marks.

The platform adaptation currently uses solid material fallbacks, Windows caption
buttons, Segoe UI, and Ctrl shortcuts. macOS Liquid Glass and SF Symbols are not
reproduced exactly. Full behavioral parity is still pending.
