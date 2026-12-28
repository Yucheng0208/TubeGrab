# 打包 Windows 發佈檔：產生 dist/ 底下的安裝程式與 .zip（可直接上傳到 GitHub Releases）
# 用法（PowerShell，在專案根目錄）：
#   ./windows/scripts/package.ps1            版本號預設與 macOS 版相同（1.0）
#   ./windows/scripts/package.ps1 1.1
# 需要：.NET 10 SDK、NSIS 3（makensis）
param([string]$Version = "1.0")
$ErrorActionPreference = "Stop"
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$build = if ($env:BUILD_NUMBER) { $env:BUILD_NUMBER } else { git -C $root rev-list --count HEAD }
$name = "TubeGrab-$Version-Windows-x64"
$dist = Join-Path $root "dist"
$stage = Join-Path $root "build/windows/TubeGrab"

function Check($what) { if ($LASTEXITCODE -ne 0) { throw "$what failed ($LASTEXITCODE)" } }

Write-Host "== 1/3 編譯（win-x64，內含 .NET 執行環境）"
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
dotnet publish "$root/windows/TubeGrab/TubeGrab.csproj" -c Release -r win-x64 --self-contained true `
    -p:AppVersion=$Version -p:AppBuild=$build -p:DebugType=none -o $stage
Check "dotnet publish"

New-Item $dist -ItemType Directory -Force | Out-Null
Get-ChildItem $dist -Filter "$name*" | Remove-Item

Write-Host "== 2/3 ZIP（免安裝版）"
Compress-Archive -Path $stage -DestinationPath "$dist/$name.zip"

Write-Host "== 3/3 安裝程式"
# 移除時只刪除安裝過的檔案：由實際檔案產生清單
$list = Join-Path $root "build/windows/uninstall-files.nsh"
$lines = @(Get-ChildItem $stage -Recurse -File | ForEach-Object { 'Delete "$INSTDIR\' + $_.FullName.Substring($stage.Length + 1).Replace("/", "\") + '"' })
$lines += Get-ChildItem $stage -Recurse -Directory | Sort-Object { $_.FullName.Length } -Descending | ForEach-Object { 'RMDir "$INSTDIR\' + $_.FullName.Substring($stage.Length + 1).Replace("/", "\") + '"' }
[IO.File]::WriteAllLines($list, $lines)

# 授權頁要有 BOM，NSIS 才會當成 UTF-8，否則中文姓名會變成亂碼
$license = Join-Path $root "build/windows/license.txt"
[IO.File]::WriteAllText($license, ([IO.File]::ReadAllText("$root/LICENSE") -replace "\r?\n", "`r`n"), [Text.UTF8Encoding]::new($true))

$makensis = (Get-Command makensis -ErrorAction SilentlyContinue).Source
if (-not $makensis) { $makensis = "${env:ProgramFiles(x86)}\NSIS\makensis.exe" }
$v = ($Version -split "[^0-9]+" | Where-Object { $_ }) + @("0", "0", "0", "0")
& $makensis -V2 -INPUTCHARSET UTF8 "-DVERSION=$Version" "-DVERSION4=$($v[0..3] -join '.')" "-DSOURCE=$stage" "-DFILELIST=$list" "-DLICENSE=$license" `
    "-DICON=$root/windows/TubeGrab/Assets/AppIcon.ico" "-DOUTPUT=$dist/$name-Setup.exe" "$root/windows/installer/TubeGrab.nsi"
Check "makensis"

# 用 LF 換行，sha256sum -c 才讀得懂
$sums = Get-ChildItem $dist -Filter "$name*" | ForEach-Object { "$((Get-FileHash $_ -Algorithm SHA256).Hash.ToLower())  $($_.Name)`n" }
[IO.File]::WriteAllText("$dist/SHA256SUMS-Windows.txt", -join $sums)
Get-ChildItem $dist | Format-Table Name, @{ n = "MB"; e = { [math]::Round($_.Length / 1MB, 1) } }
