# Contributing to Net-Vanguard

Thank you for helping. This guide covers reporting problems, suggesting ideas and changing the code. Everyone taking part is expected to follow the [Code of Conduct](CODE_OF_CONDUCT.md).

## Report a bug or suggest an idea

1. Search the [existing issues](https://github.com/aaron-fredrick/Net-Vanguard/issues?q=is%3Aissue) first.
2. [Open a new issue](https://github.com/aaron-fredrick/Net-Vanguard/issues/new/choose) and pick the form that fits.

Report security problems [privately](SECURITY.md), never in an issue.

## Set up

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) on Windows. Visual Studio is optional.

```powershell
dotnet build NetVanguard.sln -p:Platform=x64
dotnet test NetVanguard.Tests
```

To try your change:

```powershell
dotnet build NetVanguard.Daemon
dotnet run --project NetVanguard.App
```

The tests do not need administrator rights. The app does, because it reads traffic and changes Windows Firewall.

To build the same installer and portable zip file as a release, install [Inno Setup 6](https://jrsoftware.org/isinfo.php) and run:

```powershell
./scripts/Publish.ps1 -Architecture x64 -Version 0.1.0-local
```

Add `-ZipOnly` to do without Inno Setup.

## Make a change

1. For anything larger than a small fix, open an issue first so we can agree on the approach.
2. Fork the repository and create a branch from `dev`. Open your pull request against `dev` too. Once `dev` has proven itself, it is merged into `main`, which releases are made from. Only the maintainer can update `main`, and nobody can push to `dev` directly.
3. Keep the pull request to one topic, and leave unrelated code alone.
4. Add a test that fails without your change. If that is not possible, explain why in the pull request.
5. Update the documentation when behaviour changes.
6. Use [Conventional Commits](https://www.conventionalcommits.org/) for commit messages, such as `fix: keep quotas after a restart`.

### Code expectations

- **Never hide a failure.** Do not report success before something has actually happened.
- **Treat pipe messages, file contents and process names as untrusted input.** The service runs as administrator.
- **Choose names that explain themselves,** including units, such as `quotaBytes`.
- **Remove unused and commented-out code.**
- **Follow the existing structure:** view models with `CommunityToolkit.Mvvm` in the app, privileged work only in the daemon.
- **Check interface changes** in light and dark mode and with the keyboard.

## Review

Every pull request must pass the build, the tests, a check that the service starts, records traffic, blocks apps and sites, and limits uploads, and the CodeQL security scan. Say what you tested yourself, especially anything that needs administrator rights, because the automated checks cannot cover that.

By contributing, you agree that your contribution is licensed under the project's [license](LICENSE.md).
