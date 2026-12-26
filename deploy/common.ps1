$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$project = if ($Smoke) { 'opspilot19-smoke' } else { 'opspilot19' }
$file = if ($Smoke) { '.local/smoke.env' } else { '.local/deploy.env' }
$envPath = Join-Path $root $file
if (!(Test-Path $envPath)) { throw 'Run deploy/setup.ps1 first.' }
if ((Get-ChildItem Env: | Where-Object Name -Match '^OPS_(SA_PASSWORD|DB_PASSWORD|JWT_KEY|ADMIN_EMAIL|ADMIN_PASSWORD|PFX_PASSWORD)$')) {
    throw 'Clear conflicting OPS_* variables first. Compose must use the chosen isolated environment file.'
}
$composeArgs = @('compose', '--parallel', '1', '--project-directory', $root, '--project-name', $project, '--env-file', $envPath, '-f', (Join-Path $root 'compose.yaml'))
if ($Smoke) { $composeArgs += @('-f', (Join-Path $root 'compose.smoke.yaml')) }
function Invoke-OpsCompose {
    & docker @composeArgs @args
    if ($LASTEXITCODE) { throw "Compose failed for $project." }
}
