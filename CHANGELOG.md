# Changelog

## [0.6.0] - 2026-12-28 · build 22

- macOS 14 及以上提供 Apple Silicon 和 Intel 通用包，Windows 11 x64 提供自包含单文件压缩包。
- Windows 任务栏显示 5 小时额度，刷新后轮播周额度。Codex 实时查询失败时提示错误，停止用会话日志或缓存替代。
- [Muse 个人版](docs/muse-usage.md)在 macOS 读取本地同步文件，显示同步时间。超过两小时或已跨过重置时间的快照不再显示余额。Muse Code 单独标注。
- Windows 支持读取 Muse 设置页，最小化后台自动取数为试验功能，[连续三轮实机验证](docs/windows-muse-refresh-tests.md)尚未完成。
- GitHub Actions 增加 Windows 核心测试和 x64 打包。

## [0.5.0] - macOS · build 21

- 发布 Apple Silicon 与 Intel 通用包，包含下列 0.4.6 开发版的 macOS 改动。WorkBuddy 个人积分仍为试验功能。
- Windows 仅提供开发源码，待 Windows 实机测试通过后再更新和发布。

Universal macOS build including the macOS changes listed below. Windows updates and binaries are deferred until testing on Windows hardware passes.

## [0.4.6] - 2026-12-22 (development)

### Added
- Windows 11 (.NET 8 WPF) desktop edition under `windows/`:
  - Non-activating taskbar pill anchored beside the clock/system tray area, dynamically yielding space when tray or taskbar icons expand and hiding automatically when another application is fullscreen or the taskbar auto-hides.
  - Planned features pending Windows testing include Codex App Server / JSONL / cache fallback, reset credits, Antigravity quota, DPAPI-encrypted WorkBuddy credits, optional AIhot public reset news, SAPI voice broadcast, notifications, and registry launch-at-login.
- Experimental WorkBuddy personal credits integration on macOS (Keychain) and Windows (DPAPI).
- Diagnostic summary now includes Antigravity source/staleness and WorkBuddy state.

### Fixed
- Antigravity quota accuracy and discovery:
  - Accept both top-level `groups` and `response.groups` payloads from `RetrieveUserQuotaSummary`.
  - Handle proto3 zero-value omission when a bucket is exhausted (`remainingFraction` omitted with valid `resetTime` or `remainingAmount == 0`), skip `disabled` buckets, and infer `5h`/`weekly` from `bucketId`/`displayName`.
  - Sort Antigravity quota windows consistently (`5h` above `weekly`), scan daemon files newest-first past 16 stale files, prefer `RetrieveUserQuotaSummary` across all active daemons before falling back to `GetUserStatus`, throttle automatic refreshes to 60s, and retain recent `.ready` state when a running daemon hits transient errors.
- WorkBuddy token refresh now validates `expiresIn > 0` before setting expiry.
- Expanded macOS panel height (`520` / `600`) and constrained multi-line text wrapping so the WorkBuddy section displays completely.

## [0.4.5] - 2026-11-05

- Refined quota source, reset expiry, news layout, and adaptive panel scrolling.
- Removed the empty settings window from the menu-bar application.

## [0.4.4] - 2026-10-28

### Added
- Optional public reset news from AIhot, disabled by default and separate from account quota.
- macOS build and test workflow.

### Changed
- Adapt automatic polling to activity and low-power mode, with a five-minute idle limit.
- Clear quota recovery baselines when account identity changes or cannot be verified.

### Fixed
- Discover the newer desktop-bundled Codex CLI layout.
- Stop reading closed App Server pipes promptly.

## [0.4.3] - 2026-09-28

### Fixed
- Restored live refresh after the Codex desktop update moved the bundled CLI from `ChatGPT.app` to `Codex.app`.
- Prefer the current official `Codex.app` while retaining compatibility with the legacy `ChatGPT.app` host.
- Continue rejecting arbitrary standalone, `PATH`, Homebrew, and untrusted app-bundle executables.

## [0.4.2] - 2026-09-04

### Changed
- Show reset-card expirations directly in the main panel, removing the extra click and nested popover.
- Bound inline card details to a scrollable area while retaining unavailable/partial-data notices.

## [0.4.1] - 2026-09-04

