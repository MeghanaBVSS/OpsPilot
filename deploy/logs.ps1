param([switch]$Smoke, [ValidateSet('api','web','simulator','sql','migrate')][string]$Service = 'api', [switch]$Follow)
. "$PSScriptRoot/common.ps1"
$options = @('logs','--tail','100')
if ($Follow) { $options += '--follow' }
Invoke-OpsCompose @options $Service
