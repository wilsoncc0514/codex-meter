# Muse 额度数据来源

## 背景

**Muse Code（编程订阅）** 与 **Muse 个人版**（周额度 + 额外词元）分开处理。未找到公开的个人版额度 API，不能把编程订阅的余额当成个人版用量。

## Windows：读取桌面用量页

[Windows 测试结果与最小化复测步骤](windows-muse-refresh-tests.md)

Meter 每 10 秒检测简体中文版 Muse。只有 Muse 已最小化且不在前台，才会自动打开设置取数。桌面上未最小化的窗口即使被其他窗口遮住，也只读取用户已打开的「设置 → 使用情况」。登录启动、打开 Meter 面板和定时刷新都遵循这条规则。

面板刷新按钮、托盘「立即刷新」属于手动请求，可以短暂打开可见窗口的设置，跳过 5 分钟采样间隔及 1 分钟自动重试等待。自动查询只使用 Windows UI Automation 暴露的菜单和用量标签，不读取登录凭据、不模拟键鼠。用量为界面读数，日期不包含具体时间。

如果设置本来就已打开，只读不关；如果 Muse 在前台、已展开菜单或有其他对话框，不主动切换页面。后台任务只尝试关闭自己打开的设置，用户切回 Muse 时会停止自动操作。最小化可能让 WebView2 暂停页面动画或数据更新，恢复窗口后再试。未找到用量时尝试同步文件；超过 2 小时或跨过重置时间的文件不用于显示。未找到有效来源时显示提示。个人版和 Muse Code 各自显示，连接/断开按钮仅影响后者。

最小化查询直接等待可操作的设置菜单项，不依赖展开状态先更新。菜单项、设置页和用量的等待截止点分别为本轮开始后 20、42、49 秒，关闭确认最多再等 8 秒，总等待预算 55 秒（不含系统调用本身阻塞）。只有只读探测会因控件失效而重试。已发出关闭请求但仍残留的同一设置页不当作新数据。

排查时查看 `%LOCALAPPDATA%\CodexMeter\meter.log` 中的「Muse 查询」阶段、耗时和「Muse 个人版：读取成功（最小化自动刷新）」；「检测」不等于刷新成功。仅排障时可在启动进程的环境中设 `CODEXMETER_MUSE_TRACE=1` 记录每次检测，不需要修改系统环境变量。

## 方案：本地文件桥

由用户的 Muse agent（奶蛙）每小时查询一次个人版用量，写成一个本地 JSON 文件。macOS 版优先读该文件，Windows 版将其作为个人版的备用数据源。

文件位置：

- macOS：`~/Documents/ChatGPT/Codex meter/muse-usage.json`
- Windows：`%LOCALAPPDATA%\CodexMeter\muse-usage.json`

## 文件格式

```json
{
  "updated_at": "2026-12-25T10:30:00+08:00",
  "plan": "free",
  "weekly_used_percent": 70,
  "weekly_resets_at": "2026-12-31T10:45:00+08:00",
  "extra_tokens_remaining": 1000000000,
  "extra_used_percent": 0
}
```

字段说明：

- `updated_at`：写入时间，ISO 8601 带时区。
- `plan`：`free` 表示免费版；有订阅时填订阅名。
- `weekly_used_percent`：周额度已用百分比（0–100）。app 显示的是剩余百分比 = 100 − 该值。
- `weekly_resets_at`：周额度重置时间，ISO 8601 带时区。
- `extra_tokens_remaining`：额外额度剩余词元数，显示在标题行。
- `extra_used_percent`：额外额度已用百分比（预留，暂未显示）。

## 谁来写这个文件

- **macOS（当前）**：奶蛙有一个每小时运行的同步任务，自动覆写上面那个路径，不需要手动维护。
- **Windows**：拉取代码后 app 本身不会生成这个文件，需要有写入方，三选一：
  1. 让 Muse（奶蛙）把 Windows 电脑也配对上，同样每小时写入 `%LOCALAPPDATA%\CodexMeter\muse-usage.json`；
  2. 用网盘/同步盘把 macOS 上那个 JSON 同步到 Windows 的对应路径；
  3. 手动按上面格式写一个文件（数据会过期，只适合临时验证显示）。

## 注意

- `muse-usage.json` 是个人用量数据，**不要提交到 Git 仓库**，已加入 `.gitignore`。
- 数据更新粒度为每小时，app 里看到的百分比可能比实时用量滞后。
- 如果以后 Muse 个人版开放官方 API，应改回直连接口，本地文件桥只作兜底。
