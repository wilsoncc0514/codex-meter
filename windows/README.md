# Codex 额度 (Windows 11 / .NET 8 WPF)

与 macOS 版功能对齐的 Windows 11 桌面端版本，基于 **.NET 8 WPF + Win32 / UI Automation** 构建。

## 核心特性

- **桌面下方任务栏时钟附近悬浮胶囊**：
  - 自动贴靠在系统托盘/时钟区（`TrayNotifyWnd`）紧邻左侧，并实时监测任务栏内应用按钮、居中图标与托盘区占用。
  - 当系统托盘扩展或任务栏按钮占位靠近时，自动向左让位或紧凑显示；空间彻底不足时自动避让隐藏，不遮挡时钟或任务按钮。
  - 显示 `5h 剩余% | 恢复倒计时`，刷新完成后短时轮播周额度，按剩余额度绿/黄/红变色。
- **全屏自动隐藏**：
  - 通过 `SHQueryUserNotificationState` 与前台窗口覆盖显示器检测（含游戏、视频全屏、浏览器 F11 无边框全屏）以及任务栏自动隐藏检测，当其他软件全屏时自动隐藏胶囊与弹窗。
- **完整功能模块**：
  - **Codex 实时额度 + 会话日志/本机缓存降级**：通过官方 Codex 桌面端内置 `codex.exe app-server` 查询（优先 `limitId == "codex"`），不可用时自动读取 `%USERPROFILE%\.codex\sessions` 与 `archived_sessions` 末尾日志及本机缓存。
  - **使用限额重置卡**：展示可用次数与可滚动过期明细。
  - **Antigravity 本地额度**：读取 `%USERPROFILE%\.gemini\antigravity\daemon\*.json`，按修改时间优选存活服务，优先调用 `RetrieveUserQuotaSummary`（`5 小时` 在上、`周` 在下，兼容 proto3 零值省略），不可用时降级 `GetUserStatus`，带 60 秒节流与瞬时失败缓存保留。
  - **WorkBuddy 积分（试验功能）**：独立浏览器登录，凭据使用 Windows DPAPI（`CryptProtectData` 当前用户作用域）加密保存于 `%LOCALAPPDATA%\CodexMeter\workbuddy.dat`。
  - **可选功能**：公开重置消息（AIhot，默认关闭）、低额度与恢复通知、Windows 语音播报（SAPI，1/5/10 分钟间隔）、登录时启动（默认关闭，写入 `HKCU\...\Run`）、隐私安全诊断复制。

## 环境要求（在 Windows 11 上构建与运行）

- Windows 10 / Windows 11（推荐 Windows 11）
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)（仅编译源码时需要；`scripts\build.ps1` 会生成包含运行时的独立单文件 `CodexMeter.exe`）

## 构建、测试与运行

在 Windows PowerShell 中进入 `codex-meter-windows` 目录：

```powershell
# 运行核心单元测试
.\scripts\test.ps1

# 发布独立单文件 CodexMeter.exe（输出到 dist\win-x64\CodexMeter.exe）
.\scripts\build.ps1

# 重启并运行
.\scripts\restart.ps1
```
