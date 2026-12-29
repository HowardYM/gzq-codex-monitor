param([string]$Output="GZQ-Codex-Monitor.exe")
. "$PSScriptRoot\refs.ps1"
& "$fx\csc.exe" /nologo /target:winexe /optimize+ /codepage:65001 @refs "/out:$Output" Quota.cs Alerts.cs Gmail.cs Toast.cs NativeFeed.cs

