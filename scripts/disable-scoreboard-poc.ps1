param([string]$GameFolder='C:\Program Files (x86)\Steam\steamapps\common\Splitgate 2\PortalWars2\Binaries\Win64')
$ErrorActionPreference='Stop'
if(Get-Process -Name PortalWars2-Win64-Shipping,PortalWars2 -ErrorAction SilentlyContinue){throw 'Close Splitgate before disabling the POC.'}
$list=Join-Path ([IO.Path]::GetFullPath($GameFolder)) 'ue4ss/Mods/mods.txt'
$text=[IO.File]::ReadAllText($list)
$text=[regex]::Replace($text,'(?m)^(\s*SGLStatsPoC\s*:)\s*[01]','$1 0')
[IO.File]::WriteAllText($list,$text,[Text.UTF8Encoding]::new($false))
Write-Output 'POC disabled for next launch. Captures, source files and other mods were retained.'
