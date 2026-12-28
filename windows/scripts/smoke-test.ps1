# 安裝 → 啟動 → 截圖 → 移除，確認發佈檔真的能用（CI 使用；會動到目前使用者的安裝）
param([string]$Version = "1.0")
$ErrorActionPreference = "Stop"
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$app = "$env:LOCALAPPDATA\Programs\TubeGrab"
$key = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\TubeGrab"

$p = Start-Process "$root/dist/TubeGrab-$Version-Windows-x64-Setup.exe" "/S" -Wait -PassThru
if ($p.ExitCode -ne 0) { throw "Setup exited with $($p.ExitCode)" }
if ((Get-ItemProperty $key).DisplayVersion -ne $Version) { throw "Wrong version in Apps list" }
if ((Get-Item "$app\TubeGrab.exe").VersionInfo.ProductVersion -notlike "$Version+*") { throw "Wrong exe version" }

$run = Start-Process "$app\TubeGrab.exe" -PassThru
Start-Sleep 15
$run.Refresh()
if ($run.HasExited) { throw "TubeGrab exited with $($run.ExitCode)" }
if ($run.MainWindowTitle -ne "TubeGrab") { throw "No main window ('$($run.MainWindowTitle)')" }
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
$b = [System.Windows.Forms.SystemInformation]::VirtualScreen
$bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
[System.Drawing.Graphics]::FromImage($bmp).CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size)
$bmp.Save("$root/smoke.png")
$log = "$env:LOCALAPPDATA\TubeGrab\error.log"
if (Test-Path $log) { Get-Content $log }

$run.CloseMainWindow() | Out-Null
if (-not $run.WaitForExit(15000)) { throw "TubeGrab did not close" }

# _?= 讓移除程式在原地執行，才等得到它結束
Start-Process "$app\Uninstall.exe" "/S _?=$app" -Wait
$left = Get-ChildItem $app -Recurse -File -ErrorAction SilentlyContinue | Where-Object Name -ne "Uninstall.exe"
if ($left) { throw "Files left after uninstall: $($left.FullName -join ', ')" }
if (Test-Path $key) { throw "Apps entry left after uninstall" }
Write-Host "OK"
