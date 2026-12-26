# OpsPilot API security

## Start safely

The API uses the same SQL Server database and the existing OpsPilotDbContext. Migration 20261225145026_ApiSecurity adds the seven ASP.NET Core Identity tables plus UserSessions, RefreshGrants, ServiceApiKeys and SecurityAuditEvents. Apply migrations before running the API in another environment. The API does not migrate or reset the database on startup.

Use the HTTPS launch profile with a trusted developer certificate. The local base URL is https://localhost:7014. The HTTP-only profile cannot serve authenticated requests. The simulator is a separate development process and should remain isolated.

| Setting as environment variable | Purpose |
| --- | --- |
| Security__AdminEmail, Security__AdminPassword | Supply together for the first startup only. Use a password manager. Remove both after confirming login. |
| Security__SigningKey | Base64 of 32–128 bytes generated with a cryptographic random number generator. Required outside Development. Use a different key in each environment. |
| Security__Issuer, Security__Audience | Default to OpsPilot and OpsPilot.API. Set distinct, stable values per deployment. |
| Security__AccessMinutes, Security__RefreshDays | Default to 15 minutes and 7 days. Accepted ranges are 1–60 minutes and 1–90 days. |

Use a secret manager or process-level environment variables. Development also supports .NET User Secrets under the API project's UserSecretsId, with configuration paths such as `Security:AdminEmail`. Keep all secret values out of appsettings, launch profiles, logs, shell history and screenshots. For a temporary Development session, this PowerShell example generates a signing key in memory and prompts for bootstrap credentials without echoing the password. Remove bootstrap values from the launch environment after the first run. Never run these prompts while recording a terminal.

~~~powershell
$key = [byte[]]::new(32)
$rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
$rng.GetBytes($key)
$rng.Dispose()
$env:Security__SigningKey = [Convert]::ToBase64String($key)
[Array]::Clear($key, 0, $key.Length)
$credential = Get-Credential -Message 'Initial OpsPilot administrator. Enter the email as the username.'
$env:Security__AdminEmail = $credential.UserName
$env:Security__AdminPassword = $credential.GetNetworkCredential().Password
try {
    dotnet run --project OpsPilot.API --launch-profile https
} finally {
    Remove-Item Env:Security__AdminPassword, Env:Security__AdminEmail
    $credential = $null
}
~~~

IdentityBootstrap creates missing fixed roles and an initial administrator only when configured and no administrator exists. It never promotes a pre-existing user or resets an existing password. An unconfigured new database has no operator login until bootstrap runs. An administrative update cannot disable or demote the last active administrator. No self-registration endpoint exists.

Development generates a process-only signing key when omitted. Restarting with a different key invalidates earlier access tokens. Persist the signing key securely for multiple instances and share a protected ASP.NET Core Data Protection key ring for antiforgery. Signing-key replacement alone leaves database refresh sessions alive. Revoke affected sessions when responding to an incident.

## Development administrator login

The administrator password lives in ASP.NET Core Identity as a hash. Changing bootstrap configuration cannot update an existing administrator. For a working account use **Settings → Change password**. Enter at least 12 characters, including uppercase, lowercase, a digit, a symbol and five distinct characters. Successful password changes end all current sessions.

With the isolated Phase 16 demo running, the Windows account that created its protected credential can run the following from the solution root. Substitute the path of the original Windows-protected PSCredential XML file. Do not use an untrusted file. The helper opens a separate Chrome window and signs in through the normal Angular form. Add `-PasswordForm` to open Settings and fill only the current password. Enter the new password in Chrome and confirm it yourself. Once changed, sign in manually using the new password. The original credential file will be stale. Avoid repeatedly submitting it because lockout applies.

~~~powershell
.\OpsPilot.Web\scripts\Open-Development.ps1 -CredentialPath $pathToDemoCredential
~~~

### First administrator with .NET User Secrets

Use this setup only for a development database that has no administrators. The API project already has a UserSecretsId. Verify the selected database, stop the API and use PowerShell from the solution root. Do not set overriding Security__AdminEmail or Security__AdminPassword environment variables. Choose a unique development password with the complexity described above.

