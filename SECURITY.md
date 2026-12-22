# Security Policy

## Reporting a vulnerability

If you discover a security issue, please report it directly and privately.

Before disclosure, please include:

- A short description of the issue
- Steps to reproduce (if applicable)
- Version/build you tested on
- Potential impact

Please avoid posting sensitive security details in public issues until we can review it.

## Data access and network requests

- Codex quota queries use the local App Server bundled with Codex.app or the legacy ChatGPT.app. Fallback reads quota fields from local session logs and the local cache. The meter does not send conversation content to a backend.
- Antigravity queries use a loopback service. The local connection token stays in memory and is excluded from diagnostics.
- WorkBuddy is optional and experimental. Connecting opens the WorkBuddy website and sends authenticated requests to Tencent at `copilot.tencent.com` for login, renewal and personal credits. The app stores its own credentials in macOS Keychain. Disconnect deletes the local entry.
- Public reset news is off by default. Enabling it contacts `aihot.news` without account or quota data. The site can see ordinary connection metadata.
- Windows source is pending testing on Windows hardware. Its DPAPI storage and other platform-specific behavior are outside this macOS release.

Never include credentials, cookies, login URLs or raw session logs in reports.
