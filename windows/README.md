# Codex 额度 (Windows 11 / .NET 8 WPF)

从 [v0.6.0 发布页](https://github.com/wilsoncc0514/codex-meter/releases/tag/v0.6.0) 下载名称含 `windows-x64` 的 ZIP，解压到固定目录，双击 `CodexMeter.exe`。该文件自带 .NET 运行时，未做代码签名。更新前请先从托盘退出旧版。

Windows 11 x64 已完成基础实机验证。详见[测试记录](../docs/windows-muse-refresh-tests.md)。

本开发工程面向 Windows 11，基于 **.NET 8 WPF + Win32 / UI Automation + DWM** 构建。

## 功能与限制

- **桌面下方任务栏、时钟附近悬浮胶囊**：
  - 采用 `WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST` 透明置顶悬浮窗，不抢夺输入焦点，不出现在 `Alt+Tab` 列表。
  - 实时探测 `Shell_TrayWnd`、系统托盘/时钟区（`TrayNotifyWnd`）以及任务栏内应用按钮、搜索框与居中图标的占用区间。
  - 当系统托盘扩展（如新增托盘图标、输入法指示器变化）或居中应用图标向右挤压时，自动向左让位或切换为紧凑百分比显示；无足够空闲空间时自动避让隐藏，绝不遮挡时钟或任务栏按钮。
  - 默认展示 `5h 剩余% | 恢复倒计时`，每次刷新完成后短时轮播周额度，按剩余比例自动切换绿 / 黄 / 红配色；点击胶囊可在其正上方打开悬浮主面板，右键可呼出托盘菜单。
- **其他软件全屏时自动隐藏**：
  - 通过 `SetWinEventHook`（前台切换、窗口位置变更、窗口创建/销毁）与 `500ms` 定时兜底，结合 `SHQueryUserNotificationState`、前景窗口覆盖显示器边界检测（支持游戏、全屏视频与浏览器 F11 无边框全屏）以及任务栏自动隐藏检测；进入全屏立即隐藏胶囊与面板，退出全屏后恢复。
- **完整业务功能与原生适配**：
  - **Codex 实时额度**：定位官方 Codex / ChatGPT 桌面端（支持 `%LOCALAPPDATA%\Programs\Codex`、`%ProgramFiles%\Codex`、`OpenAI.Codex_*` MSIX 等）内置 `codex.exe app-server`。查询失败时显示错误，不使用会话日志或缓存填充。
  - **[Muse 个人版](../docs/muse-usage.md)** 优先读取简体中文设置页，文件同步作备用。后台自动打开设置仅限最小化且非前台的窗口，连续三轮实机取数待验证。手动刷新可能打开设置。
  - **使用限额重置卡**：展示可用次数与可滚动到期明细。
  - **Antigravity 本地额度**：扫描 `%USERPROFILE%\.gemini\antigravity\daemon\*.json`（按修改时间优先探测存活进程），优先调用 `RetrieveUserQuotaSummary`（`5 小时` 在上、`周` 在下，兼容 proto3 零值省略与顶层 `groups`），回退 `GetUserStatus` 时标注降级角标，并带 60 秒节流与瞬时失败缓存保留。
  - **WorkBuddy 积分（试验功能）**：通过系统默认浏览器完成登录，凭据使用 Windows DPAPI（`CryptProtectData`，`CurrentUser` 作用域）加密保存于 `%LOCALAPPDATA%\CodexMeter\workbuddy.dat`。
  - **系统集成与隐私**：支持深浅色自动跟随与 Windows 11 DWM 圆角/亚克力效果、SAPI 中文语音播报（1 / 5 / 10 分钟）、托盘气泡通知、登录时启动（默认关闭，写入 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`）、以及无敏感内容的诊断信息复制。

## 目录结构

```text
windows/
├── CodexMeter.sln
├── Directory.Build.props
├── README.md
├── scripts/
│   ├── test.ps1                                  # 运行核心与任务栏布局 xUnit 测试
│   ├── build.ps1                                 # 发布单文件自包含 CodexMeter.exe
│   └── restart.ps1                               # 结束旧进程并启动最新产物
├── src/
│   ├── CodexMeter.Core/                          # 纯 .NET 8 跨平台逻辑层
│   │   ├── Layout/TaskbarPlacementCalculator.cs  # 任务栏贴靠与让位几何计算
│   │   ├── Models/QuotaModels.cs
│   │   ├── Parsing/                              # AppServer / JSONL / ResetCredits 解析
│   │   ├── Recovery/                             # 额度恢复检测与轮询策略
│   │   └── Services/                             # Antigravity / WorkBuddy / PublicNews 解析
│   └── CodexMeter.App/                           # Windows 桌面端 (net8.0-windows WPF)
│       ├── Interop/Win32Native.cs                # Win32 / DWM / DPAPI P/Invoke
│       ├── Platform/TaskbarMonitorService.cs     # 任务栏占位与全屏状态监听
│       ├── Services/                             # AppServer / Antigravity / WorkBuddy / Settings
│       ├── ViewModels/QuotaStore.cs
│       └── Views/                                # TaskbarPillWindow 与 StatusPanelWindow
└── tests/
    └── CodexMeter.Core.Tests/                    # xUnit 单元测试
```

## 环境要求

- Windows 10 或 Windows 11（推荐 **Windows 11**）
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)（仅从源码编译测试时需要；打包出的单文件 `CodexMeter.exe` 已自包含运行时）

## 构建、测试与运行

在 Windows PowerShell 中进入仓库下的 `windows` 目录（若为独立目录则进入 `codex-meter-windows`）：

```powershell
# 运行核心与任务栏布局单元测试
.\scripts\test.ps1

# 发布独立单文件 CodexMeter.exe（输出到 dist\win-x64\CodexMeter.exe）
.\scripts\build.ps1

# 重启并运行
.\scripts\restart.ps1
```

## 常见问题

- **没有看到任务栏胶囊？**  
  确认当前无全屏应用且任务栏未处于自动隐藏收起状态；如果任务栏被居中/左侧应用图标和托盘占满，胶囊会自动避让隐藏，此时可通过系统托盘圆点图标左键打开主面板。
- **是否默认开机启动？**  
  否。与 macOS 版一致，默认不启用开机自启；需要时请在面板「更多 → 登录时启动」手动开启。
- **首次在另一台 Windows 电脑运行被 SmartScreen 拦截？**  
  自编译的可执行文件未带商业代码签名证书，点击「更多信息 → 仍要运行」即可。
