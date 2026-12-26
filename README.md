# CodexQuota

Windows 11 任务栏上的 Codex / Gemini 额度圆环。随时查看五小时和周额度，以及距离重置还有多久。

使用 C#、WPF 和 Win32，面向 Windows x64，运行于 .NET Framework 4.8，无第三方 NuGet 包。本项目是独立工具，与 OpenAI 及 Google 无隶属关系。

## 功能

- **单选 / 双选监控**：支持仅显示 Codex、仅显示 Gemini（Antigravity CLI），或同时显示两组圆环（最多 4 环，支持设置组间间距）。
- **独立额度与时间细环**：空心粗环显示五小时、周额度剩余比例；内侧或外侧细环表示距离服务端重置时刻的时间比例；可按需隐藏五小时圆环。
- **故障隔离**：Codex 与 Gemini 各自独立调度与刷新；某一方未安装、未登录或请求超时时，不影响另一方正常显示。
- **外观与悬浮窗自定义**：自定义圆环直径、同组间距、组间间距、颜色（两组可分别配色）、透明轨道、中心标签/百分比以及 X/Y 偏移；深浅主题跟随系统；独立调整悬浮窗字号与宽度并即时预览。
- **附着回退与自启**：通过 Win32 原生透明子窗口附着主屏任务栏，异常时自动回退独立悬浮或仅托盘；支持自适应查询与当前用户开机自启。

![浅色设置与悬浮窗设计示例](docs/images/settings-light.png)

图片使用明确标注的示例数据，不代表真实账户额度。[深色示例](docs/images/settings-dark.png)。

## 前置依赖（按需安装）

本软件复用本机官方 CLI 的登录状态，不直接读取认证文件、不发起模型对话、不上传遥测。**换到其他设备运行时，需要监控哪一个，就在对应设备上安装并登录对应的 CLI**：

