param(
    [Parameter(Mandatory)] [string] $CredentialPath,
    [switch] $PasswordForm
)

$ErrorActionPreference = 'Stop'
$credential = Import-Clixml -LiteralPath $CredentialPath
if ($credential -isnot [pscredential]) { throw 'Expected a Windows-protected development credential.' }
$arguments = @((Join-Path $PSScriptRoot '..\e2e\https.mjs'), '--open-dashboard')
if ($PasswordForm) { $arguments += '--password-form' }

# Only the child receives the login values. Do not put them in shell history or on the clipboard.
$process = New-Object System.Diagnostics.ProcessStartInfo
$process.FileName = (Get-Command node.exe -CommandType Application).Source
$process.UseShellExecute = $false
$process.Arguments = ($arguments | ForEach-Object { '"' + $_ + '"' }) -join ' '
$process.EnvironmentVariables['Security__AdminEmail'] = $credential.UserName
$process.EnvironmentVariables['Security__AdminPassword'] = $credential.GetNetworkCredential().Password
try {
    $child = [System.Diagnostics.Process]::Start($process)
} finally {
    $process.EnvironmentVariables.Remove('Security__AdminPassword')
    $credential = $null
}
$child.WaitForExit()
if ($child.ExitCode -ne 0) { throw 'Login did not complete. Check the running demo instance and credential before retrying.' }
