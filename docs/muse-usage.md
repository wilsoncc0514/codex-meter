# Muse 额度数据来源

## 背景

本项目里 Muse 一行查的是 `api.meta.ai/muse-code/key`，那是 **Muse Code（编程订阅）** 的额度接口。
而 **Muse 个人版**（免费周额度 + 额外词元）是另一套系统，没有公开 API，本地也没有可读的凭证/用量文件，app 无法直接获取。

## 方案：本地文件桥

由用户的 Muse agent（奶蛙）每小时查询一次个人版用量，写成一个本地 JSON 文件；app 刷新时优先读这个文件，读不到才走 Muse Code 接口（原有逻辑保留）。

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
