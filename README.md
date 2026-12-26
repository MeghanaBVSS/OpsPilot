<div align="center">

<img src="OpsPilot.Web/public/logo.svg" width="76" height="76" alt="OpsPilot logo">

# OpsPilot

**Follow a service failure from the first missed health check to a verified recovery.**

![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet)
![Angular 21](https://img.shields.io/badge/Angular-21-DD0031?logo=angular)
![SQL Server 2022](https://img.shields.io/badge/SQL_Server-2022-40546A)
![Docker Compose](https://img.shields.io/badge/Docker-Compose-1769AA?logo=docker&logoColor=white)
[![OpsPilot CI](https://github.com/MeghanaBVSS/OpsPilot/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/MeghanaBVSS/OpsPilot/actions/workflows/ci.yml)

[Incident walkthrough](#one-outage-three-questions) · [Architecture](#architecture) · [Run locally](#run-locally) · [Tests](#testing-and-delivery) · [Technical guides](#technical-guides)

</div>

When checkout starts failing, an on-call engineer needs to know which service stopped responding, who depends on it and what changed around the failure. Repeated alerts can obscure that sequence. OpsPilot brings health probes, logs, service dependencies and operator decisions into one incident timeline and investigation workspace.

![OpsPilot overview showing the activity chart, service health and three recovered incidents](screenshots/76-final-overview.png)

*Local Docker demonstration with synthetic data. Only Payments had a configured health probe. The dashboard keeps the two unmeasured services in the Unknown category.*

## One outage, three questions

### 1. Is the failure persistent?

The [monitoring worker](OpsPilot.Infrastructure/Monitoring/HealthMonitoringWorker.cs) checks for due services every five seconds. Each service has its own probe interval, timeout and consecutive failure threshold. A single failed measurement stays in the history even when the service has not yet crossed that threshold.

```mermaid
flowchart LR
    A[Due active service] --> B[Run HTTP probe]
    B --> C[Record health check]
    C --> D{Result}
    D -->|Slow success| E[Degraded]
    D -->|Failure| F{Threshold reached?}
    F -->|No| E
    F -->|Yes| G[Down]
    G --> H[Open incident or update existing alert]
    D -->|Healthy| I[Operational]
    I --> J[Resolve active automatic incident if present]
```

In the [browser audit](TEST_RESULTS.md), four consecutive HTTP 503 responses with a threshold of two produced one incident and one alert with three occurrences. The first failure counted toward the threshold. The next three qualified for alerting. A successful probe resolved the incident, and an operator closed it.

### 2. Who could be affected?

![Dependency graph for Store, Checkout and Payments with direct and indirect impact paths](screenshots/17-graph.png)

**Store → Checkout → Payments** means Store depends on Checkout, which depends on Payments. The [graph implementation](OpsPilot.Domain/Rules/DependencyGraph.cs) builds forward and reverse adjacency lists from the same edges.

| Question | Algorithm | Result in this example |
|---|---|---|
| Who relies on Payments? | Reverse breadth-first search with a queue and visited set | Checkout is one hop away. Store is two hops away. |
| How does Store reach Payments? | BFS parent pointers reconstruct a shortest path | Store → Checkout → Payments |
| Can Payments depend on Store? | Iterative depth-first search follows Store's dependencies before insertion | Rejected because Store already reaches Payments |

The visited set prevents double counting when paths converge. DFS tracks the current path to distinguish a cycle from a shared dependency. Traversal takes **O(V + E)** time for V services and E relationships, plus the cost of returning paths. A potential impact never changes a service's measured health.

### 3. What evidence supports a cause?

![Error pattern chart and normalized checkout timeout message with variable order IDs removed](screenshots/44-patterns.png)

**Log correlation.** Services submit individual or batched events. Engineers can follow a trace or correlation ID, inspect raw entries and group messages whose identifiers vary. The screenshot shows 24 Error events sharing one normalized checkout timeout template.

**Statistical anomaly detection.** The [detector](OpsPilot.Application/Services/AnomalyDetector.cs) compares recent error volume with observed historical windows. It uses a one-event floor on standard deviation so a perfectly quiet baseline remains usable.

```text
spike score = max(0, (recent count − historical mean) / max(1, standard deviation))
```

Both minimum volume and score thresholds must be met. At least three historical windows and at least half of the baseline windows need telemetry. A measured zero and a missing window have different meanings.

**Root cause analysis.** The [ranking engine](OpsPilot.Application/Services/RootCause/RootCauseEngine.cs) combines timing (25%), dependency position (25%), severity (20%), anomaly evidence (15%), health (10%) and correlation (5%) by default. Operators can compare saved snapshots, inspect missing evidence and see counterevidence. A score expresses support for a hypothesis. The engine can return an inconclusive result. This analysis runs without an AI provider.

## Incident lifecycle

The [state machine](OpsPilot.Domain/Rules/IncidentStateMachine.cs) defines the operator transitions below. Assignment is independent of status. The API also checks the caller's permissions and the service's recovery state.

```mermaid
stateDiagram-v2
    [*] --> Open
    Open --> Acknowledged
    Acknowledged --> Investigating
    Investigating --> Identified
    Investigating --> Resolved
    Identified --> Monitoring
    Identified --> Investigating
    Identified --> Resolved
    Monitoring --> Investigating
    Monitoring --> Resolved
    Resolved --> Closed
    Closed --> [*]
```

The monitoring engine has a separate recovery path from active states. Pausing a probe provides no evidence of recovery. The API rejected a manual resolution attempt while the automatically detected failure was still unhealthy.

## Architecture

```mermaid
flowchart TB
    UI[Angular 21 dashboard] <-->|HTTPS and WSS| N[Nginx]
    N <-->|REST and SignalR| API[ASP.NET Core API]
    subgraph Backend["Clean Architecture · source dependencies"]
      API --> App[Application · use cases and interfaces]
      API -->|Registers implementations| Infra[Infrastructure · workers and EF Core]
      Infra --> App
      App --> Domain[Domain · entities and rules]
      Infra --> Domain
    end
    Infra --> SQL[(SQL Server 2022)]
    Infra -->|Health checks| Sim[Failure simulator]
    Job[One-shot EF migration job] --> SQL
```

**Live updates.** Changes captured after EF saves enter a bounded in-memory queue. SignalR batches events over `/api/hubs/operations`. Angular deduplicates notifications and refreshes affected data through authorized HTTP requests. A reconnect can recover current state. The queue does not guarantee replay of every event.

**Storage.** [OpsPilotDbContext](OpsPilot.Infrastructure/Persistence/OpsPilotDbContext.cs) integrates EF Core and ASP.NET Core Identity in one SQL Server database. The current service row supports fast dashboard reads while individual measurements preserve the history.

| Area | Main tables |
|---|---|
| Topology and telemetry | MonitoredServices, ServiceDependencies, HealthChecks, ApplicationLogs |
| Response | Incidents, IncidentTimelines, Alerts |
| Investigation | RootCauseAnalyses, CopilotConversations, CopilotTurns |
| Access and accountability | Identity tables, UserSessions, RefreshGrants, ServiceApiKeys, SecurityAuditEvents |

**Security.** Identity hashes passwords and enforces account lockout. Angular holds the access token in memory. The API validates JWT signature, issuer, audience, expiry and session state. Refresh uses secure HttpOnly cookies, CSRF validation and rotating hashed grants. Service-bound API keys authorize log ingestion separately. Probe destination restrictions limit server-side requests.

| Role | Scope |
|---|---|
| Viewer | Service health, dashboards and restricted incident summaries |
| Engineer | Operational logs, investigation, RCA and eligible incident transitions |
| IncidentManager | Engineer capabilities plus assignment, closure and permitted reports |
| Administrator | Service, dependency, key and account management plus security audit access |

The API enforces named policies even when someone bypasses the navigation menu. Environment restrictions also apply to administrators.

<details>
<summary><strong>Repository guide</strong></summary>

```text
OpsPilot.slnx
OpsPilot.API/              Controllers, security, middleware and SignalR
OpsPilot.Application/      DTOs, interfaces, scoring and analysis
OpsPilot.Domain/           Entities, graph rules and incident state machine
OpsPilot.Infrastructure/   EF Core, migrations, monitoring and providers
OpsPilot.Simulator/        Controllable HTTP health endpoint
OpsPilot.Tests/            xUnit tests and integration fixtures
OpsPilot.Web/              Angular, Nginx and Playwright scenarios
deploy/                    PowerShell setup and lifecycle scripts
.github/workflows/         Build, test and isolated container validation
compose.yaml               Local Docker stack
compose.smoke.yaml         Isolated browser test overrides
compose.ci.yaml            SQL-backed test container overrides
screenshots/               Selected synthetic demo captures
```

</details>

## Run locally

The documented Windows setup uses Docker Desktop with WSL 2, Linux x64 containers, Compose v2 or newer, PowerShell 5.1 or 7 and OpenSSL 3 on PATH or bundled with Git for Windows. Plan for roughly 6 GiB of available host RAM and 4–5 GiB for the Docker engine. Builds can need more. Review the [SQL Server development image and resource requirements](DEPLOYMENT.md) before starting.

**1. Generate local credentials and certificates.** Run these commands from the repository root. Repeated setup preserves existing material.

```powershell
docker version
docker compose version
.\deploy\setup.ps1
docker compose --env-file .local/deploy.env -p opspilot19 -f compose.yaml config --quiet
certutil -dump .local\web.crt
```

**2. Review certificate trust.** Only if you accept the generated loopback certificate, run the following command. It changes the current Windows user's trust store. Protect the matching key because this certificate can authenticate 127.0.0.1 on any port.

```powershell
.\deploy\setup.ps1 -Trust
```

**3. Start and inspect the stack.** The script builds the API, simulator and web images sequentially. Compose waits for healthy SQL Server and a successful migration job before starting the API. Nginx waits for API readiness.

```powershell
.\deploy\start.ps1
.\deploy\status.ps1
.\deploy\logs.ps1 -Service migrate
```

Open **[https://127.0.0.1:8443/login](https://127.0.0.1:8443/login)**. Find `OPS_ADMIN_EMAIL` and `OPS_ADMIN_PASSWORD` in `.local/deploy.env` using a trusted local editor. Change the initial password after signing in. The bootstrap process leaves an existing administrator intact. Keep the entire `.local` directory private.

**4. Observe the first probe.** A fresh database has no registered services. In **Services**, register a REST API with health URL `http://simulator:17001/health`. Docker resolves that address inside the probe network. Open the service detail to inspect check history and return to Overview for live updates.

```powershell
# Stop and retain volumes
.\deploy\stop.ps1

# Restart with existing images
.\deploy\start.ps1 -NoBuild
```

## Optional recruiter demo

Use the **isolated smoke project** for a guided outage with synthetic data. It uses the same port as the regular stack, so run one project at a time. Complete the certificate setup above first. Install Node.js 22.17+ in the 22.x series and run these commands from the repository root.

```powershell
# If the regular project is running, stop it first. Volumes are retained.
.\deploy\stop.ps1
npm ci --prefix OpsPilot.Web
.\deploy\start.ps1 -Smoke
.\deploy\smoke.ps1 -Demo
```

Use the login link above with the credentials in `.local/smoke.env`. The demo uses the existing smoke administrator and the authenticated API. It creates Demo Store → Demo Checkout → Demo Payments, induces a brief outage on the shared smoke simulator and restores healthy mode. Other **synthetic** probes pointing at that simulator can also record the outage. Keep business workloads out of this project.

1. Open **Dependencies** and select **Demo Payments** to find the two consumers.
2. Open **Incidents**, search for **Demo Payments**, then follow the recovered incident to **Root cause analysis**.
3. In **Log Explorer**, filter by Demo Payments to inspect the baseline and the burst of synthetic checkout timeouts. Rolling anomaly windows expire. Saved incident history remains available.

Re-running the demo reuses the existing demo services and incident when present. It does not reset the database. Stop the demo with `.\deploy\stop.ps1 -Smoke`. To return to previously built regular images, use `.\deploy\start.ps1 -NoBuild`.

## Testing and delivery

With .NET 10 SDK and Node.js 22.17+ in the 22.x series installed, run the same application checks defined in [CI](.github/workflows/ci.yml).

```powershell
dotnet restore OpsPilot.slnx
dotnet build OpsPilot.slnx -c Release --no-restore
dotnet test OpsPilot.Tests -c Release --no-build
Push-Location OpsPilot.Web
npm ci
npm run build
npm test
Pop-Location
```

GitHub Actions defines backend and Angular jobs followed by [isolated container validation](.github/workflows/containers.yml). The latter runs SQL-backed tests, reapplies migrations and runs Chrome smoke scenarios through Playwright. Manual dispatch can produce an image archive and checksum. Deployment remains manual. The badge tracks the latest workflow status on main.

The [portfolio regression run](TEST_RESULTS.md#portfolio-regression-run) passed all 155 SQL-enabled xUnit tests and 17 frontend tests. The tests cover successful manual resolution and two overlapping closure requests. The expanded Chrome Playwright suite passed against the isolated Docker stack. A separate [functional audit](FUNCTIONAL_AUDIT.md) exercised 71 of 76 controller operations, including negative cases. See [test results](TEST_RESULTS.md) for the distinction between requests, successful outcomes and blocked workflows. For isolated browser testing, follow the [smoke instructions](DEPLOYMENT.md). Both stacks use the same loopback port.

## Known limitations

- Docker defaults to the Mock Copilot provider with external requests disabled. The local-development gate blocks Copilot, generated postmortems and handovers in this deployment. Chaos Lab controls are also disabled.
- Dependency creation is available through the API. The Angular graph supports inspection only.
- The [audit follow-up](BUG_REPORT.md) tracks seven corrections and their regression coverage. A healthy probe and a successful manual resolution are separate test cases.
- This configuration targets a local demonstration. Production rollout would require managed secrets, trusted database certificates and a plan for durable event delivery.

## Technical guides

| For readers interested in | Start here |
|---|---|
| Following a user action through the system | [Project walkthrough](PROJECT_EXPLANATION.md) · [Angular architecture](FRONTEND_ARCHITECTURE.md) |
| Code boundaries and API contracts | [Architecture and endpoint ledger](ARCHITECTURE.md) · [Real-time design](REALTIME_ARCHITECTURE.md) |
| Trust boundaries and provider controls | [Security](SECURITY_ARCHITECTURE.md) · [AI design](AI_ARCHITECTURE.md) |
| Reproducing the deployment | [Deployment guide](DEPLOYMENT.md) · [Project history](PROJECT_STATUS.md) |
