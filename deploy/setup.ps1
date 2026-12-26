[CmdletBinding()]
param([switch]$Trust, [switch]$CI)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$windowsHost = $env:OS -eq 'Windows_NT'
if ($CI -and ($windowsHost -or $env:GITHUB_ACTIONS -ne 'true')) { throw 'CI certificates are only for ephemeral Linux Actions runners.' }
if ($Trust -and !$windowsHost) { throw 'Trust is supported only on Windows.' }

function New-RandomValue {
    $buffer = New-Object byte[] 48
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($buffer) } finally { $rng.Dispose() }
    [Convert]::ToBase64String($buffer)
}
function Write-EnvironmentFile([string]$FileName, [string]$PfxPassword) {
    $values = @(
        'OPS_SA_PASSWORD=Aa9!' + (New-RandomValue)
        'OPS_DB_PASSWORD=Aa9!' + (New-RandomValue)
        'OPS_JWT_KEY=' + (New-RandomValue)
        'OPS_ADMIN_EMAIL=admin@opspilot.local'
        'OPS_ADMIN_PASSWORD=Aa9!' + (New-RandomValue)
        'OPS_PFX_PASSWORD=' + $PfxPassword
    )
    [IO.File]::WriteAllLines((Join-Path $root $FileName), [string[]]$values, [Text.Encoding]::ASCII)
    if (!$windowsHost) {
        chmod 600 $FileName
        if ($LASTEXITCODE) { throw 'Could not protect environment file.' }
    }
}
function Invoke-CertificateCommand {
    & $openssl @args
    if ($LASTEXITCODE) { throw 'OpenSSL failed. Check the local OpenSSL installation.' }
}
Push-Location $root
try {
    if (!(Test-Path .local)) {
        if (Test-Path .env) { throw 'Existing .env found. Refusing to overwrite it.' }
        $command = Get-Command openssl -ErrorAction SilentlyContinue
        if ($command) { $openssl = $command.Source }
        elseif ($windowsHost -and (Test-Path "$env:ProgramFiles\Git\usr\bin\openssl.exe")) {
            $openssl = "$env:ProgramFiles\Git\usr\bin\openssl.exe"
        } else { throw 'Install OpenSSL 3 or Git for Windows.' }
        New-Item -ItemType Directory -Path .local | Out-Null
        if ($windowsHost) {
            $account = [Security.Principal.WindowsIdentity]::GetCurrent().Name
            icacls .local /inheritance:r /grant:r "$($account):(OI)(CI)F" | Out-Null
            if ($LASTEXITCODE) { throw 'Could not protect .local.' }
        } else {
            chmod 700 .local
            if ($LASTEXITCODE) { throw 'Could not protect .local.' }
        }
        $common = @('-new', '-newkey', 'rsa:3072', '-nodes', '-sha256')
        Invoke-CertificateCommand req @common -x509 -days 365 -subj /CN=api -addext 'subjectAltName=DNS:api' -addext 'basicConstraints=critical,CA:FALSE' -keyout .local/api.key -out .local/api.crt
        $pfx = New-RandomValue
        $env:OPS_SETUP_PFX = $pfx
        try {
            Invoke-CertificateCommand pkcs12 -export -in .local/api.crt -inkey .local/api.key -out .local/api.pfx -passout env:OPS_SETUP_PFX
        } finally { Remove-Item Env:OPS_SETUP_PFX -ErrorAction SilentlyContinue }
        if ($CI) {
            Invoke-CertificateCommand req @common -x509 -days 2 -subj /CN=OpsPilotEphemeralCI -addext 'basicConstraints=critical,CA:TRUE' -keyout .local/issuer.key -out .local/web-trust.crt
            Invoke-CertificateCommand req @common -subj /CN=127.0.0.1 -keyout .local/web.key -out .local/web.csr
            @('subjectAltName=IP:127.0.0.1','extendedKeyUsage=serverAuth','basicConstraints=critical,CA:FALSE') | Set-Content .local/extensions -Encoding ascii
            Invoke-CertificateCommand x509 -req -in .local/web.csr -CA .local/web-trust.crt -CAkey .local/issuer.key -CAcreateserial -days 1 -extfile .local/extensions -out .local/web.crt
        } else {
            Invoke-CertificateCommand req @common -x509 -days 365 -subj /CN=127.0.0.1 -addext 'subjectAltName=IP:127.0.0.1' -addext 'basicConstraints=critical,CA:FALSE' -addext 'extendedKeyUsage=serverAuth' -keyout .local/web.key -out .local/web.crt
            Copy-Item .local/web.crt .local/web-trust.crt
        }
        if (!$windowsHost) {
            # Only the encrypted PFX and public certificates are mounted into the unprivileged API.
            chmod 644 .local/api.pfx .local/api.crt
            if ($LASTEXITCODE) { throw 'API certificate permissions failed.' }
        }
        Write-EnvironmentFile '.local/deploy.env' $pfx
        Write-EnvironmentFile '.local/smoke.env' $pfx
        Write-Output 'Created isolated configuration and TLS material. No services started.'
    }
    foreach ($name in 'deploy.env','smoke.env','web.key','web.crt','web-trust.crt','api.crt','api.pfx') {
        if (!(Test-Path ".local/$name" -PathType Leaf)) { throw "Incomplete setup. Restore .local/$name from backup. No existing file was replaced." }
    }
    if ($Trust) {
        $certificate = New-Object Security.Cryptography.X509Certificates.X509Certificate2((Resolve-Path .local/web.crt).Path)
        if ($certificate.Subject -ne 'CN=127.0.0.1' -or $certificate.Issuer -ne $certificate.Subject -or
            !($certificate.Extensions | Where-Object { $_.Oid.Value -eq '2.5.29.19' -and !$_.CertificateAuthority })) {
            throw 'Expected a self-signed non-CA loopback server certificate.'
        }
        Import-Certificate -FilePath (Resolve-Path .local/web.crt).Path -CertStoreLocation Cert:\CurrentUser\Root | Select-Object Thumbprint,Subject
    }
    Write-Output 'Configuration ready. Existing credentials were preserved.'
} finally { Pop-Location }
