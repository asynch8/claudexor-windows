# Desktop UI porting map

Reference checkout: `../claudexor`.
Reference commit: `11123517b029e2907e4f69c6dbb9d35adc8bfdc2` (`3.22.0`).

The current SwiftUI source takes precedence over older marketing screenshots.
In particular, `AccountsPopover.swift` replaced the expanded quota sidebar with
a compact bottom-left accounts trigger. The Windows sidebar also shows usage bars.

## Source mapping

Source paths below are under `apps/macos/ClaudexorApp/Sources/ClaudexorApp`.

| Upstream source | Windows implementation |
| --- | --- |
| `RootView.swift` | `MainWindow.xaml`: toolbar, offline state, workspace toggle |
| `ThreadsScreen.swift` | Floating 280px sidebar (240–360px resize range), composer |
| `ThreadsScreen+List.swift` | Thread title/subtitle rows, archived/trash affordances |
| `ThreadsScreen+Conversation.swift` | 680px centered column, empty state and input copy |
| `TurnCard.swift` | Right-aligned user bubble, answer card, expandable receipt |
| `ComposerChips.swift` | Mode/project/harness/account/access controls |
| `ComposerOptionsPopover.swift` | `ComposerOptions.cs`: per-turn option layout |
| `AccountsPopover.swift` | Compact footer and `AccountsView.cs` |
| `ThreadWorkspacePanel.swift` | Changes / Artifacts / Evidence inspector |
| `OpsScreens.swift`, `SettingsScreen+GeneralSections.swift` | Seven settings tabs |
| `DesignTokens.swift`, `docs/DESIGN_SYSTEM.md` | `Theme.xaml`, `Appearance.cs` |
| `HarnessLogoData.swift` | Imported vector paths in `Resources/harness-marks.json` |

The upstream MIT notice is in `licenses/claudexor-MIT.txt`. Brand mark provenance
is recorded in upstream `HarnessLogoData.swift` (simple-icons and svgl).

## Implemented interaction

Toolbar actions, thread selection, new draft, composer menus, appearance changes,
sidebar resizing, expandable activity, workspace visibility and tabs, settings
navigation, and the accounts/options popovers operate locally. Sample data is
available only under the explicit `--preview` switch and labeled in the window.

Live mode discovers/connects to a daemon, performs protocol checks, lists
registered projects and threads, and reads selected conversations and run output.
The API source is `ClaudexorKit/GatewayClient.swift`, `GatewayProtocol.swift`,
`ThreadModels.swift`, and `RunDetailModels.swift`. Live mode never uses preview
rows or sample quotas. A remote project path is not treated as a Windows path.

Live execution now follows `CreateThreadRequest`, `ThreadTurnRequest`, `RunScope`,
`PaidBudget`, and the control schema: first-message thread creation, turn submission,
queued responses and cancellation. `SSEParser.swift`, `GatewayClient.swift`, and
`AppModel+Streams.swift` inform bounded SSE framing, snapshot cursors, resumed
subscriptions, duplicate suppression, bounded reconnects, and final reconciliation.
Events trigger coalesced snapshot refreshes (250 ms); polling remains as fallback.
The receipt shows the latest 200 server-projected timeline entries. Existing turn
cards update in place so expanded receipts survive incoming events.
Primary harness and access changes persist through the upstream thread PATCH.
Rename, archive/unarchive, trash and restore use server-returned lifecycle state.
Project labels include the complete root to distinguish equally named projects.
POST requests use UUID idempotency keys; ambiguous writes are not silently retried.
Navigation during thread creation does not submit the old draft to a new selection.

## Remaining parity gaps

- Native Windows material treatment: currently the source's solid surface
  fallback, with outline equivalents for SF Symbols and Windows caption controls.
- Folders, permanent purge, persistent drafts, and appearance preference storage.
- Direct event-to-text reduction (current SSE invalidates snapshots), global
  journal synchronization, structured questions, refused-turn retry, and plan
  actions. A failed snapshot read still requires reopening the conversation;
  the run SSE transport retries transient stream failures up to five times.
- Full composer parity: configurable strategy widths, model/effort catalogs,
  sticky harness-pool editing, and exact per-mode options. Best-of uses width two.
- Harness/model catalogs, real quota, API-key secret entry, account deletion,
  and automatic account-switching policy editing. Subscription registration,
  enable/disable, daemon login, and account selection are connected.
