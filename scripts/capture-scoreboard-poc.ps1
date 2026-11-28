param(
 [ValidateSet('Capture','Discover','WatchEnd')][string]$Mode='Capture',
 [int]$TimeoutSeconds=180,
 [string]$LogPath=(Join-Path $env:LOCALAPPDATA 'PortalWars2/Saved/Logs/PortalWars2.log')
)
$ErrorActionPreference='Stop'
if(-not (Get-Process -Name PortalWars2-Win64-Shipping,PortalWars2 -ErrorAction SilentlyContinue)){throw 'Launch Splitgate with the diagnostic mod enabled first.'}
$output=Join-Path $env:LOCALAPPDATA 'SGL/ScoreboardPoC'
if(-not (Test-Path -LiteralPath (Join-Path $output 'status.json'))){throw 'Install the POC and launch Splitgate first.'}
function Request-Capture([string]$Command){
 $ready=Get-Content -LiteralPath (Join-Path $output 'status.json') -Raw -Encoding UTF8|ConvertFrom-Json
 if($ready.protocolVersion -ne 2 -or $ready.runtimeSession -notmatch '^[A-Za-z0-9_-]{1,96}$'){throw 'Update the local scoreboard collector, then restart Splitgate.'}
 $id=[guid]::NewGuid().ToString('N')
 $request=Join-Path $output 'request.txt'
 $temp=$request+'.next'
 [IO.File]::WriteAllText($temp,($Command+' '+$id+' '+$ready.runtimeSession),[Text.UTF8Encoding]::new($false))
 # File.Replace is available in Windows PowerShell 5.1 as well as PowerShell 7.
 # A real backup path avoids PowerShell 5.1 binding $null as an empty path.
 if([IO.File]::Exists($request)){[IO.File]::Replace($temp,$request,($request+'.previous'))}else{[IO.File]::Move($temp,$request)}
 $until=[DateTime]::UtcNow.AddSeconds(15)
 while([DateTime]::UtcNow -lt $until){
  $response=Join-Path $output ($Command+'-'+$id+'.json')
  if(Test-Path -LiteralPath $response){
   $report=Get-Content -LiteralPath $response -Raw -Encoding UTF8|ConvertFrom-Json
   if($report.requestId -ne $id -or $report.runtimeSession -ne $ready.runtimeSession){throw 'Scoreboard response identity did not match.'}
   return @{Path=$response;Report=$report}
  }
  Start-Sleep -Milliseconds 150
 }
 throw 'The diagnostic mod did not respond within 15 seconds.'
}
if($Mode -eq 'WatchEnd'){
 if($TimeoutSeconds -lt 10 -or $TimeoutSeconds -gt 3600){throw 'Use a watch timeout between 10 and 3600 seconds.'}
 $stream=[IO.File]::Open($LogPath,[IO.FileMode]::Open,[IO.FileAccess]::Read,([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
 try{
  $null=$stream.Seek(0,[IO.SeekOrigin]::End)
  $reader=[IO.StreamReader]::new($stream,[Text.UTF8Encoding]::new($false,$true),$false,4096,$true)
  $deadline=[DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
  $pending='';$found=$false
  Write-Output 'Waiting for the next SERVER postgame log event. No scoreboard values are polled.'
  while([DateTime]::UtcNow -lt $deadline){
   if($stream.Length -lt $stream.Position){throw 'The game log was truncated; start a new watcher.'}
   $pending+=$reader.ReadToEnd()
   $lines=$pending -split "`n"; $pending=$lines[-1]
   if($pending.Length -gt 65536){throw 'Game log line exceeds its bound.'}
   foreach($line in $lines|Select-Object -SkipLast 1){
    if($line.TrimEnd("`r") -match '^\[\d{4}\.\d{2}\.\d{2}-[^\]]+\]\[\s*\d+\]LogGF1047Experience: Starting experience load \(SERVER\): Default__EXP_PostGame_Generic_C$'){$found=$true;break}
   }
   if($found){break}
   Start-Sleep -Milliseconds 300
  }
  if(-not $found){throw 'No SERVER postgame event arrived before the timeout.'}
 } finally {if($reader){$reader.Dispose()};$stream.Dispose()}
 Write-Output 'Postgame detected. Waiting briefly for final scoreboard data.'
 Start-Sleep -Seconds 2
 for($attempt=0;$attempt -lt 3;$attempt++){
  $result=Request-Capture 'capture'
  if($result.Report.success -and $result.Report.data.status -eq 'captured'){break}
  if($attempt -lt 2){Start-Sleep -Seconds 2}
 }
}else{$result=Request-Capture $(if($Mode -eq 'Discover'){'discover'}else{'capture'})}
if(-not $result.Report.success){throw ('Capture failed: '+$result.Report.error)}
Write-Output ('Local JSON: '+$result.Path)
if($Mode -ne 'Discover'){
 if($result.Report.data.status -ne 'captured'){throw ('Scoreboard not ready: '+$result.Report.data.reason)}
 Write-Output ('Captured '+$result.Report.data.playerCount+' player rows. No upload was performed.')
}
