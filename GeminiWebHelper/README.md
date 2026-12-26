# GeminiWebHelper

独立的后台 WebView2 辅助程序，供 `CodexQuota` 读取 `https://gemini.google.com/usage` 的真实「当前用量」与「每周限额」，主程序 `CodexQuota.exe` 因此保持零 NuGet 依赖。

## 构建

需要 .NET SDK 或 Visual Studio Build Tools（可访问 NuGet）：

```powershell
cd GeminiWebHelper
dotnet build -c Release
```

生成产物位于 `GeminiWebHelper\bin\Release\net48\GeminiWebHelper.exe`（`CodexQuota` 会自动发现该路径，也可以在设置里手动选择）。

## 登录与运行

- 首次使用：在 `CodexQuota` 设置中点击 **「登录 Gemini 账号…」**（或运行 `GeminiWebHelper.exe --login`），完成 Google 登录与 2FA 后关闭窗口。
- 后台抓取：`CodexQuota` 会自动调用 `GeminiWebHelper.exe --fetch`，使用 `%LOCALAPPDATA%\CodexQuota\GeminiWebView2` 独立会话目录静默抓取并输出 JSON。
