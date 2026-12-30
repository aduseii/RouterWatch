# On real Windows: an installed older copy updates itself while hidden; the new one must answer on its port.
param([string]$old, [string]$new, [string]$name)
$work = Join-Path $env:TEMP "upd-$name"; New-Item -ItemType Directory -Force "$work\serve" | Out-Null
Copy-Item $old "$work\app" -Recurse
$version = (Get-Item "$new\RouterWatch.exe").VersionInfo.FileVersion -replace '\.0$', ''
Compress-Archive "$new\*" "$work\serve\Router-Watch.zip" -Force
@{ version = $version; notes = "test"; sha256 = (Get-FileHash "$work\serve\Router-Watch.zip").Hash } | ConvertTo-Json | Set-Content "$work\serve\update.json"
Remove-Item "$env:APPDATA\RouterWatch" -Recurse -Force -ErrorAction SilentlyContinue
$web = Start-Process python "-m http.server 8111 --bind 127.0.0.1 --directory `"$work\serve`"" -PassThru
$env:ROUTERWATCH_TEST_UPDATES = "http://127.0.0.1:8111/"
Start-Process "$work\app\RouterWatch.exe" "--portable --tray"
Start-Sleep 75
$now = (Get-Item "$work\app\RouterWatch.exe").VersionInfo.FileVersion -replace '\.0$', ''
$running = @(Get-Process RouterWatch -ErrorAction SilentlyContinue).Count
$log = if (Test-Path "$env:APPDATA\RouterWatch\error.log") { Get-Content "$env:APPDATA\RouterWatch\error.log" -Raw } else { "" }
$answers = try { (Invoke-WebRequest http://127.0.0.1:8765/ -SkipHttpErrorCheck -TimeoutSec 5).StatusCode } catch { 0 }
"$name`: file is $now (wanted $version), copies running $running, page answers $answers, log: $log"
Get-Process RouterWatch -ErrorAction SilentlyContinue | Stop-Process -Force; Stop-Process $web -Force; Start-Sleep 2
if ($now -ne $version -or $running -ne 1 -or $answers -ne 200 -or $log -match "Start:|Page:") { throw "$name failed" }