~~~powershell
$secret = Read-Host 'First development administrator password' -AsSecureString
$previousEncoding = $OutputEncoding
try {
    $OutputEncoding = [Text.UTF8Encoding]::new($false)
    @{
        'Security:AdminEmail' = 'admin@opspilot.local'
        'Security:AdminPassword' = [Net.NetworkCredential]::new('', $secret).Password
    } | ConvertTo-Json -Compress | dotnet user-secrets set --project OpsPilot.API
    if ($LASTEXITCODE -ne 0) { throw 'User Secrets setup failed.' }
} finally {
    $OutputEncoding = $previousEncoding
    $secret.Dispose()
}
dotnet run --project OpsPilot.API --launch-profile https
~~~

Verify sign-in, stop the API and remove both temporary settings. Restart the API normally. The Identity account remains in SQL Server. [Microsoft's User Secrets guide](https://learn.microsoft.com/en-us/aspnet/core/security/app-secrets?view=aspnetcore-10.0) explains that local development secrets are outside source control and stored unencrypted. Do not use production credentials or print the secrets list.

~~~powershell
dotnet user-secrets remove Security:AdminPassword --project OpsPilot.API
dotnet user-secrets remove Security:AdminEmail --project OpsPilot.API
~~~

## Client flow

1. Before login, GET /api/auth/csrf over HTTPS with credentials enabled and **without** an Authorization header. Retain the returned token in memory. The browser stores a Secure, Strict, HttpOnly antiforgery cookie.
2. POST /api/auth/login with email and password in JSON, the cookie, and the request token in X-CSRF-Token. The JSON response contains accessToken, tokenType, expiresAt and sessionId. The refresh token is delivered only via the Secure, HttpOnly, SameSite=Strict, host-only cookie with path /. Exclude cookie and authorization headers from telemetry.
3. Use the in-memory bearer token on operator calls. Keep tokens out of localStorage, sessionStorage and query strings. The configured browser origin is https://localhost:4200. Use credentials for CSRF, login and refresh requests and HTTPS for both origins.
4. On access expiry, coordinate **one refresh at a time across tabs**. POST /api/auth/refresh with the cookie and X-CSRF-Token, without bearer authorization. Obtain a new anonymous CSRF token after a page reload. The browser replaces the refresh cookie. Replay of a consumed token, including a duplicate request after a lost response, revokes that login family. Require login after rejection.
5. Logout and password change require a valid bearer. They clear the refresh cookie. A password change revokes every login for the account. Discard browser memory on logout. No endpoint authenticates a human using only a cookie.

## API surface and permissions

| Routes | Access and behavior |
| --- | --- |
| GET /api/auth/csrf, POST /api/auth/login, POST /api/auth/refresh | Anonymous entry points. Both POSTs require antiforgery validation. |
| GET /api/auth/me, GET /api/auth/sessions, DELETE /api/auth/sessions/{id} | Own profile, active sessions and single-family revocation. |
| POST /api/auth/logout, POST /api/auth/change-password | Current session logout or password change with currentPassword and newPassword. |
| GET /api/users, GET /api/users/{id}, GET /api/users/roles | Administrator. User profiles omit Identity internals. |
| POST /api/users, PUT /api/users/{id} | Administrator. Create with email, displayName, password, roles. Update with displayName, isActive, full roles array and optional unlock. Updates revoke existing sessions. |
| GET or POST /api/services/{serviceId}/keys | Administrator. Create using label and optional lifetimeDays from 1–365, default 90. List returns metadata only. |
| POST /api/services/{serviceId}/keys/{id}/rotate, DELETE /api/services/{serviceId}/keys/{id} | Administrator. Rotation takes a new label and optional lifetime. Deletion revokes the key. |
| POST /api/logs, POST /api/logs/batch | Send X-Api-Key for one active service. Administrative bearer ingestion is also allowed for manual imports. Do not combine credentials. |
| GET /api/security/audit | Administrator. Newest entries first. User, key and audit listings support pageNumber and pageSize, default 20, maximum 100. |

| Named policy | Permissions |
| --- | --- |
| ReadDashboard | Viewer, Engineer, IncidentManager and Administrator. Health, graph, blast radius, incident summaries, aggregate statistics and own account. Viewers receive reduced records without health URLs, free-text descriptions, assignment or resolution notes. |
| InvestigateIncident | Engineer, IncidentManager and Administrator. Operational detail, logs, error patterns, anomalies, timeline, alerts, correlation, RCA, incident investigation and resolution, own Copilot conversations and briefings. |
| ManageIncident | IncidentManager and Administrator. Assign and close subject to the state machine. Generate postmortems and handovers. |
| Administer | Administrator. Manage services, dependencies, user roles, keys and security records access. |
| IngestLogs | Dedicated service-key scheme scoped to the service or administrative bearer. Every entry must pass authorization before the batch reaches LogManager. |

Copilot additionally requires Development, direct loopback and the enabled flag. The creator owns each new conversation. Administrators can access unowned legacy conversations. Access to another operator's conversation returns 404. The default fallback policy requires an administrator for unmapped permissions, including development OpenAPI.

Expect 400 for invalid input or antiforgery failure, 401 for missing or invalid credentials, 403 for insufficient permission, 409 for business conflicts and 429 for credential throttling. Credential endpoints share a per-process limit of 30 login, refresh or password-change attempts per minute per peer address. Identity locks accounts for 15 minutes after five failed logins. Passwords require 12–256 characters, five distinct characters, uppercase, lowercase, a digit and a non-alphanumeric character.

## Design and interview questions

**Why use two different hashing strategies?** Identity manages password hashing and verification with its password hasher. Human passwords need slow, salted verification. Refresh tokens and service keys each contain 256 random bits. The database stores indexed SHA-256 digests of those opaque values. Copy a new service key directly to the monitored application's secret manager at issuance. Recover a lost key by replacing it. Key rotation uses a concurrency check and one SaveChanges transaction.

**Why check SQL Server for a signed JWT?** The signature authenticates the issuer. An indexed session lookup also checks expiry, revocation, account status, lockout and security stamp. This makes logout and permission changes effective on the next request at the cost of a database read and a dependency on database availability. Tokens contain only sub, sid, roles and issuer, audience and lifetime metadata. Validation pins HS256, uses zero clock skew and requires expiration. Synchronize host clocks. See [Microsoft JWT bearer validation](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/configure-jwt-bearer-authentication?view=aspnetcore-10.0).

**How do simultaneous refreshes behave?** A conditional SQL update claims a grant only if UsedAt is null. Claim and successor insertion share a transaction. The losing request sees a consumed grant and revokes the single family row. All descendants share the same absolute expiry, even after many rotations. Reuse detection needs the consumed hashes until family expiry. See [RFC 9700 on refresh rotation](https://www.rfc-editor.org/rfc/rfc9700.html#section-4.14.2).

**Why require CSRF protection?** Browsers attach cookies automatically. Antiforgery validation requires a matching request token in a header on login and refresh. A bearer-only action requires an explicit credential. CORS limits permitted browser origins. It cannot grant API permissions. See [ASP.NET Core antiforgery](https://learn.microsoft.com/en-us/aspnet/core/security/anti-request-forgery?view=aspnetcore-10.0).

**What is audited?** The middleware records security actions, denied controller requests and operational mutations, excluding successful log ingestion. It stores server-defined action names, authenticated IDs when available, resource IDs when available, UTC time, status and trace ID. It never captures request bodies, credential headers or query strings. A separate scope prevents persistence of failed application changes. Audit persistence is best effort and emits a sanitized error on failure. It is not transactionally guaranteed or tamper-proof.

**What remains before production rollout?** Plan audit and expired-session retention, monitoring of failed audit writes, external immutable audit storage, key rollover, protected shared Data Protection keys, proxy-aware rate limiting, recovery procedures and MFA. Load test the per-request database dependency. Existing historical data and raw logs may contain sensitive information. Limit their access and enforce redaction at ingestion sources. Browser integration, multi-node behavior and external identity federation have not been tested.
