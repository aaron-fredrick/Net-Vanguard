# Security policy

Net-Vanguard runs with administrator rights and changes Windows Firewall, so security reports are taken seriously.

## Supported versions

Only the latest release is supported. Until the first release, that means the latest commit on `main`.

## Report a vulnerability

**Please do not open a public issue.** Use [GitHub's private report form](https://github.com/aaron-fredrick/Net-Vanguard/security/advisories/new). Only you and the maintainer can see the report.

Include:

- what an attacker could do, and what access they need first
- steps to reproduce it, or a proof of concept
- the Net-Vanguard version or commit, and your Windows version
- any workaround you know of

Remove personal details, such as user names in file paths, from logs and screenshots.

## What happens next

1. You get a first reply within 48 hours.
2. If the report is confirmed, we agree on a fix and a publication date with you.
3. The fix is released with a security advisory. You are credited unless you prefer not to be.

Please give us time to release a fix before publishing details.

## Scope

Especially useful reports:

- a standard user or program gaining administrator rights through Net-Vanguard
- changing firewall rules or limits without permission
- injecting commands through app names, paths or pipe messages
- reading another user's traffic data or logs
- a block or quota that shows as active but does not work

Out of scope:

- attacks that already require administrator rights on the PC
- the [known limitations](README.md#known-limitations) in the README
- vulnerabilities in Windows or .NET itself, which belong with [Microsoft](https://msrc.microsoft.com/)

## Use it safely

- Get Net-Vanguard only from [this repository](https://github.com/aaron-fredrick/Net-Vanguard).
- If you use **Start with Windows**, keep the program in a folder that only administrators can change, such as `C:\Program Files`. Otherwise another program could replace it and run with administrator rights.
