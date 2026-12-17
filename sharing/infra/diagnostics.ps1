param(
    [Parameter(Mandatory)][string]$Profile,
    [ValidateSet('Users','Crashes')][string]$View = 'Users',
    [ValidatePattern('^\d{1,20}$')][string]$DiscordId,
    [string]$Region = 'us-west-2',
    [string]$StackName = 'sgl-sharing'
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'budget-helpers.ps1')
$table = (Get-SglStackOutputs -Profile $Profile -Region $Region -StackName $StackName).TableName
if (!$table) { throw 'Missing sharing table output.' }
$condition = 'pk = :pk'
$values = ':pk={S=DIAG#' + $View.ToUpperInvariant() + '}'
if ($DiscordId) {
    if ($View -eq 'Users') {
        $condition += ' AND sk = :id'
        $values += ',:id={S=' + $DiscordId + '}'
    } else {
        $condition += ' AND begins_with(sk, :id)'
        $values += ',:id={S=' + $DiscordId + '#}'
    }
}
$json = & aws dynamodb query --table-name $table --key-condition-expression $condition --expression-attribute-values $values --profile $Profile --region $Region --output json --no-cli-pager
if ($LASTEXITCODE -ne 0) { throw 'Could not read SGL diagnostics.' }
$items = ($json | Out-String | ConvertFrom-Json).Items
if ($View -eq 'Users') {
    $items | Sort-Object { $_.lastSeenAt.S } -Descending | ForEach-Object {
        [pscustomobject]@{
            DiscordId = $_.sk.S
            Name = $_.displayName.S
            LastLoginUTC = $_.lastLoginAt.S
            LoginVersion = $_.lastLoginVersion.S
            LastSeenUTC = $_.lastSeenAt.S
            Version = $_.lastSeenVersion.S
        }
    }
} else {
    $now = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
    $items | Where-Object { [long]$_.expiresAt.N -gt $now } | Sort-Object { [long]$_.occurredAt.N } -Descending | ForEach-Object {
        [pscustomobject]@{
            DiscordId = $_.discordId.S
            TimeUTC = [DateTimeOffset]::FromUnixTimeSeconds([long]$_.occurredAt.N).UtcDateTime.ToString('u')
            Version = $_.version.S
            Source = $_.source.S
            Code = $_.code.S
            Log = $_.log.L.S -join [Environment]::NewLine
            Id = $_.id.S
        }
    }
}
