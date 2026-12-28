# 安裝 → 啟動 → 截圖 → 移除，確認發佈檔真的能用（CI 使用；會動到目前使用者的安裝）
param([string]$Version = "1.0")
$ErrorActionPreference = "Stop"
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$app = "$env:LOCALAPPDATA\Programs\TubeGrab"
$key = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\TubeGrab"

# 打開安裝程式、翻到授權頁，確認中文姓名沒有變成亂碼
Add-Type @"
using System; using System.Runtime.InteropServices; using System.Text;
public static class Win {
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr p, IntPtr after, string cls, string title);
  [DllImport("user32.dll")] public static extern IntPtr GetDlgItem(IntPtr p, int id);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, StringBuilder l);
  public static string License(IntPtr main) {
    for (var c = FindWindowEx(main, IntPtr.Zero, "#32770", null); c != IntPtr.Zero; c = FindWindowEx(main, c, "#32770", null)) {
      var e = FindWindowEx(c, IntPtr.Zero, "RichEdit20W", null);
      if (e == IntPtr.Zero) e = FindWindowEx(c, IntPtr.Zero, "RichEdit20A", null);
      if (e != IntPtr.Zero) { var b = new StringBuilder(4096); SendMessage(e, 0x000D, (IntPtr)4096, b); return b.ToString(); }
    }
    return "";
  }
}
"@
$ui = Start-Process "$root/dist/TubeGrab-$Version-Windows-x64-Setup.exe" -PassThru
$text = ""
for ($i = 0; $i -lt 30 -and -not $text; $i++) {
    Start-Sleep 1
    $ui.Refresh()
    if ($ui.MainWindowHandle -eq 0) { continue }
    if ($i -gt 1) { [Win]::PostMessage([Win]::GetDlgItem($ui.MainWindowHandle, 1), 0x00F5, 0, 0) | Out-Null; Start-Sleep 1 }   # 下一步
    $text = [Win]::License($ui.MainWindowHandle)
}
Stop-Process $ui
Write-Host ($text -split "`n" | Where-Object { $_ -like "*Copyright*" } | Select-Object -First 1)
if ($text -notlike "*張育丞*") { throw "License page is garbled or missing: '$text'" }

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
