# Net-Vanguard fix plan

How we get from the current prototype to a releasable v0.2. The one new feature included is one-click block (2.6); the rest wait until after v0.2.

- **Based on:** a read-through of commit `d5d183a`. Parts marked **Done** have been fixed since.
- **Standards:** the maintainer's own coding standards (`DEV-BIBLE`, not public). The table below says what each one asks for.
- **Working rule:** one work package per pull request, unless a package says otherwise.

## Standards used

| Code | DEV-BIBLE file | What it asks of this project |
|---|---|---|
| **PRIN** | `Coding/principles.md` | Clear boundaries, no duplicated rules, no dead code, small scoped changes |
| **NAME** | `Coding/naming-and-organization.md` | Names that state meaning and units; follow C# conventions |
| **API** | `Coding/function-and-api-design.md` | Explicit contracts; parameter objects instead of long argument lists |
| **ERR** | `Coding/errors-and-security.md` | Never hide failures, validate IPC input, least privilege, timeouts |
| **TEST** | `Coding/documentation-and-testing.md` | Test behaviour, edge cases and failures; update docs with the change |
| **UI-V** | `UI/visual-design.md` | Accurate labels and units, no cards inside cards, consistent colours |
| **UI-M** | `UI/motion.md` | Loading indicators run only while something is loading |
| **UI-QA** | `UI/quality-assurance.md` | Cover empty, loading, error and offline states; keyboard and contrast |
| **WEB-P** | `Web/production-standards.md` | Only the general parts: CI, locked dependencies, logs, migrations, form errors |
| **WEB-L** | `Web/privacy-consent-and-legal.md` | Only the general part: accurately describe the data we store |

The SEO, cookie, analytics and launch-checklist guidance does not apply to a desktop app. The 44 px targets and CSS in `UI/dropdown-menus.md` are web-specific; the native WinUI `ComboBox` is enough here.

## Decisions to confirm

Work can start with the recommended choice. Each decision must be settled before the package that needs it.

| # | Decision | Recommendation | Needed by |
|---|---|---|---|
| D1 | What identifies an app in a limit? | Its full executable path. Names are ambiguous, and the firewall needs a path anyway. | 1.2 |
| D2 | When does a quota reset? | Count from when the limit was created, with a manual reset. Add monthly resets in v0.3. | 1.4 |
| D3 | What do we do with domain and adapter limits? | Remove them from the UI and reject them in the daemon until they can be enforced. | 1.2 |
| D4 | Who may change firewall rules and limits? | Administrators, plus members of a local group the installer creates. Other users can only view. | 3.1 |
| D5 | Which installer? | A signed MSI, because it can register a Windows service and clean up on uninstall. | 3.3 |

## Phase 0: a safe base to work from

### 0.1 Reproducible build and real CI checks
- **Done:** exact package versions, the .NET 10 SDK pinned in `global.json`, the tests in the solution, and CI that builds and tests every pull request.
- **Done:** releases are tested first, built for all architectures, and prepared as one draft with checksums and a signed build record.
- Commit NuGet lock files. Check first that they stay the same between SDK updates and between building and publishing.
- Add `.editorconfig`. Fix naming only in files we are already changing.
- Delete `UnitTest1.cs` and the unused `NetworkConnection`, `NetworkProfile` and `BandwidthLimitKbps`.
- **Standards:** WEB-P (locked dependencies, CI), PRIN (dead code), NAME.
- **Done when:** a clean clone builds and passes tests locally and in CI with locked versions.

### 0.2 Move to .NET 10
- .NET 8 support ended in November 2026. Update all four projects, the runtime in `ci.yml`, the README, CONTRIBUTING, and the `net8.0` path in `BackgroundServiceController.cs`.
- Moved up from phase 3 so that later fixes are tested on the runtime we will ship. If the chart or WinUI packages block it, carry on with phase 1 and return to this before release.
- **Standards:** WEB-P (current dependencies), TEST (docs change with code).
- **Done when:** everything builds on .NET 10, and each page opens and works in a manual check.

