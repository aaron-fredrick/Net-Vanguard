<div align="center">

# Net-Vanguard

**See which Windows apps use your network, set data quotas, and block them in one click.**

[![CI](https://github.com/aaron-fredrick/Net-Vanguard/actions/workflows/ci.yml/badge.svg)](https://github.com/aaron-fredrick/Net-Vanguard/actions/workflows/ci.yml)
[![CodeQL](https://github.com/aaron-fredrick/Net-Vanguard/actions/workflows/codeql.yml/badge.svg)](https://github.com/aaron-fredrick/Net-Vanguard/actions/workflows/codeql.yml)
[![License: PolyForm Noncommercial](https://img.shields.io/badge/license-PolyForm%20Noncommercial%201.0.0-blue)](LICENSE)

</div>

> [!NOTE]
> Net-Vanguard is in early development and has no stable release yet. Read the [known limitations](#known-limitations) before relying on it.

## Features

- **Live traffic per app:** download and upload speed, totals, process ID and path, over IPv4 and IPv6.
- **Other views:** traffic by network adapter and by remote address.
- **One-click block:** cut an app off from the internet. The block follows the app when an update moves it to a new version folder.
- **Data quotas:** block an app when it has used a set amount. Quotas and usage survive a restart.
- **Block sites and addresses:** block a domain, IP address or range for every app, in both directions.
- **Firewall rules:** view, search, add, turn off and delete Windows Firewall rules.
- **Runs in the tray:** closing the window keeps monitoring going. Starting with Windows is optional.
- **Your choice of display:** light or dark theme, and MB or MiB.

Net-Vanguard installs no driver. It reads traffic events from Windows itself (Event Tracing for Windows) and blocks through Windows Firewall.

## Getting started

There are no downloads yet, so you need to build it from source.

### Requirements

- Windows 10 version 2004 (build 19041) or later, or Windows 11. Only 64-bit Windows 11 has been tested so far.
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) to build
- [.NET 8 Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) to run
- An administrator account

Visual Studio is optional.

### Build and run

```powershell
git clone https://github.com/aaron-fredrick/Net-Vanguard.git
cd Net-Vanguard
dotnet build NetVanguard.Daemon
dotnet run --project NetVanguard.App
```

Windows asks for administrator rights, which are needed to read traffic and change the firewall. The app starts and stops its background service for you.

To quit completely, right-click the tray icon and choose **Quit**. The background service also stops by itself if the app ends in any other way.

### Remove it

1. Unblock the apps and sites you blocked, and delete your quotas. Blocks are Windows Firewall rules, so they stay in place after Net-Vanguard is gone.
2. Turn off **Start with Windows** in Settings.
3. Quit from the tray icon, then delete the program folder and `C:\ProgramData\NetVanguard`.

## Privacy

Everything stays on your PC. There is no account, telemetry or advertising.

| What | Where | Kept for |
|---|---|---|
| App names, contacted addresses, traffic totals, limits | `C:\ProgramData\NetVanguard\data` | Until you delete it |
| Logs, which can include app names and paths | `C:\ProgramData\NetVanguard\logs` | Up to 14 days |

To show names instead of numbers, Net-Vanguard looks up the addresses your apps contact. Those lookups go to the DNS server your PC already uses.

## Known limitations

- **Speed limits are unreliable.** They use Windows QoS policies, which only slow uploads.
- **Limits for adapters and remote addresses are not enforced.**
- **The "Blocked" total always shows 0,** because blocked traffic is not measured yet.
- **A blocked domain is blocked by its addresses,** which are refreshed every five minutes. Other sites on the same addresses are blocked too, and other subdomains need their own entry.
- **An updated app can connect for about a second** before its block is applied to the new version.
- **Traffic is only counted, and quotas only work, while Net-Vanguard is running.** Blocks stay active either way.
- **The whole app runs as administrator.** Separating the window from the privileged service is [planned](docs/FIX-PLAN.md).
- **It still runs on .NET 8,** which Microsoft stopped supporting in November 2026. Moving to .NET 10 is planned before the first stable release.

## How it works

| Project | Purpose |
|---|---|
| `NetVanguard.App` | WinUI 3 window and tray icon |
| `NetVanguard.Daemon` | Background service: captures traffic, enforces quotas, changes the firewall |
| `NetVanguard.Core` | Shared models, traffic counting, storage and logging |
| `NetVanguard.Tests` | Unit tests |

The app and the service are separate processes that exchange JSON messages over two local named pipes: one for traffic updates, one for commands. Statistics and limits are stored in SQLite. Logs are JSON lines in the OpenTelemetry (OTLP) format.

## Contributing

Bug reports, ideas and pull requests are welcome. Start with the [contributing guide](CONTRIBUTING.md). The [fix plan](docs/FIX-PLAN.md) lists what is needed before a stable release.

Found a security problem? Please [report it privately](SECURITY.md) instead of opening an issue.

## License

Net-Vanguard is source-available under the [PolyForm Noncommercial License 1.0.0](LICENSE). You may use, change and share it for any noncommercial purpose, including personal use. Commercial use needs separate permission from the author.

Bundled components have their own licenses, listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

Required Notice: Copyright 2026 Aaron Fredrick (https://github.com/aaron-fredrick/Net-Vanguard)

## Support

If Net-Vanguard is useful to you, you can support it on [Ko-fi](https://ko-fi.com/X8X21W8ONN).
