param([string]$GameFolder='C:\Program Files (x86)\Steam\steamapps\common\Splitgate 2\PortalWars2\Binaries\Win64')
$ErrorActionPreference='Stop'
if(Get-Process -Name PortalWars2-Win64-Shipping,PortalWars2 -ErrorAction SilentlyContinue){throw 'Close Splitgate before installing the POC.'}
$gameRoot=[IO.Path]::GetFullPath($GameFolder)
if(-not (Test-Path -LiteralPath (Join-Path $gameRoot 'PortalWars2-Win64-Shipping.exe')) -or -not (Test-Path -LiteralPath (Join-Path $gameRoot 'ue4ss/UE4SS.dll'))){throw 'Select the existing UE4SS-enabled game Win64 folder.'}
$source=Join-Path (Split-Path $PSScriptRoot -Parent) 'mods/SGLStatsPoC'
$destination=Join-Path $gameRoot 'ue4ss/Mods/SGLStatsPoC'
$output=Join-Path $env:LOCALAPPDATA 'SGL/ScoreboardPoC'
$backup=Join-Path $output ('Backups/'+(Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
New-Item -ItemType Directory -Force -Path $backup | Out-Null
$list=Join-Path $gameRoot 'ue4ss/Mods/mods.txt'
Copy-Item -LiteralPath $list -Destination (Join-Path $backup 'mods.txt')
if(Test-Path -LiteralPath $destination){Copy-Item -LiteralPath $destination -Destination (Join-Path $backup 'SGLStatsPoC') -Recurse}
New-Item -ItemType Directory -Force -Path $destination | Out-Null
Copy-Item -Path (Join-Path $source 'Scripts') -Destination $destination -Recurse -Force
$exe=Join-Path $gameRoot 'PortalWars2-Win64-Shipping.exe'
$version=[string][Diagnostics.FileVersionInfo]::GetVersionInfo($exe).FileVersion
$hash=(Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash
$build="return {gameExecutableSha256='$hash',fileVersion='"+$version.Replace("'",'')+"'}"
[IO.File]::WriteAllText((Join-Path $destination 'Scripts/installed-build.lua'),$build,[Text.UTF8Encoding]::new($false))
$text=[IO.File]::ReadAllText($list)
$text=[regex]::Replace($text,'(?m)^\s*SGLStatsPoC\s*:.*(?:\r?\n|$)','')
if($text -match '(?m)^Keybinds\s*:'){$text=[regex]::Replace($text,'(?m)^(Keybinds\s*:)','SGLStatsPoC : 1'+[Environment]::NewLine+'$1')}
else{$text=$text.TrimEnd()+[Environment]::NewLine+'SGLStatsPoC : 1'+[Environment]::NewLine}
[IO.File]::WriteAllText($list,$text,[Text.UTF8Encoding]::new($false))
Write-Output ('Installed local-only POC. Output: '+$output)
Write-Output ('Backup: '+$backup)
