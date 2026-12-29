. "$PSScriptRoot\refs.ps1"
& "$fx\csc.exe" /nologo /main:Verify /codepage:65001 @refs /out:Verify.exe Verify.cs Quota.cs Alerts.cs Gmail.cs Toast.cs NativeFeed.cs
if($LASTEXITCODE -eq 0){.\Verify.exe @args}

