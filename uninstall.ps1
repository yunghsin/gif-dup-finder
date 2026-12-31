# GIF 重複比對器 — 解除安裝
# 用法：powershell -ExecutionPolicy Bypass -File uninstall.ps1

$ErrorActionPreference = 'Continue'

$path = 'Software\Classes\Directory\shell\GifDupFinder'
$existing = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($path)
if ($existing) {
    $existing.Close()
    [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKeyTree($path)
    Write-Output "已移除資料夾右鍵選單"
}

$lnk = Join-Path ([Environment]::GetFolderPath('Desktop')) 'GIF 重複比對器.lnk'
if (Test-Path -LiteralPath $lnk) {
    Remove-Item -LiteralPath $lnk -Force
    Write-Output '已移除桌面捷徑'
}

$dst = Join-Path $env:LOCALAPPDATA 'Programs\GifDupFinder'
if (Test-Path -LiteralPath $dst) {
    Remove-Item -LiteralPath $dst -Recurse -Force
    Write-Output "已刪除 $dst"
}

Write-Output '解除安裝完成（搬移紀錄仍保留在 %LOCALAPPDATA%\GifDupFinder）。'
