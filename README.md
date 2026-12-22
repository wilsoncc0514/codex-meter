<div align="center">

<img src="Resources/AppIcon-1024.png" width="128" alt="Codex 额度应用图标">

# Codex 额度

一个轻量、原生的 macOS 菜单栏 Codex 额度监控工具。

[![macOS](https://img.shields.io/badge/macOS-14%2B-blue)](#系统要求)
[![Swift](https://img.shields.io/badge/Swift-6.0-orange)](Package.swift)
[![Version](https://img.shields.io/badge/version-0.4.6%20build%2020-17a673)](CHANGELOG.md)
[![License](https://img.shields.io/badge/License-MIT-green)](LICENSE)

</div>

这是由 [wilsoncc0514](https://github.com/wilsoncc0514) 维护的 Codex 额度版本。它通过 Codex.app 内置的 App Server 查询当前额度，并把最关键的信息放在菜单栏里：

```text
61% | 3h08m
```

它没有自己的后端；实时查询只使用 OpenAI Codex.app（兼容旧版 ChatGPT.app 宿主）内置 CLI 的现有登录状态。不会调用 PATH、Homebrew 或其他独立 `codex` CLI。实时查询不可用时，会自动降级读取本机会话日志。

当前版本包含 Codex 实时 5 小时与周额度、Antigravity 本地额度、重置卡到期时间、可选公开重置消息、本地日志/缓存回退、额度恢复通知、登录时启动和隐私安全诊断。WorkBuddy 积分监控处于试验阶段。

## 0.4.6 更新

- 读取正在运行的 Antigravity 本地服务，分组显示可用额度和恢复时间。
- 改善面板数据来源、到期时间和公开消息的可读性，修复空白设置窗口。
- WorkBuddy 可通过独立网页登录读取个人账户积分；此功能处于试验阶段，企业账户和到期时间尚未验证。

## 0.4.4 更新

- 增加可选的公开重置消息，在面板中显示 AIhot 报道的预告或确认、预计时间和来源链接。默认关闭，可在“更多”中开启。
- 兼容新版桌面应用的 CLI 目录，并在服务进程输出关闭时及时停止读取，减少异常退出后的资源占用。
- 检测到账号变化或无法确认账号时，重建额度恢复通知的比较基线，减少切换账号导致的误报。
- 根据活跃状态与低电量模式调整查询频率，并增加 macOS 自动构建与测试配置。

## 界面预览

![Codex 额度面板预览](https://raw.githubusercontent.com/wilsoncc0514/codex-meter/main/docs/images/panel-preview.png?v=0.4.0)

菜单栏状态会跟随 5 小时剩余额度变色：

![Codex 额度用量颜色状态](https://raw.githubusercontent.com/wilsoncc0514/codex-meter/main/docs/images/quota-states.svg?v=0.4.0)

## 它能做什么

- 在主面板直接展示使用限额重置的可用次数和逐张到期时间（系统本地时区），无需二次点击。多张卡片可在明细区域滚动；仅展示，不消耗重置卡。
- 重置卡数据来自 App Server 的 `rateLimitResetCredits`：次数以 `availableCount` 为准，明细缺失时明确提示；日志/缓存降级时不推测次数。接口字段见 [官方说明](https://learn.chatgpt.com/docs/app-server#6-rate-limits-chatgpt)。
- 只通过官方 Codex.app（兼容旧版 ChatGPT.app 宿主）内置 App Server 实时查询额度
- 查询前检查 Codex 登录状态
- 未登录时给出明确提示，并可打开 Codex 登录
- 支持官方多额度桶格式，并动态识别 5 小时、周额度及其他窗口
- 在菜单栏显示主要额度和恢复倒计时
- 区分数据产生时间、检查时间、延迟和过期状态
- 手动刷新会主动查询官方额度
- 活跃时每分钟、空闲或低电量模式下最多每 5 分钟查询，并监听会话日志变更
- 可选显示 AIhot 的公开重置预告与报道；默认关闭，与账户实际重置卡分开展示
- 自然重置时发送本地通知
- 检测计划外的额度提前恢复或大幅回升，二次确认后通知
- 跨重启记录已通知事件，避免重复提醒
- 官方查询失败时自动降级到 JSONL 日志或本机缓存
- 明确显示“官方实时接口”“会话日志（降级）”等数据来源
- 可选额度本地通知，包括低额度、自然重置和计划外恢复
- 可选登录时启动
- 可选语音播报，支持 1 / 5 / 10 分钟间隔
- 可复制不含会话内容的诊断信息
- 不读取或上传提示词、回复、附件及认证文件
- 不搜索或执行旧版独立 Codex CLI

## 安装运行

先把代码拉到本地：

```sh
git clone https://github.com/wilsoncc0514/codex-meter.git
cd codex-meter
```

构建 app：

```sh
./scripts/build-app.sh
```

启动或重启：

```sh
./scripts/restart.sh
```

构建后的 app 会出现在：

```text
build/Codex 额度.app
```

你也可以直接用 Swift Package 跑：

```sh
swift run CodexMeter
```

运行测试：

```sh
swift test
```

生成带校验文件的分享包：

```sh
./scripts/package-release.sh
```

构建 Apple Silicon + Intel 通用版本：

```sh
CODEX_METER_UNIVERSAL=1 ./scripts/package-release.sh
```

## 数据从哪里来

Antigravity 额度来自正在运行的 Antigravity 本地服务。应用读取本机服务连接信息，通过回环地址进行只读查询；连接令牌不保存、不显示，额度与 Codex 分开展示。Antigravity 未运行、接口变更或数据无法识别时显示不可用，不推测余额。该接口并非公开稳定协议。实现参考了 [TokenBar](https://github.com/wuruoye/TokenBar)（MIT）。

当额度汇总接口不可用时，会尝试从本地 `GetUserStatus` 读取明确返回的模型额度，并标记为降级数据；该接口未必提供周额度或窗口信息。参考 [ag-vario](https://github.com/Staaaying/ag-vario) 和 [QuotaKit](https://github.com/ColumbusLabs/QuotaKit)。

“更多 → 公开重置消息”默认关闭。开启后每 15 分钟向第三方 [AIhot 重置监控](https://aihot.news/codex-reset) 请求公开报道；请求不携带账户、额度或会话数据，但第三方可见正常网络连接信息。消息不是 OpenAI 的账户权益确认，不影响额度结果。请求失败时会提示不可用或标记上次消息可能过期；遇到限流会退避。关闭后停止请求。

默认情况下，Codex 额度只启动官方 Codex.app 内置的 `codex app-server`，并兼容旧版 ChatGPT.app 宿主，按 App Server 协议调用：

```text
initialize
initialized
account/rateLimits/read
```

只检查以下官方桌面应用位置：

1. `/Applications/Codex.app` 与 `~/Applications/Codex.app`
2. `/Applications/ChatGPT.app` 与 `~/Applications/ChatGPT.app`（兼容旧宿主）
3. macOS 根据 OpenAI Bundle ID 注册的位置

应用包名称和 Bundle ID 必须同时匹配受支持的 OpenAI 宿主。不会检查 `CODEX_CLI_PATH`、Homebrew、MacPorts、`PATH` 或常见用户级独立 CLI 路径。

如果 Codex 实时查询失败，应用会扫描以下目录，并只解析日志中的 `payload.rate_limits`：

```text
~/.codex/sessions
~/.codex/archived_sessions
```

面板顶部会明确显示当前使用的是官方实时接口、会话日志还是本机缓存。

对连接关闭和分阶段查询超时，Meter 会先清理旧 App Server 子进程，再进行一次短间隔重试。
如果仍未恢复，会显示“实时查询异常”并在 10 秒后自动再次查询；登录、安装或协议错误不会盲目重试。诊断信息会指出超时发生在初始化、账户读取还是额度读取阶段。

## 项目结构

```text
.
├── Package.swift
├── README.md
├── LICENSE
├── Resources/
│   └── AppIcon-1024.png
├── scripts/
│   ├── build-app.sh
│   ├── package-release.sh
│   ├── notarize-release.sh
│   ├── probe-app-server.mjs
│   └── restart.sh
├── Sources/
│   ├── CodexMeter/
│   │   ├── CodexAppServerClient.swift
│   │   └── CodexMeterApp.swift
│   └── CodexMeterCore/
│       ├── AppServerQuotaParser.swift
│       └── QuotaReader.swift
└── Tests/
    └── CodexMeterCoreTests/
```

## 系统要求

- macOS 14 或更新版本
- Swift 6 工具链
- 实时查询需要安装并登录 Codex.app（旧版 ChatGPT.app 宿主仍兼容）
- JSONL 降级模式需要本机有 Codex 会话日志

## 常见问题

**菜单栏没有出现？**  
先运行 `./scripts/restart.sh`。如果菜单栏空间太挤，macOS 也可能把它藏起来。

**额度看起来不准？**  
先查看面板顶部的数据来源。“官方实时接口”表示来自 Codex.app 内置 App Server；“会话日志（降级）”或“本机缓存（降级）”表示实时查询失败。将鼠标停在来源文字上，或使用“更多 → 复制诊断信息”查看原因。

**手动刷新没有变化？**

刷新按钮会通过 Codex.app 内置 CLI 主动调用 `account/rateLimits/read`。如果发生降级，诊断信息会显示超时、未找到 Codex.app 或服务端错误。

开发者也可以运行 `node scripts/probe-app-server.mjs` 单独验证 App Server。探针只输出 CLI 版本、账户类型、套餐类型和额度百分比，不输出 Token、邮箱或会话内容。

**计划外额度恢复如何判断？**

应用无法从官方字段获知恢复原因，因此不会断言是活动或全体用户重置。它会检测原定恢复时间之前切换到新周期，或同一周期内剩余额度突然大幅上升；候选事件会在 8 秒后再次查询确认。通知会标为“额度提前恢复”或“额度大幅回升”。

**为什么没有收到重置通知？**

请在“更多 → 额度通知”中开启权限，并保持 Codex 额度运行。Mac 休眠期间发生的自然重置会在唤醒查询后补发；首次安装且没有历史额度基线时不会通知。

**是否必须打开 Codex 才能获取额度？**

不需要保持 Codex 界面打开。启用“登录时启动”后，Meter 会直接启动 Codex.app 内置 App Server。只要网络可用、Codex.app 已安装且已登录，就能查询；独立 Codex CLI 不会被使用。

**分享给别人会带上我的账户吗？**

不会。安装包不包含账户、Token、邮箱或认证文件。每位用户需要在自己的 Mac 上安装 Codex.app，并使用自己的 ChatGPT 账户登录一次。Meter 通过 `account/read` 检查 Codex 登录模式，不保存 Codex 的 Token。WorkBuddy 如需使用，需要单独登录，其凭据保存在本机钥匙串。

**显示“格式暂不兼容”？**

Codex 日志格式可能发生变化。使用“更多 → 复制诊断信息”提交问题；诊断内容不会包含提示词或回复。

**为什么只显示周额度？**

应用只显示 Codex 当前实际写入日志的窗口，不会把周额度误标为 5 小时额度。

**如何正式分发？**

默认构建使用临时本地签名，适合本机或熟人测试。公开分发需要设置 `CODEX_METER_SIGN_IDENTITY` 使用 Developer ID 签名，并通过 `scripts/notarize-release.sh` 调用 Apple 公证；这需要有效的 Apple Developer 凭据。

## 隐私

Codex 额度不读取认证文件，也不读取或上传会话中的提示词、回复和附件。Codex 额度通过 Codex.app 内置 App Server 查询，认证由 Codex 自己处理；降级模式只在本机读取 JSONL 中的额度字段。WorkBuddy 为可选功能，连接后会将独立登录凭据保存在钥匙串，并直接向 WorkBuddy 发送认证请求和积分查询请求；断开连接会删除这些凭据。

## 许可证

[MIT](LICENSE)

## 来源与致谢

本项目最初基于 [HappyChenchen/codex-meter](https://github.com/HappyChenchen/codex-meter) 的
[`v0.1.0` / `b49a16f`](https://github.com/HappyChenchen/codex-meter/commit/b49a16f66c8d1e88aa99bcf2fef185f55989670b)
演进，并继续遵循 MIT License。感谢原项目提供菜单栏额度工具的初始实现。

当前的“Codex 额度”版本由 [wilsoncc0514](https://github.com/wilsoncc0514) 独立维护，后续新增了
Codex.app 本地 App Server 实时查询、隐私边界、缓存回退、通知、状态栏额度轮播、图标及发布流程。
仓库独立维护不代表原作者或 OpenAI 对当前版本提供背书。

## 说明

这个项目不是 OpenAI 官方项目。实时额度来自 Codex.app 内置 App Server；该接口并非面向第三方承诺长期稳定的公开接口。降级状态下的数据可能与服务端真实状态存在短暂差异。

0.4.4 的公开重置消息展示、App Server 兼容与管道清理、自适应刷新和账户切换保护参考了 [guanbear/Pulse-codex-reset](https://github.com/guanbear/Pulse-codex-reset)（检查基准 [`74175c0`](https://github.com/guanbear/Pulse-codex-reset/commit/74175c04000957e72f984779e4fcde191cc94fac)）及其上游 [qunqin24/Pulse](https://github.com/qunqin24/Pulse)。这两个项目采用 Apache-2.0 许可证；感谢维护者和贡献者。本项目独立维护，不代表对方或 OpenAI 为本项目背书。

### Windows 11 版本

Windows 11（.NET 8 WPF）桌面端源码位于 [windows/](windows/README.md)，支持任务栏时钟附近悬浮胶囊、状态栏占位自动让位、其他软件全屏自动隐藏以及全部 Codex / Antigravity / WorkBuddy 额度监控能力。

### WorkBuddy（试验功能）

在面板中选择 WorkBuddy「连接」，通过浏览器完成 WorkBuddy 登录。应用将独立获取的登录凭据保存在 macOS 钥匙串，直接访问 WorkBuddy 接口读取积分；「断开」删除本应用保存的凭据，不影响 WorkBuddy 桌面端登录。接口及数据口径可能变化；暂不支持企业账户或展示积分到期时间。登录与计费接口研究参考 [workbuddy-monitor](https://github.com/9963KK/workbuddy-monitor) 和 [CodexBar](https://github.com/steipete/CodexBar/blob/main/docs/workbuddy.md)。真实账号登录及自动续期尚待验证。
