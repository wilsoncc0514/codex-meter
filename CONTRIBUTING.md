# Contributing to Codex 额度

Thanks for your interest in improving Codex 额度 ✨

## Before you start

- Read `AGENTS.md` for project principles and constraints.
- Keep changes local-first and avoid adding network calls unless explicitly requested.
- Keep the menu bar / taskbar pill compact (`percent | reset`) and avoid extra noise.
- Never log, persist in plaintext, or expose user prompts, model replies, auth tokens, or daemon CSRF tokens.
- Prefer small, focused PRs.

## Development setup

### macOS (`Swift 6` / `macOS 14+`)

```bash
./scripts/build-app.sh
swift test
./scripts/restart.sh
```

### Windows 11 (`.NET 8 SDK` / `WPF`)

Run from `windows/` in PowerShell on Windows 10/11:

```powershell
cd windows
.\scripts\test.ps1
.\scripts\build.ps1
.\scripts\restart.ps1
```

## Code style

- **macOS**: Prefer SwiftUI/AppKit standard APIs and keep pure parsing/recovery logic inside `CodexMeterCore`.
- **Windows**: Prefer .NET 8 BCL, WPF, and minimal Win32/UIA interop; keep pure parsing, recovery, and taskbar placement geometry inside `CodexMeter.Core` so it remains unit-testable.
- Keep behavior deterministic across both platforms and avoid fake/mock fallback for quota values.
- Use clear, minimal labels in Chinese/English mix consistent with existing UI.

## Reporting bugs

- Reproduce with steps and expected/actual behavior.
- Mention OS version (macOS or Windows 11 build), whether local `.codex/sessions` exists, and attach the output of **更多 → 复制诊断信息** (which excludes private session content).

## Pull requests

- Keep diffs scoped.
- Add or update unit tests in `Tests/` and/or `windows/tests/` when changing parsing, recovery, or placement behavior.
- Make sure builds and tests pass locally before opening a PR.

## Release checklist (for maintainers)

1. Update version in `scripts/build-app.sh` (`CODEX_METER_VERSION` / `CODEX_METER_BUILD_NUMBER`) and `windows/Directory.Build.props`.
2. Update `CHANGELOG.md`.
3. Tag a release (for example: `v0.4.6`).
4. macOS: run `./scripts/package-release.sh` (or `CODEX_METER_UNIVERSAL=1 ./scripts/package-release.sh`) and verify its `.sha256`; for public distribution, sign with Developer ID and notarize via `scripts/notarize-release.sh`.
5. Windows: run `windows\scripts\build.ps1` to produce self-contained `CodexMeter.exe`.
