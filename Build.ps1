$ErrorActionPreference = 'Stop'
$f = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $f 'csc.exe'
$refs = @('System.dll','System.Core.dll','System.Windows.Forms.dll','System.Drawing.dll')
$argsList = $refs | ForEach-Object { '/reference:' + (Join-Path $f $_) }
$bin = Join-Path $PSScriptRoot 'NetRateWidget.exe'
& $csc /nologo /target:winexe /optimize+ /warn:4 /platform:anycpu "/out:$bin" @argsList (Join-Path $PSScriptRoot 'NetRateWidget.cs')
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
$p = Start-Process -FilePath $bin -ArgumentList '--test' -Wait -PassThru -WindowStyle Hidden
if ($p.ExitCode -ne 0) { throw "Rate tests failed: $($p.ExitCode)" }
Write-Output "Built and passed rate tests: $bin"