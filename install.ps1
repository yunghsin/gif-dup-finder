# GIF 重複比對器 — 安裝腳本（只寫目前使用者的註冊表，不需要管理員權限）
# 用法：powershell -ExecutionPolicy Bypass -File install.ps1

$ErrorActionPreference = 'Stop'

$src = $PSScriptRoot
$dst = Join-Path $env:LOCALAPPDATA 'Programs\GifDupFinder'
$exeSrc = Join-Path $src 'GifDupFinder.exe'

if (-not (Test-Path -LiteralPath $exeSrc)) {
    throw "找不到 GifDupFinder.exe，請把本腳本和 exe 放在同一個資料夾。"
}

if (-not (Test-Path -LiteralPath $dst)) { New-Item -ItemType Directory -Path $dst -Force | Out-Null }
Copy-Item -LiteralPath $exeSrc -Destination $dst -Force
$icoSrc = Join-Path $src 'icon.ico'
if (Test-Path -LiteralPath $icoSrc) { Copy-Item -LiteralPath $icoSrc -Destination $dst -Force }

$exe = Join-Path $dst 'GifDupFinder.exe'

# 資料夾右鍵 →「尋找重複 GIF」
$path = 'Software\Classes\Directory\shell\GifDupFinder'
$key = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey($path)
$key.SetValue('', '尋找重複 GIF(&D)', [Microsoft.Win32.RegistryValueKind]::String)
$key.SetValue('Icon', ($exe + ',0'), [Microsoft.Win32.RegistryValueKind]::String)
$ck = $key.CreateSubKey('command')
$ck.SetValue('', ('"' + $exe + '" "%1"'), [Microsoft.Win32.RegistryValueKind]::String)
$ck.Close()
$key.Close()

# 桌面捷徑
$desktop = [Environment]::GetFolderPath('Desktop')
$lnk = Join-Path $desktop 'GIF 重複比對器.lnk'
$ws = New-Object -ComObject WScript.Shell
$shortcut = $ws.CreateShortcut($lnk)
$shortcut.TargetPath = $exe
$shortcut.WorkingDirectory = $dst
$shortcut.IconLocation = ($exe + ',0')
$shortcut.Description = '找出資料夾裡重複的 GIF'
$shortcut.Save()

Write-Output "安裝到：$dst"
Write-Output "已註冊：資料夾右鍵「尋找重複 GIF」"
Write-Output "已建立桌面捷徑：$lnk"