- Settings reads/writes beyond connection setup; unsupported controls explain
  their unavailable state.
- Workspace data, diffs, artifacts, evidence, review/apply, and remote terminal.
- Attachments, screen capture, image previews, full Markdown and tables. The
  current bounded text renderer supports headings, emphasis, bullets, and code.
- Live daemon acceptance and manual native-window interaction/accessibility QA.

Do not label this a complete 1:1 port until those gaps are closed. Preserve the
upstream semantics while wiring them: unknown quota/cost stays unknown, outcomes
come from the daemon, and preview actions never masquerade as execution.

## Validation

### Subscription usage

Accounts displays `/v2/quota` snapshots by exact harness/profile/native-credential
identity. Each vendor window shows usage, remaining percentage, reset time,
model scope and cooldown when reported. Unknown values stay unknown, stale
readings retain their observation timestamp, and refresh pacing is disclosed.
Recheck performs `POST /v2/quota`; ordinary loads use GET. Run receipts label
known USD amounts as cash, independently of subscription quota.

Conversation presentation deliberately differs from macOS's collapsed receipts:
assistant prose is always visible, with activity and run metadata beneath it.
The canonical primary output wins; otherwise typed `message` timeline rows form
the reply. Only consecutive deltas from the same attempt concatenate verbatim,
and competing attempts require a declared winner. Thinking/tool rows stay out
of assistant prose. Snapshot replacement avoids replay duplication; auto-scroll
follows replies only while the reader remains near the bottom. Missing terminal
output is stated explicitly. The empty conversation now invites a question or
project rather than explaining internal execution mechanics.

### Stock daemon compatibility

The Windows client uses the public control API. Claudexor owns process
launches and shutdown. Version 3.22.0 may flash console windows during probes
or report a failed run after producing an answer. Keep the reported run state
visible alongside any available reply.

Run `dotnet run --project tests/Claudexor.Client.Tests -- --stock-smoke` with
a running daemon to check discovery, handshake, threads, accounts, cached
quota and readiness without submitting a turn or changing accounts.

### Harness settings

Harness settings now use the daemon's typed `readiness`, `routableIntents`, Git
capability and `setupLogin` projection. The macOS `harnessDoctorGroup` and
`HarnessReadinessCard` supply the title, hierarchy, aligned rows, fixed status
anchor, compact details and Setup/Manage/Recheck/Copy raw actions. Account setup
requires a passing binary check and `in_app` login capability before enabling
registration, with a fresh check before a write. Missing or legacy capability
data stays unavailable. `--preview --harnesses --render <path>` renders the
settings page with explicitly labeled fixtures for missing, signed-out and ready
harnesses. Per-harness defaults and complete native auth-sheet parity remain pending.

Setup now follows `AuthSheetHeader`, `AuthSheetReadinessPanel` and
`AuthSheetAccountsPanel`: a family heading and Done action, doctor readiness,
Accounts/Recheck, empty-family Sign in, optional account name and Add & log in,
then the supported family's API-key fallback panel. Bootstrap login omits
profileId and follows the daemon-resolved default account. Key storage uses the
managed secret slot, clears the password field after confirmed storage, and
refreshes exact API-key readiness followed by the harness projection. Active
login controls appear only after a job is selected. Fixture checks render this
surface to `artifacts/auth-sheet.png`; live vendor login is still unverified.

Account setup follows `CredentialProfileModels.swift`, `GatewayClient+Setup.swift`,
`SetupModels.swift`, and `AccountsPopover.swift`. The Windows account window uses
the daemon's registry rows and two-second setup snapshots. It supports browser
links/device codes, one-time input, cancellation, allowed deadline extension,
termination reconciliation, and resuming active jobs. Login disclosures disappear
outside the daemon's awaiting-user phase. Setup SSE and exact popover/sheet parity
remain pending; the separate owned window keeps login available across navigation.

`scripts/verify.ps1` builds Release, checks the HTTP contract, UI state transitions,
and actual window submission/cancellation/navigation against an injected fixture
HTTP handler (no real agent execution), then produces WPF renders for dark, light/workspace, narrow,
settings, composer options, and accounts. The renders are under ignored
`artifacts/`; no native desktop screenshot permission is needed to render the
app's own visual tree. This does not verify OS material behavior or replace a
live-engine acceptance test.
