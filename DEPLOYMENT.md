# OpsPilot container deployment guide

Phase 19 prepares a local, isolated Linux container installation and a GitHub Actions verification pipeline. No registry, external host or cloud account is configured. Existing native development instructions in [FRONTEND_ARCHITECTURE.md](FRONTEND_ARCHITECTURE.md) still apply to the original localhost ports.

## Before starting

Use Docker Desktop with WSL 2, Linux x64 containers, Docker Compose v2 or newer, Windows PowerShell 5.1 or PowerShell 7 and OpenSSL 3 on PATH or in Git for Windows. Smoke tests also use Node 22.17 or newer in the 22.x series, npm and installed Google Chrome. Run commands from the repository root.

**Do not start the stack with only 1.84 GB available.** Runtime memory ceilings total about 4 GiB plus Docker and WSL overhead. Build processes need additional memory. Allow several GiB of headroom, or run the checks on a GitHub-hosted runner. The startup script builds one image at a time. BuildKit may still run independent steps concurrently. The SQL image is licensed for development and testing. Starting it sets ACCEPT_EULA=Y. Review [Microsoft's SQL Server Linux container instructions](https://learn.microsoft.com/en-us/sql/linux/quickstart-install-connect-docker?view=sql-server-ver17) first.

## Local setup

These commands generate local configuration and validate Compose without starting services. They do not install certificate trust.

```powershell
# Run from the root of your OpsPilot checkout.
.\deploy\setup.ps1
docker compose --env-file .local/deploy.env -p opspilot19 -f compose.yaml config --quiet
```

Setup creates a private .local folder with deploy.env and smoke.env, separate SQL and bootstrap credentials for each project, a shared loopback certificate, and a separate encrypted Kestrel PFX. The .env.example file documents the expected names. Repeated setup preserves existing files. Back up .local securely as well as the database. Avoid printing rendered Compose configuration, inspecting container environments on screen or copying secrets into tickets.

On Windows, inspect the generated server certificate. Only if you accept it, run the trust step. This adds the self-signed, non-CA loopback server certificate to the current user's trust store. No system-wide root or external CA is required. Protect the private key. It can authenticate a server on 127.0.0.1 on any port. Remove the matching thumbprint through certmgr.msc when retiring this installation.

```powershell
certutil -dump .local\web.crt
.\deploy\setup.ps1 -Trust
```

Once sufficient memory is available, start the normal project.

```powershell
.\deploy\start.ps1
.\deploy\status.ps1
.\deploy\logs.ps1 -Service migrate
.\deploy\logs.ps1 -Service api -Follow
```

Ctrl+C stops log following. Open [the container login](https://127.0.0.1:8443/login). Use admin@opspilot.local and the generated OPS_ADMIN_PASSWORD value in .local/deploy.env. Read it locally with a trusted editor or password manager. Change it after first login. Identity hashes the password and creates the initial account only when there is no administrator. Editing the file later does not reset an existing account. Do not reuse development credentials.

The container database initially has no monitored services. Register a synthetic REST service with the exact health URL `http://simulator:17001/health`. Docker resolves this hostname inside the probe network. It is not a browser URL.

Stop and restart without rebuilding using the following commands. The shutdown script retains named volumes.

```powershell
.\deploy\stop.ps1
.\deploy\start.ps1 -NoBuild
```

For code or migration changes, stop the project, back up the dedicated database and run start.ps1 without -NoBuild. Avoid deleting volumes or regenerating credentials to resolve startup errors.

## Isolation and request flow

```text
Chrome  https://127.0.0.1:8443
    |
    v
Nginx + Angular    only published port, bound to IPv4 loopback
    |  HTTPS /api/* and WebSocket upgrade
    v
Kestrel api:8443  ------ private probes ------ simulator:17001
    |
    +------------------- private database ---- sql:1433
                                                  ^
                                                  |
                                       one-shot EF migration
```

| Service | Resource ceilings | Readiness |
| --- | --- | --- |
| sql | 3 GiB, 2 CPUs | sqlcmd SELECT 1 with an authenticated session |
| migrate | 640 MiB, 1 CPU | successful exit after migrations and runtime login verification |
| simulator | 192 MiB, 0.35 CPU | /simulation/status stays healthy during simulated failures |
| api | 768 MiB, 1 CPU | HTTPS /ready and an openable database connection |
| web | 128 MiB, 0.5 CPU | HTTPS /ready from Nginx |

The web build changes only the image copy of the API metadata to /api. Nginx serves Angular deep links and proxies API and SignalR traffic with HTTP/1.1 upgrade headers and a verified upstream certificate. The API uses actual HTTPS. It does not trust a client-supplied forwarded scheme. CORS and the hub accept the exact container browser origin. Use the IP address shown above. Opening the site as localhost will fail the host or certificate checks. Cookies are scoped by host, so keep unrelated applications off the same trusted IP while testing.

The API, simulator and SQL ports are unpublished. Backend, database and probe networks are internal. The credential rate limiter sees the gateway peer, so clients share its quota. Proxy access logging is off and proxied request error logs are suppressed to avoid retaining SignalR query tokens. Review application logs locally before sharing them. See [Nginx WebSocket proxying](https://nginx.org/en/docs/http/websocket.html) and [the OpsPilot live event model](REALTIME_ARCHITECTURE.md).

## State, upgrades and security

- The migration command is guarded by the explicit container flag. The SQL host and catalog are fixed to sql and OpsPilotContainer. Native connection strings, host SQL ports and developer databases are excluded. The normal volume is opspilot19_sql-data. Test data uses opspilot19-smoke_sql-data. Each project has its own Data Protection volume. Keep the project names stable.
- SQL readiness gates a short-lived API image running --migrate-container. EF applies missing migrations in order using its history table. The job creates the runtime login and database user if absent and grants db_datareader and db_datawriter. It checks that login before exiting. API startup waits for successful completion and checks for pending migrations before Identity bootstrap or monitoring. A successful migrate container should show Exited (0). Review [Compose startup ordering](https://docs.docker.com/compose/how-tos/startup-order/) and [EF migration deployment options](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/applying).
- The API receives no SA password. The migration job has elevated privileges. The application can read and write all application tables. Future production deployments should review migration SQL, scope permissions further, use separate managed secrets, backups, a tested restore procedure and production SQL licensing.
- SQL transport encryption is required. The isolated SQL container uses TrustServerCertificate because its generated certificate is not issued by a trusted CA. Replace this with a verified SQL server identity before production. API and browser TLS validation stay enabled. Kestrel and gateway keys are separate. Certificates expire after 365 days locally. Plan a coordinated replacement while preserving database credentials and data.
- Environment variables are visible to Docker administrators. The .local files contain sensitive plaintext values. Do not commit them. Protect the host disk, SQL volume and Data Protection keys. Production needs managed encryption at rest and secret rotation. Never run plain docker compose config in shared logs.
- The monitor accepts just the canonical simulator health endpoint for the active mode, constructs the actual request from a fixed target, disables proxies and refuses redirects. The original native localhost probe modes remain available. Arbitrary external monitoring targets remain blocked.
- The container runs with the Production host environment and Mock configured. External requests are disabled and the API has no public egress network. The existing Development-only direct-loopback Copilot and Chaos Lab controls remain unavailable through Nginx, including for administrators. The container smoke test expects 404 responses and drives the simulator through Docker. For interactive Copilot, reports or Chaos Lab, use the native development workflow. External AI requires the separate opt-in settings in [AI_ARCHITECTURE.md](AI_ARCHITECTURE.md).
- This is a single-host preparation. The in-process SignalR queue has no shared backplane. Pin and audit image digests, NuGet dependencies and workflow actions before any production rollout. No public ingress, registry push or external deployment is automated.

## Synthetic smoke test

The smoke project uses the same loopback port as the normal project. Stop the normal stack first. Install frontend dependencies once and run the following when memory allows.

```powershell
.\deploy\stop.ps1
npm.cmd ci --prefix OpsPilot.Web
.\deploy\start.ps1 -Smoke
.\deploy\status.ps1 -Smoke
try {
    .\deploy\smoke.ps1
} finally {
    .\deploy\stop.ps1 -Smoke
}
```

Smoke runs only against the smoke project. It checks the project containers and authenticated synthetic workspace marker before creating services. Chrome uses real TLS, the Angular build and the same-origin proxy. It exercises Identity cookies, SignalR connection and incident arrival, failure and recovery, log correlation, dependency graph, RCA, dashboard and viewer restrictions. Local-only routes are checked for denial. The simulator is restored in cleanup. Synthetic records persist only in the smoke volume. Screenshots in OpsPilot.Web/artifacts are local and ignored. The original npm run smoke continues to use the native demo with its existing opt-in.

## GitHub Actions

The primary workflow runs backend and Angular jobs. The reusable container job builds all application images and a SQL test runner, starts isolated SQL, applies migrations and runs the SQL-enabled xUnit suite. It then starts the stack to exercise migration replay and runs the browser checks. The Linux runner generates disposable certificates and trusts the test issuer only in its browser profile. No repository secrets are required. The runner is discarded after the job.

After you approve and publish the repository yourself, use **Actions → OpsPilot CI → Run workflow**. Select package only when an image archive is wanted. That optional manual step saves the three tested application images and a SHA-256 checksum as a workflow artifact for three days. Artifact access follows repository permissions. No SQL volume, .local file or test screenshot is packaged. No registry credentials or cloud deployment steps are present.

To stage a downloaded, verified archive, check the checksum before loading. The SQL image is acquired separately by Compose. Setup and certificate trust are still required on the target host.

```powershell
if ((Get-FileHash .\opspilot-images.tar.gz -Algorithm SHA256).Hash -ne ((Get-Content .\SHA256SUMS -First 1) -split '\s+')[0]) { throw 'Checksum mismatch' }
docker load -i .\opspilot-images.tar.gz
foreach ($service in 'api','simulator','web') {
    docker tag "opspilot19-smoke-$($service):local" "opspilot19-$($service):local"
}
.\deploy\start.ps1 -NoBuild
```

## Troubleshooting

| Symptom | First checks |
| --- | --- |
| Windows blocks script execution | Check Get-ExecutionPolicy -List. Use a permitted, reviewed local script under your organization's policy. |
| Certificate warning | Check exact IP, date, SAN and Current User trust. Restart Chrome. Do not ignore browser errors. |
| Permission denied on .local | Run setup as the Windows user who owns the checkout. Verify Docker Desktop file sharing and ACLs. |
| SQL unhealthy | Inspect logs.ps1 -Service sql, WSL allocation, disk space, architecture and original credentials. Preserve the volume. |
| Migration exits nonzero | Inspect logs.ps1 -Service migrate. Verify the original passwords and migration history. Stop and investigate before retrying. |
| API unhealthy or Nginx 502 | Inspect status.ps1 and API logs. Check the API PFX password, certificate mounts, DNS and readiness. |
| Login or SignalR fails | Use the exact container origin. Check cookies, the hub negotiate status and WebSocket upgrade. Never paste token-bearing URLs. |
| Port 8443 occupied | Stop the other project with the matching -Smoke flag. Do not kill unrelated listeners. |
| Missing image with -NoBuild | Build through start.ps1 or load and tag the tested archive first. |

## Laptop preflight on 2026-12-26

Setup generated the real workspace files without installing trust. Keep .local intact. All three Compose configurations passed validation with generated credentials. Docker Desktop was running, with 1.92 GiB reported by the Linux engine and less than 1 GiB of physical RAM available in Windows. The 4 GB WSL configuration did not match the running engine. Free disk space was 177.8 GiB. This was the initial reading. The approved 4,096 MiB Docker setting subsequently yielded 3.88 GiB usable and the stack ran successfully.

Check available physical memory and the active engine before rebuilding. Save and close unused applications first. Aim for roughly 6 GiB available on Windows and 4–5 GiB total in Docker for this local run. Those are planning targets for the stack. [Microsoft specifies at least 2 GB of RAM for SQL Server alone](https://learn.microsoft.com/en-us/sql/linux/install-upgrade/quickstart-install-docker?view=sql-server-ver17). A Compose limit cannot increase engine capacity. Check [Docker Desktop resource settings](https://docs.docker.com/desktop/settings-and-maintenance/settings/) for the active backend before changing settings.

```powershell
[math]::Round((Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory / 1MB, 2)
[math]::Round([double](docker info --format '{{.MemTotal}}') / 1GB, 2)
```

Both values are in GiB. The first is free Windows memory and the second is the engine total.

## Verified local deployment on 2026-12-26

All three application images and the SDK test image built sequentially. Docker Desktop 29.10.2 (engine) and Compose 5.8.1 ran the isolated project followed by the normal project. The SQL-enabled suite passed 151 of 151 tests. Nginx configuration validation, repeat migrations, isolated browser smoke, authenticated WSS and controlled database restarts succeeded. The current user's approved server certificate expires on 2027-12-26. Chrome verified https://127.0.0.1:8443/login and /overview, cookies, refresh and logout using the regular administrator. The regular database starts with no monitored services. See [PROJECT_STATUS.md](PROJECT_STATUS.md) for counts and remaining CI checks.

For this installation, use `.\deploy\start.ps1 -NoBuild` to reuse the built images and original credentials. Stop with `.\deploy\stop.ps1`. Use `.\deploy\status.ps1` to check readiness. No setup rerun or trust installation is needed while the current files and certificate remain valid.

If container creation stalls, check Docker Desktop for a file-sharing prompt for the mounted TLS files. Avoid granting broad drive access. If SQL reports a pre-login timeout, wait for health and inspect logs. During smoke validation the engine failed to acknowledge a SQL container restart. After confirming only smoke workloads were running, restarting Docker Desktop restored responsiveness and all migration records were verified before retrying. A Docker Desktop restart affects every container. Avoid it when unrelated workloads are running.
