param([switch]$Smoke)
. "$PSScriptRoot/common.ps1"
Invoke-OpsCompose ps --all