### 0.3 Make the daemon testable
- Move the quota decisions out of `QuotaTrackingEngine` into logic with no firewall or PowerShell calls.
- Put a small interface around running commands, and inject the clock (`TimeProvider`).
- Let tests trigger an aggregation cycle without reflection.
- **Standards:** TEST (design for testability), PRIN (separate logic from I/O).
- **Done when:** quota and throttle decisions can be tested without admin rights.

## Phase 1: make it correct

### 1.1 Never block more than intended (do this first)
- **Problem:** if an app's path is unknown, the quota rule is created without an app and blocks all outbound traffic.
- **Change:** refuse to create a quota block without a valid full path, and report the limit as "cannot enforce". For manual rules with no path, require an explicit "applies to all apps" confirmation.
- **Files:** `QuotaTrackingEngine.cs`, `WindowsFirewallService.cs`, `FirewallPage.xaml(.cs)`.
- **Standards:** ERR (secure defaults, enforce invariants near the data).
- **Done when:** tests prove that an empty or invalid path never reaches the firewall as a quota rule.

### 1.2 One limit contract, one client
- **Problem:** the Dashboard sends `ProcessName` while the daemon expects `TargetName`. The same pipe code exists three times. `chrome.exe` does not match `chrome`.
- **Change:**
  - Move the command payloads into `NetVanguard.Core` and use them on both sides.
  - Route everything through `CommandClientService`; delete the pipe code in `MainViewModel` and `LimitsViewModel`.
  - Identify apps by full path (D1), chosen from running apps or a file picker.
  - Rename `ThrottleLimitBps` to `UploadLimitBytesPerSecond`, so the unit is clear.
  - Reject unknown fields, empty targets, zero or negative values, and unsupported target types (D3).
- **Standards:** PRIN (centralize rules), API (explicit contracts), NAME (units), ERR (validate IPC).
- **Done when:** a limit set from either page appears in the daemon with the same values, and bad messages return a clear error.

### 1.3 Safe, working throttling
- **Done:** app names and values reach PowerShell as data, never as script text. Only modules that come with Windows are loaded, a script that takes too long is stopped, and failures are logged with their reason.
- **Problem:** bytes are sent as bits, and the app name lacks `.exe`.
- **Change:**
  - Convert to bits (×8) in one place, and match on the full path.
  - Show a failed limit in the app, not only in the log.
  - Build policy names that Windows accepts. It refuses characters such as `(` and `[`, which app names can contain.
  - Re-apply when a limit's value changes; today only the first value is used.
  - Remove leftover `NV_Throttle_*` policies on startup.
  - Label it **upload limit**: Windows QoS policies only limit outbound traffic.
- **Files:** `QosThrottlingService.cs`, `QuotaTrackingEngine.cs`, both limit dialogs.
- **Standards:** ERR (injection, timeouts, no false success), UI-V (accurate labels).
- **Done when:** a measured upload stays near its limit.

### 1.4 Quotas that survive and can be undone
- **Done:** limits and quota usage are saved in SQLite. Usage is counted across all processes with the same name. Deleting or raising a quota lifts its block, also after a restart. Unblocking an app restarts its exceeded quota from zero.
- **Left to change:** identify apps by path instead of name (D1). Compare saved speed limits with the QoS policies that actually exist.
- **Depends on:** 1.1, 1.2, and D2.
- **Standards:** PRIN (invariants in one place), TEST (boundaries), ERR (partial failure).
- **Done when:** tests cover several processes sharing a quota, restart, exact-limit, delete and raise.

### 1.5 Count all traffic
- **Done:** IPv6 events are captured. The local side is found by comparing addresses with this PC's own, so the order in receive events does not matter.
- **Left to check:** compare known IPv4 and IPv6 downloads with the totals shown.
- **Files:** `EtwMonitorService.cs`, `TrafficAggregationService.cs`.
- **Standards:** TEST (representative cases), UI-QA (accurate values).
- **Done when:** known IPv4 and IPv6 transfers show the right app, direction, remote address and approximate size.

