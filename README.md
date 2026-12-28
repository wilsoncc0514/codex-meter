<div align="center">

<img src="Resources/AppIcon-1024.png" width="128" alt="Codex 额度应用图标">

# Codex 额度 (Codex Meter)

在 **macOS 菜单栏或 Windows 11 任务栏**查看 Codex 5 小时与周额度、Antigravity 模型额度、Muse 用量和 WorkBuddy 个人积分（试验功能）。

[下载 macOS 通用版、Windows x64 版及校验文件](https://github.com/wilsoncc0514/codex-meter/releases/tag/v0.6.0) · [更新记录](CHANGELOG.md)

[![macOS](https://img.shields.io/badge/macOS-14%2B-blue)](#系统要求)
[![Windows](https://img.shields.io/badge/Windows-11%20x64-blue)](#windows-11-桌面端)
[![Swift](https://img.shields.io/badge/Swift-6.0-orange)](Package.swift)
[![.NET](https://img.shields.io/badge/.NET-8.0%20WPF-512BD4)](windows/CodexMeter.sln)
[![Version](https://img.shields.io/badge/version-0.6.0%20build%2022-17a673)](CHANGELOG.md)
[![License](https://img.shields.io/badge/License-MIT-green)](LICENSE)

</div>

> Windows 11 已完成基础实机验证。[测试记录与待验证项](docs/windows-muse-refresh-tests.md)

这是由 [wilsoncc0514](https://github.com/wilsoncc0514) 维护的 **Codex 额度** 仓库。它通过官方 Codex 桌面端内置的 `codex app-server` 实时查询当前额度，并在菜单栏直接显示最核心的状态：

```text
61% | 3h08m
```

项目没有自己的后端：Codex 实时查询只复用本地官方 Codex 桌面端（兼容旧版 ChatGPT.app）现有登录态，不会搜索或执行来历不明的独立 CLI；实时接口不可用时自动降级读取本机会话日志与本机缓存。同时支持 **Antigravity 本地额度**、**重置卡到期明细**、**WorkBuddy 积分（试验功能）** 以及 **AIhot 公开重置消息（默认关闭）**。

---

## 目录

- [近期更新](#060-更新)
- [界面预览](#界面预览)
- [核心功能](#它能做什么)
- [Windows 11 桌面端](#windows-11-桌面端)
- [安装与运行](#安装运行)
- [数据来源与技术实现](#数据从哪里来)
- [项目结构](#项目结构)
- [系统要求](#系统要求)
- [常见问题](#常见问题)
- [隐私与安全](#隐私)
- [许可证与致谢](#许可证)

---

## 0.6.0 更新

- macOS 14 及以上提供 Apple Silicon 和 Intel 通用包，Windows 11 x64 提供自包含单文件压缩包。
- Windows 任务栏显示 5 小时额度，刷新后轮播周额度。Codex 实时查询失败时提示错误，停止用会话日志或缓存替代。
- [Muse 个人版](docs/muse-usage.md)在 macOS 读取本地同步文件，显示同步时间。超过两小时或已跨过重置时间的快照不再显示余额。Muse Code 单独标注。
- Windows 支持读取 Muse 设置页，最小化后台自动取数为试验功能，[连续三轮实机验证](docs/windows-muse-refresh-tests.md)尚未完成。
- GitHub Actions 增加 Windows 核心测试和 x64 打包。

## 0.5.0 更新

macOS 通用版支持 Apple Silicon 和 Intel。以下包含 0.4.6 开发期间的改动。

- **Antigravity 本地额度监控与准确度修复**：
  - 读取 `~/.gemini/antigravity/daemon/*.json`（按修改时间优先探测存活服务），优先调用 `RetrieveUserQuotaSummary`，同时兼容顶层 `groups` 与包装结构，正确识别 proto3 零值省略的 `0%` 已耗尽窗口，并固定按「`5 小时` 在上、`周` 在下」展示。
  - 主接口不可用时跨活跃端点回退 `GetUserStatus` 并标注「降级（仅单模型）」，配合 60 秒轮询节流与瞬时失败缓存保留。
- **WorkBuddy 积分监控（试验功能）**：
  - 支持独立浏览器登录读取个人账户积分，凭据保存在 macOS 钥匙串中；企业账户与到期时间尚待验证。
- **面板与可读性优化**：
  - 扩大面板高度以完整展示 Codex、重置卡、Antigravity 与 WorkBuddy 模块，优化数据来源、到期时间与公开消息可读性，修复空白设置窗口。

## 0.4.4 更新

- 增加可选的公开重置消息，在面板中显示 AIhot 报道的预告或确认、预计时间和来源链接（默认关闭，可在“更多”中开启）。
- 兼容新版桌面应用的 CLI 目录，并在服务进程输出关闭时及时停止读取，减少异常退出后的资源占用。
- 检测到账号变化或无法确认账号时，重建额度恢复通知的比较基线，减少切换账号导致的误报。
- 根据活跃状态与低电量模式调整查询频率，并增加 macOS 自动构建与测试配置。

## 界面预览

<img src="docs/images/panel-preview.png" width="388" alt="macOS 额度面板示例">

上图使用演示数据，并加高预览以展示完整内容。实际面板可滚动。

状态标签会跟随 5 小时剩余额度变色：

![Codex 额度用量颜色状态](docs/images/quota-states.svg)

## 它能做什么

- **Codex 主额度与轮播**：在菜单栏悬浮胶囊实时展示 `剩余百分比 | 恢复倒计时`，刷新后短时轮播周额度，并区分实时、延迟、过期与降级状态。
- **使用限额重置卡**：在主面板直接展示 `rateLimitResetCredits` 的可用次数与逐张到期时间（本地时区），多张卡片可滚动查看；仅展示，不消耗重置卡。
- **Antigravity 本地额度**：直接读取本机 Antigravity 守护进程额度汇总，按模型组展示 `5 小时`（上）与 `周`（下）剩余比例及恢复时间。
- **WorkBuddy 积分（试验功能）**：可选通过独立网页登录查询个人账户积分余额与总量，支持一键断开并清除本地凭据。
- **多层降级与缓存**：Codex 实时接口失败时自动降级到本机会话日志（JSONL）或本机缓存；明确标注「实时」「日志降级」「缓存」等来源。
- **智能刷新与恢复通知**：活跃时每分钟、空闲或低电量模式下每 5 分钟刷新，监听会话日志变更；支持低额度提醒、自然重置通知及 8 秒二次确认的计划外恢复通知，跨重启防重复。
- **辅助与诊断**：支持登录时启动（默认关闭）、中文语音播报（1 / 5 / 10 分钟间隔）、可选公开重置消息，以及一键复制不含会话隐私的诊断信息。

## Windows 11 桌面端

从 [v0.6.0 发布页](https://github.com/wilsoncc0514/codex-meter/releases/tag/v0.6.0) 下载名称含 `windows-x64` 的 ZIP，解压到固定目录，双击 `CodexMeter.exe`。该文件自带 .NET 运行时，未做代码签名。更新前请先从托盘退出旧版。

[查看 Windows 工程和测试说明](windows/README.md)

## 安装运行

### macOS 版

从 [v0.6.0 发布页](https://github.com/wilsoncc0514/codex-meter/releases/tag/v0.6.0) 下载通用 ZIP，解压后将「Codex 额度.app」拖入「应用程序」。此包采用本地临时签名，未经 Apple 公证，macOS 可能阻止首次启动。也可以按下方步骤从源码构建。

#### 从源码构建

1. 拉取代码并进入仓库目录：

   ```sh
   git clone https://github.com/wilsoncc0514/codex-meter.git
   cd codex-meter
   ```

2. 构建 `.app`（输出到 `build/Codex 额度.app`）：

   ```sh
   ./scripts/build-app.sh
   ```

3. 启动或重启应用：

   ```sh
   ./scripts/restart.sh
   ```

   如需长期使用，可将 `build/Codex 额度.app` 复制到 `/Applications` 后运行。

4. 常用开发与分发命令：

   ```sh
   # 直接通过 SwiftPM 运行
   swift run CodexMeter

   # 运行单元测试（部分依赖本地服务/环境变量的测试默认跳过）
   swift test

   # 打包带 SHA-256 校验的分享压缩包（输出到 dist/）
   ./scripts/package-release.sh

   # 构建 Apple Silicon + Intel 通用二进制版本
   CODEX_METER_UNIVERSAL=1 ./scripts/package-release.sh
   ```

## 数据从哪里来

### 1. Codex 额度与重置卡

- **实时查询**：只启动官方桌面端内置 CLI 执行 `codex app-server`，依次调用 `initialize`、`initialized`、`account/read` 和 `account/rateLimits/read`，优先选取 `limit_id == "codex"` 的聚合桶，并读取 `rateLimitResetCredits`。
  - **macOS**：仅校验并检查 `/Applications/Codex.app`、`~/Applications/Codex.app`、旧版 `ChatGPT.app` 及对应 Bundle ID 注册路径，不搜索 `PATH`、Homebrew、`MacPorts` 或 `CODEX_CLI_PATH`。
  - **Windows**：仅检查官方桌面端或微软商店包目录（`%LOCALAPPDATA%\Programs\Codex`、`%ProgramFiles%\Codex`、`%ProgramFiles%\OpenAI\Codex`、`%ProgramFiles%\ChatGPT` 及 `WindowsApps\OpenAI.Codex_*` 等）。
- **macOS 降级回退**：实时查询失败后，扫描本机会话目录末尾最多 40 个 `.jsonl` 文件（每文件最多读取末尾 512 KiB），只解析 `payload.rate_limits` 且 `limit_id == "codex"` 的记录（同窗口取最高 `used_percent` 规避瞬时 `0%`）；日志不可用时回退至本机缓存。
  - macOS：`~/.codex/sessions`、`~/.codex/archived_sessions`
  - Windows 实时查询失败时显示不可用，可手动重试。
- **macOS 超时与重试**：对连接关闭和分阶段超时会先清理旧子进程并重试一次；仍失败时在 10 秒后自动触发一次快速重试，诊断信息会标明具体卡住的协议阶段。

### 2. Antigravity 本地额度

- 读取 `~/.gemini/antigravity/daemon/*.json`（Windows 为 `%USERPROFILE%\.gemini\antigravity\daemon\*.json`），按文件修改时间降序过滤存活进程，仅通过回环地址 `127.0.0.1` 进行只读 POST 查询（连接令牌不落盘、不输出到诊断信息）。
- 优先请求 `RetrieveUserQuotaSummary`（兼容顶层 `groups` 与包装格式，识别 proto3 零值省略的 `0%` 耗尽桶，并将 `5h` 排在 `weekly` 之前）；所有活跃端点均无汇总结果时，再降级读取 `GetUserStatus` 并标注降级来源。
- 实现参考了 [TokenBar](https://github.com/wuruoye/TokenBar)（MIT）、[ag-vario](https://github.com/Staaaying/ag-vario) 和 [QuotaKit](https://github.com/ColumbusLabs/QuotaKit)。

### 3. WorkBuddy 积分（试验功能）

- 在面板点击 WorkBuddy「连接」后，通过浏览器完成登录。独立凭据在 macOS 保存于钥匙串，在 Windows 使用 DPAPI（`CryptProtectData`）加密保存于 `%LOCALAPPDATA%\CodexMeter\workbuddy.dat`；点击「断开」会删除本地凭据，不影响 WorkBuddy 桌面端。
- 当前为试验功能，企业账户与积分到期时间尚未验证。接口研究参考 [workbuddy-monitor](https://github.com/9963KK/workbuddy-monitor) 和 [CodexBar](https://github.com/steipete/CodexBar/blob/main/docs/workbuddy.md)。

### 4. 公开重置消息（可选）

- 「更多 → 公开重置消息」默认关闭。开启后每 15 分钟向第三方 [AIhot 重置监控](https://aihot.news/codex-reset) 请求公开报道；请求不携带账户、额度或会话数据，遇到 `429` 会按 `Retry-After` 退避（15 分钟～24 小时）。该信息不是官方权益确认，不影响账户额度判定。

## 项目结构

```text
.
├── Package.swift                             # macOS Swift Package 定义
├── CHANGELOG.md                              # 版本变更记录
├── CONTRIBUTING.md                           # 贡献指南
├── AGENTS.md                                 # 仓库开发约束
├── LICENSE                                   # MIT 许可证
├── Resources/
│   └── AppIcon-1024.png                      # 应用图标源文件
├── docs/                                     # 预览图与验证文档
├── scripts/                                  # macOS 构建、重启、打包、公证与探针脚本
│   ├── build-app.sh
│   ├── restart.sh
│   ├── package-release.sh
│   ├── notarize-release.sh
│   └── probe-app-server.mjs
├── Sources/
│   ├── CodexMeterCore/                       # macOS 纯逻辑层（可单测）
│   │   ├── AppServerQuotaParser.swift
│   │   ├── QuotaReader.swift
│   │   ├── QuotaRecoveryDetector.swift
│   │   ├── RefreshPolicy.swift
│   │   └── ResetCredits.swift
│   └── CodexMeter/                           # macOS AppKit / SwiftUI 应用层
│       ├── CodexMeterApp.swift
│       ├── CodexAppServerClient.swift
│       ├── AntigravityQuota.swift
│       ├── WorkBuddyQuota.swift
│       ├── PublicResetNews.swift
│       └── ResetCreditsView.swift
├── Tests/
│   ├── CodexMeterCoreTests/                  # macOS 核心解析与恢复检测测试
│   └── CodexMeterTests/                      # macOS 应用服务与 UI 测试
└── windows/                                  # Windows 11 (.NET 8 WPF) 桌面端
    ├── CodexMeter.sln
    ├── Directory.Build.props
    ├── README.md
    ├── scripts/                              # Windows test.ps1 / build.ps1 / restart.ps1
    ├── src/
    │   ├── CodexMeter.Core/                  # 核心解析、Antigravity/WorkBuddy、任务栏让位算法
    │   └── CodexMeter.App/                   # WPF 胶囊/面板窗口、Win32/UIA 监听、DPAPI 存储
    └── tests/
        └── CodexMeter.Core.Tests/            # xUnit 单元测试（含任务栏让位与全屏避让测试）
```

## 系统要求

### macOS
- macOS 14 或更新版本
- 编译源码需要 Swift 6 工具链（Xcode 16+）
- 实时查询需安装并登录官方 Codex.app（或兼容的 ChatGPT.app）

### Windows
- Windows 11 x64。Windows 10 和原生 ARM64 未验证。
- 编译源码需要 [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)；使用 `build.ps1` 打出的单文件 `CodexMeter.exe` 为自包含产物，可在未安装 .NET 运行时的目标机器运行

## 常见问题

**菜单栏没有出现？**
- macOS：运行 `./scripts/restart.sh`，如果菜单栏图标过多可能被系统隐藏。
- Windows：确认当前没有其他软件处于全屏状态且任务栏未自动隐藏收起；若任务栏被图标完全占满，胶囊会自动避让隐藏，此时仍可通过系统托盘圆点图标打开面板。

**额度看起来不准？**
- 先查看面板顶部的数据来源。「实时」表示来自官方 App Server，「日志降级」或「缓存」表示实时查询失败；鼠标悬停在来源文字上或点击「更多 → 复制诊断信息」可查看原因。
- 若 Antigravity 显示「降级（仅单模型）」，说明当前仅获取到 `GetUserStatus`，未命中 `RetrieveUserQuotaSummary` 汇总接口。

**手动刷新没有变化？**
- 刷新按钮会主动调用 `account/rateLimits/read`。开发者可在 macOS/有 Node 环境时运行 `node scripts/probe-app-server.mjs` 单独验证 App Server（探针不输出 Token、邮箱或会话内容）。

**计划外额度恢复如何判断？**
- 应用不会推测服务器原因，仅在检测到原重置时间之前提前切换到新周期，或同一周期内剩余额度突然大幅上升时触发候选事件，并在 8 秒后二次确认再发送通知。

**为什么没有收到重置通知 / 没有开机自启？**
- **开机自启默认关闭**，需在面板「更多 → 登录时启动」手动开启（macOS 建议先将 `.app` 移入 `/Applications` 后再开启）。
- 通知需同时开启「更多 → 额度通知」且授予系统通知权限；首次运行尚无历史基线时不发重置通知。

**分享给别人会带上我的账户吗？**
- 不会。构建产物不包含任何账号、Token、邮箱或会话日志。每位使用者在自己的电脑上登录各自的 Codex / Antigravity / WorkBuddy 即可。
- macOS 默认构建为临时本地签名（当前默认仅 `arm64`，给 Intel Mac 测试需先执行 `CODEX_METER_UNIVERSAL=1 ./scripts/package-release.sh`），公开分发需设置 `CODEX_METER_SIGN_IDENTITY` 并通过 `scripts/notarize-release.sh` 完成公证。

**显示“格式暂不兼容”或只显示周额度？**
- 应用只展示日志或接口中实际存在的窗口，不会把周额度伪装成 5 小时额度。遇到格式变化请通过「更多 → 复制诊断信息」反馈。

## 隐私

- Codex 额度不读取认证文件，也不读取或上传提示词、回复与附件；仅在 App Server 中检查账户类型，并使用邮箱与套餐类型的单向 SHA-256 摘要作为内存级账号切换防串号标识，不落盘、不展示。
- Antigravity 连接令牌仅在内存用于本机 `127.0.0.1` 请求，不保存、不写入诊断信息。
- WorkBuddy 为可选功能，仅在用户主动点击「连接」后保存独立凭据于系统安全存储（macOS 钥匙串 / Windows DPAPI），点击「断开」即删除。

- Muse 个人版文件和 Windows 本机日志可能包含用量，请勿公开上传。Muse Code 登录凭据与个人版同步文件分开管理。

## 许可证

[MIT](LICENSE)

## 来源与致谢

本项目最初基于 [HappyChenchen/codex-meter](https://github.com/HappyChenchen/codex-meter) 的 [`v0.1.0` / `b49a16f`](https://github.com/HappyChenchen/codex-meter/commit/b49a16f66c8d1e88aa99bcf2fef185f55989670b) 演进，继续遵循 MIT License。感谢原作者提供初始实现。

当前的“Codex 额度”版本由 [wilsoncc0514](https://github.com/wilsoncc0514) 独立维护，后续新增了 Windows 桌面端、本地 App Server 实时查询、重置卡展示、Antigravity 与 WorkBuddy 额度监控、恢复通知及发布脚本。仓库独立维护不代表原作者或 OpenAI 对当前版本提供背书。

### 参考项目与声明

- 本项目并非 OpenAI、Google 或腾讯官方项目，所调用的本地 App Server、Antigravity 本地服务及 WorkBuddy 接口均非面向第三方承诺长期稳定的公开协议。
- 0.4.4 的公开重置消息、App Server 兼容与管道清理、自适应刷新和账户切换保护参考了 [guanbear/Pulse-codex-reset](https://github.com/guanbear/Pulse-codex-reset)（[`74175c0`](https://github.com/guanbear/Pulse-codex-reset/commit/74175c04000957e72f984779e4fcde191cc94fac)）及其上游 [qunqin24/Pulse](https://github.com/qunqin24/Pulse)（Apache-2.0 许可证）。