| 监控对象 | 所需工具 | 默认查找路径 |
| --- | --- | --- |
| Codex | 官方 [Codex CLI](https://github.com/openai/codex)（ChatGPT 登录） | 官方安装目录 / `PATH` / VS Code 扩展 |
| Gemini | 官方 Antigravity CLI（`agy.exe`） | `%LOCALAPPDATA%\agy\bin\agy.exe` / `PATH` |

- 仅启用 **「仅 Codex」** 时，无需安装 `agy`。
- 启用 **「仅 Gemini」** 或 **「同时显示」** 时，请先安装并登录 `agy`（或直接在设置页手动选择 `agy.exe` / `agy.cmd`）。
- API Key 计费账户的额度不等同于个人订阅额度。

## 使用与日常操作

- **性能策略（v0.9.0）**：自动模式接电时选择性能、电池供电时选择节能，也可手动指定性能、均衡或节能策略。节能时延长查询和后台定位间隔；悬停及设置仍保持快速响应。网络断开或查询失败时，圆环中心显示叉号，保留上次成功数据。
- **Gemini 网页监控**：仅在开启 Gemini 网页数据源时按需启动 WebView2 助手，读取后退出。性能、均衡、节能默认最短间隔分别为 5、10、15 分钟，可分别修改，无变化继续延长；可在设置中关闭定时读取。登录失效暂停后台查询。此为非官方网页读取功能，需遵守 Google 服务条款，不能保证账号不受限制。

- **切换显示软件**：点击圆环（或托盘图标）打开设置，在 **「显示软件」** 下拉框中选择 `仅 Codex`、`仅 Gemini（Antigravity）` 或 `同时显示（Codex + Gemini）`。默认保持 `仅 Codex`，兼容旧版配置。
- **圆环读法**：粗环弧长表示**剩余额度**，细环表示**剩余重置时间比例**；中心百分比在小圆环内省略 `%`；未知数据显示 `?`，刷新失败时保留上次成功数据并标记过期。部分 Antigravity 账户仅返回周额度，在「自动」模式下会自动隐藏五小时圆环。
- **快捷菜单**：悬停查看重置日期与倒计时，点击打开设置，右键刷新或退出；系统托盘提供同样入口。
- **配置保存**：设置保存在 `%LOCALAPPDATA%\CodexQuota\settings.json`。便携使用与覆盖升级均会保留既有配置。

## 从源码编译与升级

进入包含 `Build.ps1` 的目录执行：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Build.ps1 -RunTests
.\Release\CodexQuota.exe
```

若 `Release\CodexQuota.exe` 正在运行，请先结束旧进程再编译覆盖：

```powershell
Stop-Process -Id (Get-Process CodexQuota).Id -Force
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Build.ps1 -RunTests
Start-Process .\Release\CodexQuota.exe -WindowStyle Hidden
```

脚本使用 Windows 自带的 .NET Framework 4.8 C# 编译器和系统 WPF 程序集，无需 Visual Studio 或 .NET SDK。自动测试全部使用模拟协议与测试窗口，无需真实登录。

## 常见问题

- **Windows 安装 Antigravity CLI 时无输出或报 `0x80092013`**：通常是 Windows 证书吊销服务器脱机导致 PowerShell 卡住。可使用 `curl.exe -fSL --ssl-no-revoke` 下载官方 `install.ps1` 查看 `windows_amd64.json` 清单中的下载直链，用浏览器或 `curl.exe -fSL --ssl-no-revoke -C - --max-time 3600` 下载并校验 SHA512 后放入 `%LOCALAPPDATA%\agy\bin\agy.exe`。
- **数据与兼容性**：目前支持单账户、主屏、Windows x64。任务栏附着使用 Win32 原生子窗口，系统更新或第三方任务栏工具可能影响兼容性，可切换为独立悬浮或仅托盘模式。

## 许可证与致谢

Copyright (C) 2026 CodexQuota contributors.

本项目依据 **GNU General Public License v3.0，仅第 3 版**（`GPL-3.0-only`）授权，完整条款见 [LICENSE](LICENSE)。任务栏附着思路参考 [TrafficMonitor](https://github.com/zhongyang219/TrafficMonitor)，本项目独立实现。Codex、Gemini 与 Antigravity 名称及相关商标归各自权利人所有。

### 悬浮卡片与本机 Token 历史（v1.0.0）

悬停热力图日期格可在今日用量行查看该日数据，移开恢复今日。重置日期按系统本地日历显示今天、明天或月日与星期；跨年保留年份，悬停日期可查看完整日期。

悬停圆环即可查看统一样式的额度卡片、准确的本地重置日期时间和倒计时。卡片底部可打开设置或立即刷新对应数据源，刷新仍遵守现有频率限制。Codex 卡片可展开最近 3、7、30 天用量及 90 天热力图；Gemini / Antigravity 仅展示已有额度数据。

Token 统计来自本机 `CODEX_HOME`（默认 `~/.codex`）中的会话日志，而非账户级服务器账单。仅读取 Token 计数和时间戳，按设置中的 Token 统计时区汇总（默认北京时间 UTC+8），增量缓存到每台设备的设置数据目录 `Usage/DailyUsage.json`，不保存会话正文。没有日志记录的日期不会被当成已知的零用量；其他设备、已删除日志及不完整历史可能造成差异。历史日志每日核对一次，每台设备自动保留最近90个自然日，并清除过期缓存。打开 Codex 卡片时，仅低频增量核对有更新的近期会话（常规60秒、节能300秒）；点击立即刷新还可触发至少15秒间隔的手动核对。未找到今日记录时显示「本机暂无记录」，按所选时区 00:00 起的事件增量统计，只有本机日志明确记录为零时才显示 0。尚未同步到本机的会话不会进入统计。在设置 → 日志与 Token 统计中选择 Windows 时区并点击「应用时区并重算本机记录」。重算使用本机仍存在的日志，已删除的源记录无法恢复。额度重置时间仍按 Windows 本地时间显示。

点击卡片左下角详情图标循环切换三个层级：今日、今日及近3/7/30天、全部（含90天热力图）。展开层级随本机设置保存，切换圆环或重启仍保留。用量单位支持 k、M 和 B。日期保持单行，默认基准内容宽度460 DIP。卡片依据所在显示器的分辨率和实际 DPI 自适应缩放，展开时重新测量完整内容并调整窗口高度；可用空间不足时等比缩小，卡片不使用滚动条。左下角详情图标与右下角设置、刷新图标使用同尺寸线条风格。
