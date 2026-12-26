param([switch]$Smoke, [switch]$NoBuild)
. "$PSScriptRoot/common.ps1"
Invoke-OpsCompose config --quiet
if (!$NoBuild) {
    foreach ($service in 'api','simulator','web') { Invoke-OpsCompose build $service }
}
Invoke-OpsCompose up -d --no-build --wait --wait-timeout 660
Write-Output "Ready at https://127.0.0.1:8443/login ($project)"
