param([switch]$Uninstall, [switch]$DontLaunch)
$ErrorActionPreference='Stop'
$exe=Join-Path $PSScriptRoot 'NetRateWidget.exe'
$startup=Join-Path ([Environment]::GetFolderPath('Startup')) 'NetRateWidget.lnk'
$menu=Join-Path ([Environment]::GetFolderPath('Programs')) '实时网速小挂件.lnk'
$shell=New-Object -ComObject WScript.Shell
foreach($link in @($startup,$menu)) {
    if((Test-Path -LiteralPath $link) -and $shell.CreateShortcut($link).TargetPath -ne $exe) {
        throw "已存在同名但指向其他位置的快捷方式：$link"
    }
}
if($Uninstall) {
    Get-Process -Name NetRateWidget -ErrorAction SilentlyContinue | Where-Object Path -EQ $exe | Stop-Process
    foreach($link in @($startup,$menu)) {
        if(Test-Path -LiteralPath $link) { Remove-Item -LiteralPath $link }
    }
    Write-Output '已移除两个快捷方式。可执行文件和源码保留。'
    return
}
if(!(Test-Path -LiteralPath $exe)) {throw '请先运行 Build.ps1。'}
foreach($link in @($startup,$menu)) {
    $shortcut=$shell.CreateShortcut($link)
    $shortcut.TargetPath=$exe
    $shortcut.WorkingDirectory=$PSScriptRoot
    $shortcut.Description='实时网速：每秒显示当前上传和下载速度'
    $shortcut.Save()
    if($shell.CreateShortcut($link).TargetPath -ne $exe) {throw "快捷方式未正确保存：$link"}
}
if(!$DontLaunch) { Start-Process -FilePath $exe }