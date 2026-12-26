param([switch]$Demo)
$Smoke = $true
. "$PSScriptRoot/common.ps1"
$simulator = Invoke-OpsCompose ps --status running -q simulator
$gateway = Invoke-OpsCompose ps --status running -q web
if (!$gateway -or !$simulator) { throw 'Start the isolated project with deploy/start.ps1 -Smoke first.' }
$values = @{}
foreach ($line in Get-Content -LiteralPath $envPath) {
    if ($line -match '^OPS_ADMIN_(EMAIL|PASSWORD)=(.+)$') { $values[$Matches[1]] = $Matches[2] }
}
if (!$values.EMAIL -or !$values.PASSWORD) { throw 'Missing synthetic administrator settings.' }
$settings = @{
    Security__AdminEmail = $values.EMAIL
    Security__AdminPassword = $values.PASSWORD
    OPSPILOT_SYNTHETIC = 'yes'
    OPS_SMOKE_SIMULATOR = $simulator
    NODE_EXTRA_CA_CERTS = Join-Path $root '.local/web-trust.crt'
}
$previous = @{}
Push-Location (Join-Path $root 'OpsPilot.Web')
try {
    foreach ($name in $settings.Keys) {
        $previous[$name] = [Environment]::GetEnvironmentVariable($name)
        [Environment]::SetEnvironmentVariable($name, $settings[$name])
    }
    if ($Demo) { node e2e/demo.mjs } else { node e2e/smoke.mjs --container }
    if ($LASTEXITCODE) { throw 'Container Playwright smoke failed.' }
} finally {
    foreach ($name in $previous.Keys) { [Environment]::SetEnvironmentVariable($name, $previous[$name]) }
    Pop-Location
}