### Added
- Read-only earned reset count and per-card expiration details from the existing App Server quota response.
- Explicit unknown/partial-detail states, bounded detail lists, local timezone dates, and no redemption action.
- Parser regression coverage for older responses, malformed details, and service-authoritative counts.

## [0.4.0] - 2026-08-31

### Added
- A dedicated minimal macOS application icon with generated ICNS resources.
- `account/read` preflight checks before live quota requests.
- Explicit states for missing ChatGPT login and API-key-only Codex setups.
- “Open Codex to sign in” action when ChatGPT authentication is required.
- Quota recovery notifications for scheduled resets and unexpected server-side recovery.
- Detection for both early window replacement and large remaining-quota increases within the same window.
- Eight-second confirmation query plus persistent event fingerprints to suppress transient and duplicate notifications.
- Official Codex App Server quota provider using `account/rateLimits/read`.
- Multi-bucket `rateLimitsByLimitId` support with aggregate Codex selection.
- Automatic JSONL and cached-data fallback when the live provider is unavailable.
- Visible refresh progress and explicit live/fallback source labels.
- Flexible quota-window parser with explicit diagnostics and freshness states.
- File-change monitoring with polling fallback.
- Optional low-quota notifications and launch-at-login controls.
- Privacy-safe diagnostic copy action with version and running path.
- Parser fixtures and Swift Testing coverage.
- Signed ZIP packaging, checksum, and notarization helper scripts.

### Changed
- Renamed the user-facing application from Codex Meter to Codex 额度 while preserving the existing bundle identifier and internal executable name for compatibility.
- Version advanced to 0.4.0 (build 14).
- Account responses retain only the account mode and plan type; email is neither cached nor displayed.
- Shared builds always use the recipient’s local Codex login and never contain distributor account data.
- App Server request timeouts now identify the exact protocol method and allow 20 seconds, covering slow authentication refreshes.
- Timed-out App Server child processes are synchronously reaped before retrying, preventing overlapping retries.
- Running copies now detect when the app bundle executable is replaced and relaunch automatically, preventing stale in-memory builds after manual updates.
- Live queries now exclusively use the CLI bundled in ChatGPT.app.
- Removed discovery and execution of Codex.app, standalone `codex`, `PATH`, Homebrew, MacPorts, and `CODEX_CLI_PATH`.
- Session-log fallback now bounds each file tail to 512 KiB, scans at most 40 recent files, and prefers primary sessions over subagent logs.
- Notification control now covers both low-quota and quota-recovery alerts.
- Low-quota notification thresholds reset after a confirmed quota recovery.
- Manual refresh now performs a live App Server query instead of only rescanning JSONL files.
- Split quota parsing into `CodexMeterCore` and removed the external `sqlite3` subprocess.
- Replaced deprecated custom status item view with the standard status-bar button API.
- Data generation time is now distinct from refresh/check time.
- Single-window weekly records no longer masquerade as 5-hour quota.
- Notifications are requested only after the user enables them.

### Fixed
- Transient `account/rateLimits/read` transport failures now receive one immediate retry with a longer per-request timeout.
- Rebuilt the App Server parser for current camelCase responses and aggregate `codex` bucket selection.
- App Server early exits now include bounded stderr diagnostics instead of only reporting a generic closed connection.
- Generic timeout fallback labels no longer assert that the failure was necessarily caused by network instability.
- Repeated transient failures are labeled as network instability and trigger a bounded automatic refresh after ten seconds.
- Permanent login, installation, and protocol errors are not retried.
- Shared builds now discover ChatGPT/Codex desktop apps through their macOS Bundle ID, including renamed apps and custom install locations.
- Added compatibility for the current `ChatGPT.app` name and more common standalone CLI locations.
- Missing-app fallback is now visible in the panel source label, and copied diagnostics include the resolved CLI path.
- Notification control now reflects the real macOS authorization state instead of appearing unresponsive after permission was denied.
- Clicking a denied notification control opens System Settings, and authorization is synchronized again when the app becomes active.
- Swift 6 notification callback crash during launch.
- Duplicate running copies now prefer the newer build.
- Transient zero-percent records no longer override higher usage in the same reset window.

## [0.1.0] - 2026-07-09

- Initial release scaffold with 5-hour and weekly quota meter, menu bar status text, and popover panel.
- Local-only inference from `.codex/sessions` logs.
- Optional periodic voice broadcast and low-quota notifications.
- DMG packaging script.
