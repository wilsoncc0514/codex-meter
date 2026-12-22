## macOS 14+ · Apple Silicon / Intel

- 菜单栏常显 Codex 5 小时额度，刷新时轮播周额度。面板直接显示重置卡到期明细。
- 优化 Antigravity 分组与耗尽状态识别，汇总不可用时标注模型级降级数据。
- 新增 WorkBuddy 个人积分试验功能。通过浏览器连接，凭据保存在本机钥匙串，企业账户和到期时间尚未验证。
- 可选 AIhot 公开重置消息默认关闭。

下载下方 Universal ZIP，解压后将「Codex 额度.app」拖入「应用程序」。采用本地临时签名，未经 Apple 公证，macOS 可能阻止启动。可在下载目录运行 `shasum -a 256 -c SHA256SUMS.txt` 核验 ZIP。

**Windows 版待实机验证。** 源码包包含 Windows 开发工程，Windows 相关更新与安装包发布将在实机测试通过后进行。

## English

This universal macOS build displays Codex limits and reset credits, improves Antigravity quota detection, and adds experimental WorkBuddy personal credits. Public reset news is optional and off by default.

Verify the ZIP using SHA256SUMS.txt, unzip and drag the app to Applications. The app is ad hoc signed and has not been notarized by Apple. macOS may block launch. Windows updates and binaries are deferred pending testing on Windows hardware.
