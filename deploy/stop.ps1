param([switch]$Smoke)
. "$PSScriptRoot/common.ps1"
Invoke-OpsCompose down --timeout 40
Write-Output 'Persistent volumes retained.'