### 1.6 Failures are visible and recoverable
- **Problem:** one exception ends the update loop for good, and capture startup errors are lost in a background task.
- **Change:**
  - Isolate enforcement, saving and broadcasting, so one failing does not stop the others.
  - Observe the capture task; restart it with a limited, increasing delay.
  - Return firewall read errors instead of an empty list.
  - Replace `Console.WriteLine` (done, using OTLP JSON lines files) and the remaining empty `catch` blocks with structured logging.
  - Add a health status command: capture, database and enforcement.
- **Standards:** ERR (no silent failure, retry limits), WEB-P (structured logs, health checks).
- **Done when:** tests with a failing database and firewall show monitoring continuing and health reporting the fault.

## Phase 2: make it stable and honest

### 2.1 Show real speeds
- **Problem:** the graph plotted running totals (fixed: the daemon now sends the measured speed). "Blocked" is always 0.
- **Done:** per-second values for the graph and every row, zero when traffic stops, columns labelled speed or total, and a KB/MB or KiB/MiB preference.
- **Left to change:** hide "Blocked" until it is measured.
- **Standards:** UI-V and UI-QA (units and values must be accurate).
- **Done when:** a steady transfer draws a flat line, and stopping it returns the graph to zero.

### 2.2 Bounded memory, disk and messages
- **Done:** processes are identified by ID plus start time, so a reused ID never credits the wrong app. Closed processes and addresses are dropped after an hour without traffic, at most 1,000 addresses are kept, and only changed rows are saved.
- **Left to change:** limit the DNS lookups in flight. Lifetime totals for each address are still kept forever, so give them a maximum age.
- **Standards:** ERR (resource exhaustion), PRIN (predictable behaviour).
- **Done when:** an overnight run shows stable memory, message size and disk writes.

### 2.3 Reliable updates between daemon and app
- **Problem:** live lists are changed while being serialized. Every Dashboard visit adds another listener competing for one pipe. One stalled client can block all commands.
- **Change:**
  - Publish read-only snapshots, separate from the UI models.
  - Use one long-lived traffic client for the whole app, with length-prefixed messages.
  - Handle commands concurrently, with size limits and timeouts. Add a protocol version.
- **Standards:** ERR (races, timeouts), PRIN (separate concerns), API (compatibility).
- **Done when:** repeated navigation leaves one listener, and a stalled client does not delay another.

### 2.4 Change the right firewall rule
- **Problem:** rules are matched by name, but Windows allows duplicate names.
- **Change:** only edit or delete Net-Vanguard rules, each with a unique generated name. Show other rules as read-only until exact matching is proven. Confirm before deleting.
- **Standards:** ERR (explicit, auditable security actions), API (contracts).
- **Done when:** with two same-named rules, neither is changed by mistake.

### 2.5 Interface states and accessibility
- **States:** show daemon offline, reconnecting, empty and failed states, each with a next step. Show success only after the daemon confirms it.
- **Input:** replace `long.Parse` with checked number inputs, show the error beside the field, and keep what the user typed.
- **Wording:** "Destroy Limit Constraint" → "Delete limit", "Deploy New Constraint" → "Add limit", "Network Showcase" → "Network activity".
- **Visuals:** flatten the cards inside the detail pane. Replace the hard-coded colours (35 lines across four pages) with theme colours.
- **Accessibility:** use a proper selector for the view switcher, which currently shows selection by colour alone. Add accessible names; there are none now. Check keyboard, Narrator, high contrast and 200% scaling.
- **Standards:** UI-V, UI-M, UI-QA, WEB-P (form errors).
- **Done when:** the UI-QA completion criteria pass in light, dark and high contrast.

### 2.6 One-click block and unblock
- **Goal:** the most direct form of control, and a must-have for v0.2.
- **Done:** a Block/Unblock button in the Dashboard's detail panel. It creates or removes Net-Vanguard rules for that app's full path, both directions, and shows the state read back from Windows. Unblocking also removes a quota's block. A block follows an app whose folder name changes with each update, from the first traffic seen from the new version.
- **Left to change:** mark blocked apps in the list, and list them even when they have no traffic. Warn when Windows Firewall itself is off. Check with a real app that blocking works and survives a restart.
- **Depends on:** 1.1, 1.2 and 2.4.
- **Standards:** ERR (no false success), UI-V (unambiguous labels), UI-QA (pending and failed states).
- **Done when:** blocking an app stops its new connections, unblocking restores them, and the state is still right after a restart.

