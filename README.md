# GZQ Codex 额度监控

v0.3.1 · 工程目录 GZQ-Codex-Monitor。沿用旧版配置目录、提醒记录和凭据条目，避免重复授权。

Windows 11 桌面 Codex 额度悬浮窗，显示 5 小时与每周剩余比例、重置时间、倒计时和最近同步时间。支持 Windows 通知和可选 Gmail 提醒。

## 启动

1. 使用 Windows 11 x64 和已登录的 Microsoft Store 版 Codex 桌面客户端。首次使用时先打开客户端，保持它运行。
2. 从 [Releases](https://github.com/HowardYM/gzq-codex-monitor/releases/latest) 下载 GZQ-Codex-Monitor.exe，保存到固定目录后双击。也可下载包含本文档的便携 ZIP。程序未做代码签名。
3. 左键拖动，右键可立即刷新、校准、置顶、锁定、设置透明度、开机自启、配置通知或退出。升级前先从右键菜单退出旧版。

## 同步与提醒

程序启动独立的本机 Codex app-server 子进程，使用标准输入输出调用 account/rateLimits/read，目标每 30 秒复核一次。遵循本机 CODEX_HOME，默认使用用户目录下的 .codex。只读取额度，不发送模型请求。

新日志中同一周期的用量增加可提前显示，随后由接口复核。超过 120 秒未获接口确认时隐藏过期数据。接口限流、网络延迟、客户端安装路径或协议变化都可能影响同步。没有可靠的重置后数据时，不推断已恢复到 100%。

两个周期均支持重置前 30 分钟、确认重置后和剩余低于 10% 的提醒。按渠道、周期和事件记录发送尝试，避免重启后重复通知。为防止重复，发送失败后不自动重试。程序退出时无法后台提醒。

## 隐私与设置

- 设置、同步路径和提醒记录位于 %LOCALAPPDATA%\OPC-QUOTA-001，不随发行包分发。
- Gmail 默认关闭。通过右键设置发件地址、收件地址和 Google 应用专用密码，保存在当前用户的 Windows 凭据管理器中，条目为 OPC-QUOTA-001/Gmail。通过 smtp.gmail.com 的 587 端口使用 STARTTLS 发送。请勿输入 Google 账户登录密码。
- 卸载前关闭登录自启并退出程序。如需移除 Gmail 授权，请在 Google 账户撤销应用专用密码，并在凭据管理器移除对应条目。

## 构建和测试

在项目根目录使用 PowerShell 和系统 .NET Framework 4.x 编译器。

```powershell
.\build.ps1 -Output .\GZQ-Codex-Monitor-local.exe
.\verify.ps1
Get-FileHash .\GZQ-Codex-Monitor.exe -Algorithm SHA256
```

不带参数的测试使用模拟时间，不发送邮件。下载的二进制文件可与发行页 SHA256SUMS.txt 核对。