## Phase 3: make it shippable

### 3.1 Least privilege
- Stop the app from elevating itself; only the daemon runs with high privileges.
- Set explicit pipe permissions, block remote connections, and check the caller's identity for every command that changes something (D4).
- Have the app verify that the pipe belongs to the real service. Log who changed what.
- **Depends on:** 1.3, because the injection fix must land before standard users can connect.
- **Standards:** ERR (least privilege, access control, auditability).
- **Done when:** a standard user can view traffic, and unauthorised changes are refused and logged.

### 3.2 Windows service and data location
- Run the daemon as a Windows service with automatic start and restart on failure. Until then the app starts it without a window, watches it, and offers a restart from the banner and the tray.
- Point the app's start, stop and restart (`BackgroundServiceController`) at the service. Decide whether Quit should still stop monitoring.
- **Done:** the database is in `ProgramData\NetVanguard\data`, with restricted access, and an existing one is copied across. An optional setting starts the app in the tray at sign-in, using a scheduled task.
- A service would replace that task: it also covers the time before sign-in, and needs no elevated app in a folder that other programs can change.
- Add numbered database migrations with a backup.
- **Standards:** WEB-P (migrations, logs), ERR (protect data at rest).
- **Done when:** monitoring survives a reboot and a forced crash, and old data is still there after an upgrade.

### 3.3 Installer and release
- Install the app and daemon in separate folders. Side by side, the daemon crashes on start, because each needs a different build of `CommunityToolkit.Mvvm.dll`. Check the current release zip for this too.
- Build a signed installer that registers the service (D5). Uninstall removes our firewall rules, QoS policies and service, and asks whether to keep the data.
- Test the x86 and ARM64 builds on real devices, or stop offering them.
- **Standards:** WEB-P (delivery, rollback), ERR (secure defaults).
- **Done when:** install, upgrade and uninstall pass on clean Windows 10 and 11 machines.

### 3.4 Documentation and privacy
- **Done:** the README matches the current behaviour, says what is stored, where and for how long, and lists the known limitations. `SECURITY.md` and the Code of Conduct have a private contact route.
- Let users delete their history from Settings, and update the README when they can.
- **Standards:** TEST (docs are part of the change), WEB-L, UI-V (no unsupported claims).
- **Done when:** every README claim matches tested behaviour.

## Order

```text
0.1 -> 0.2 -> 0.3
               |
               +-> 1.1 -> 1.2 -> 1.3 -> 1.4
               +-> 1.5
               +-> 1.6
                      |
        2.1  2.2  2.3  2.4 -> 2.5 -> 2.6
                      |
        3.1 -> 3.2 -> 3.3 -> 3.4 -> v0.2
```

1.1 is small and prevents the worst outcome, so it can go in before phase 0 if needed.

## Every pull request

- [ ] A test fails before the fix and passes after it, or the PR says why that is not possible.
- [ ] Failure paths are handled, and nothing reports success before it has happened.
- [ ] Input from the pipe, files and users is validated.
- [ ] No unrelated refactoring, commented-out code or unused code.
- [ ] Docs are updated with the behaviour.
- [ ] UI changes were checked running, with keyboard, in light and dark.
- [ ] The PR says what was and was not verified, including checks that need admin rights.

## Release gate for v0.2

- All packages above are done, with no known way to block unintended traffic.
- Tests pass in CI, and the admin-only checks pass on a clean machine.
- An overnight run shows no crash, stall or steady growth.
- Install, upgrade, reboot and uninstall all work.

## Not in this plan

Alerts, history, ask-to-connect, firewall profiles and domain blocking come after v0.2. Download limits and domain blocking probably need the Windows Filtering Platform, which should be its own design decision.
