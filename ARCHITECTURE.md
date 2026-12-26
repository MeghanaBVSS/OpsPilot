# OpsPilot | Architecture and interface reference

Source walkthrough for the [26 December functional audit](FUNCTIONAL_AUDIT.md). A class name describes implementation. Only the response ledger and [test observations](TEST_RESULTS.md) describe execution.

## Runtime boundary

```mermaid
flowchart LR
  B[Angular 21 in Chrome] -->|HTTPS 8443| W[Nginx]
  W -->|API HTTPS and WSS| A[ASP.NET Core 10]
  A -->|EF Core| D[(SQL Server)]
  M[Migration job] --> D
  A -->|HTTP health probe| S[Simulator]
  A --> Q[In-memory operations queue]
  Q --> H[SignalR OperationsHub]
  H --> W
```

The browser loads the Angular bundle and deep links from the web container. Nginx directs API requests to api:8443 and forwards WebSocket upgrades. A container resolves the simulator by its Compose service name. Its own loopback would address itself. SQL persists across container lifetimes via a volume. The migration job is a startup dependency, outside the request path. This audit used the already provisioned schema. See [deployment](DEPLOYMENT.md) for setup.

## Source map

| Location | Responsibility and reason |
|---|---|
| OpsPilot.Web/src/app | routes.ts defines lazy views, menu scopes and fallback. layout/shell.ts hosts navigation and notices. core/api.ts provides Api, Workspace and query loading. core/auth.ts maintains identity. core/live.ts receives change events. |
| shared under src/app | base.ts shares requests and feedback. ui.ts supplies dialogs, state and paging. operations.ts renders pickers, impact, checks, incidents and log entries. One shared rendering bug can affect several screens. |
| OpsPilot.API | Program.cs composes dependencies and HTTP pipeline. Controllers bind request DTOs, apply security and translate results. Security holds tokens, bootstrap and service-key authentication. Realtime contains hub, queue and sender. |
| OpsPilot.Application | Interfaces define operations without choosing SQL. DTOs shape public data. Services include MonitoredServiceManager, DependencyAnalysis, AnomalyDetector, CorrelationScorer, RootCauseEngine and Copilot question rules. |
| OpsPilot.Domain | Entities describe stored business facts. Rules/IncidentStateMachine.cs and Rules/DependencyGraph.cs implement policy and traversal independently of HTTP and SQL. |
| OpsPilot.Infrastructure | Implements repository, SQL, accounts, analytics, provider and worker interfaces. Persistence/OpsPilotDbContext.cs extends IdentityDbContext<OperatorUser>. IncidentProcessor and IncidentManager coordinate writes and policy checks here. |
| OpsPilot.Simulator | Separate HTTP process that can deliberately delay or fail its health endpoint. Production control from Angular is restricted. |
| OpsPilot.Tests | Automated test project independent of this live Playwright audit. No full regression suite was executed here. |

Clean Architecture separates dependencies in source from the order of runtime calls. For example ServicesController receives IMonitoredServiceManager. MonitoredServiceManager relies on an abstraction implemented by MonitoredServiceRepository. Dependency injection supplies the concrete implementation at startup. A browser receives a DTO, never a tracked EF entity. Some orchestration lives in Infrastructure because it uses transactions and EF queries directly.

## Request and trust boundaries

1. Routing selects an endpoint. SecurityAuditMiddleware surrounds the request and ExceptionHandlingMiddleware translates failures. HTTPS, origin, CORS, rate limits and WebSocket checks run before protected handlers where applicable.
2. The browser sends its short-lived bearer token from memory. Identity manages password hashes. Sessions and RefreshGrant records support rotation and revocation. Refresh relies on a protected cookie and a CSRF header. The Angular client coordinates refresh work across requests and, where available, browser locks. Login and refresh still have endpoint checks even though they allow anonymous entry.
3. ApiSecurity defines named policies. **Read** includes all four operator roles. **Operate** includes Engineer, IncidentManager and Administrator. **Manage** includes IncidentManager and Administrator. **Admin** restricts administration to Administrator. **Ingest** uses LogWriter with a scoped machine key or administrator. An X-Api-Key is not a general user session.
4. Additional rules matter. Closing needs management authority even where the status endpoint says Operate. Viewer responses are summarized. A machine key must match the log service. LocalCopilotFilter also checks deployment and request locality. Access rights do not override these conditions.
5. A controller calls an application operation and projects the result. The audit middleware records selected actions, not a complete traffic archive. Use [security design](SECURITY_ARCHITECTURE.md) for details. No credential or bearer values are required to interpret this report.

## SQL catalog and relationships

The following 22 names were checked against the running SQL catalog. The middle column identifies the corresponding EF concept. Cardinalities describe how the records are used, without assuming cascade behavior.

| SQL table | Entity or EF concept | Role |
|---|---|---|
| MonitoredServices | MonitoredService | Service configuration, enabled state and current observed health |
| ServiceDependencies | ServiceDependency | Directed pair of service IDs. Source consumes target |
| HealthChecks | HealthCheck | Time series of individual results for one service |
| Incidents | Incident | One outage record with lifecycle, team, detection and recovery times |
| IncidentTimelines | IncidentTimeline | Ordered changes for an incident |
| Alerts | Alert | Aggregated notification state and occurrence count attached to incident |
| ApplicationLogs | ApplicationLog | Service events with level, message, pattern and correlation fields |
| RootCauseAnalyses | RootCauseAnalysis | Saved incident analysis snapshots, evidence and version |
| CopilotConversations | CopilotConversation | Conversation ownership and incident context |
| CopilotTurns | CopilotTurn | Individual interaction within a conversation |
| AspNetUsers | OperatorUser | Identity login, hashed password, status and display profile |
| AspNetRoles | IdentityRole | Named permission groups |
| AspNetUserRoles | IdentityUserRole | User-to-role membership |
| AspNetUserClaims | IdentityUserClaim | User-specific claims |
| AspNetRoleClaims | IdentityRoleClaim | Role-level claim storage |
| AspNetUserLogins | IdentityUserLogin | Framework support for linked identities |
| AspNetUserTokens | IdentityUserToken | Framework token storage distinct from app refresh grants |
| UserSessions | UserSession | Revocable login sessions |
| RefreshGrants | RefreshGrant | Hashed refresh credentials and rotation history |
| ServiceApiKeys | ServiceApiKey | Service-bound key hashes and revocation metadata |
| SecurityAuditEvents | SecurityAuditEvent | Selected actor, action and outcome records |
| __EFMigrationsHistory | EF tooling | Applied migration identifiers |

There are no separate SQL tables in this catalog for dashboards, graph paths, normalized pattern groups or live notifications. Workspace and analytics read existing records. Pattern identity can be stored with logs while group counts change with the query window. An RCA snapshot is persisted so an operator can revisit an earlier ranking.

## Live update path

Changes captured through the asynchronous EF save path produce compact events. Explicit surrounding transactions require care because saving changes may precede actual commit. OperationsQueue bounds pending work at 4,096 and drops oldest items under pressure. OperationsFeed batches up to 512 over roughly 300 ms and checks subscribers. The hub at `/api/hubs/operations` sends the Operations batch. The Angular Live service deduplicates recent IDs, groups invalidations and triggers fresh authorized reads. Reconnect can recover current state. There is no guarantee of durable replay of every intermediate notification.

The browser observed HealthCheckCompleted, ServiceHealthChanged, IncidentCreated, AlertCreated, AlertOccurrenceUpdated, ErrorActivity, AnomalyDetected, RootCauseCompleted, IncidentStatusChanged, IncidentResolved and ServiceChanged. A separate assignment push was not confirmed. The selected team was already the owner. SimulatorModeChanged was not confirmed. See [realtime design](REALTIME_ARCHITECTURE.md).

## Controller ledger

Generated from attributes in OpsPilot.API/Controllers and matched by HTTP verb and route to requests during this audit. Append Controller to the first column for the class. Parameters stand for concrete IDs or modes. The policy column shows the declared base requirement. Additional checks are described above. UI denotes browser traffic and API denotes direct requests. A comma separates distinct HTTP statuses across attempts. A 404 may be a missing resource, absent analysis or deployment gate. For the pattern detail route, a real pattern hash was retrieved separately from top and trends. This inventory excludes non-controller readiness, hub and static file paths.

| Controller | Method and route | Policy | Observed HTTP |
|---|---|---|---|
| Anomalies | `GET /api/anomalies` | Operate | UI 200,400 / API 400 |
| Anomalies | `GET /api/anomalies/{serviceId}` | Operate | UI 200 / API 200 |
| Auth | `GET /api/auth/csrf` | Anonymous | UI 200 |
| Auth | `POST /api/auth/login` | Anonymous | UI 200,401 |
| Auth | `POST /api/auth/refresh` | Anonymous | UI 200,401 / API 400 |
| Auth | `GET /api/auth/me` | Read | UI 200 / API 401 |
| Auth | `GET /api/auth/sessions` | Read | API 200 |
| Auth | `DELETE /api/auth/sessions/{id}` | Read | API 204 |
| Auth | `POST /api/auth/logout` | Read | UI 204,401 |
| Auth | `POST /api/auth/change-password` | Read | UI 204 |
| Copilot | `GET /api/copilot/conversations` | Operate | UI 404 |
| Copilot | `POST /api/copilot/conversations` | Operate | UI 404 |
| Copilot | `GET /api/copilot/conversations/{id}` | Operate | Untested |
| Copilot | `POST /api/copilot/conversations/{id}/messages` | Operate | Untested |
| Copilot | `GET /api/copilot/conversations/{id}/messages` | Operate | Untested |
| Copilot | `POST /api/incidents/{incidentId}/copilot/summary` | Operate | UI 404 |
| Copilot | `POST /api/incidents/{incidentId}/copilot/explain-root-cause` | Operate | UI 404 |
| Copilot | `POST /api/incidents/{incidentId}/copilot/troubleshooting` | Operate | UI 404 |
| Copilot | `POST /api/incidents/{incidentId}/copilot/postmortem` | Manage | UI 404 |
| Copilot | `POST /api/copilot/handover` | Manage | UI 404 |
| Dependencies | `POST /api/dependencies` | Admin | API 201,400,403,409 |
| Dependencies | `GET /api/dependencies` | Operate | API 200 |
| Dependencies | `GET /api/dependencies/{id}` | Operate | API 200 |
| Dependencies | `DELETE /api/dependencies/{id}` | Admin | Untested |
| Dependencies | `GET /api/dependencies/graph` | Read | UI 200 |
| Dependencies | `GET /api/dependencies/services/{serviceId}/chains` | Read | API 200 |
| Dependencies | `GET /api/dependencies/services/{serviceId}/blast-radius` | Read | UI 200 / API 200 |
| ErrorPatterns | `GET /api/error-patterns` | Operate | UI 200 / API 200 |
| ErrorPatterns | `GET /api/error-patterns/top` | Operate | API 200 |
| ErrorPatterns | `GET /api/error-patterns/trends` | Operate | API 200 |
| ErrorPatterns | `GET /api/error-patterns/{patternId}` | Operate | API 200 |
| IncidentEvidence | `GET /api/incidents/{id}/logs` | Operate | API 200 |
| IncidentEvidence | `GET /api/incidents/{id}/error-patterns` | Operate | API 200 |
| IncidentEvidence | `GET /api/incidents/{id}/correlation` | Operate | UI 200 / API 200 |
| Incidents | `GET /api/incidents` | Read | UI 200 / API 200,401 |
| Incidents | `GET /api/incidents/{id}` | Read | UI 200,404 / API 200,404 |
| Incidents | `GET /api/incidents/{id}/timeline` | Operate | UI 200 / API 200,403 |
| Incidents | `GET /api/incidents/{id}/alerts` | Operate | UI 200 / API 200 |
| Incidents | `GET /api/incidents/statistics` | Read | UI 200 / API 200 |
| Incidents | `PATCH /api/incidents/{id}/acknowledge` | Operate | UI 200 |
| Incidents | `PATCH /api/incidents/{id}/assign` | Manage | UI 200,409 / API 403 |
| Incidents | `PATCH /api/incidents/{id}/status` | Operate | UI 200 / API 403,409 |
| Incidents | `PATCH /api/incidents/{id}/resolve` | Operate | UI 409 |
| Incidents | `GET /api/incidents/{id}/transitions` | Operate | UI 200 |
| Logs | `POST /api/logs` | Ingest | API 201,400,401,403 |
| Logs | `POST /api/logs/batch` | Ingest | API 201,400 |
| Logs | `GET /api/logs` | Operate | UI 200,400 / API 200,401,403 |
| Logs | `GET /api/logs/{id}/template` | Operate | UI 200 |
| Logs | `GET /api/logs/{id}` | Operate | UI 200 / API 200 |
| Logs | `GET /api/logs/correlation/{correlationId}` | Operate | API 200 |
| Logs | `GET /api/logs/statistics` | Read | API 200 |
| RootCause | `POST /api/incidents/{incidentId}/root-cause/analyze` | Operate | UI 200,201 |
| RootCause | `GET /api/incidents/{incidentId}/root-cause/latest` | Operate | UI 200,404 / API 200 |
| RootCause | `GET /api/incidents/{incidentId}/root-cause/history` | Operate | UI 200 / API 200 |
| RootCause | `GET /api/root-cause/{analysisId}` | Operate | UI 200 / API 200 |
| SecurityAudit | `GET /api/security/audit` | Admin | UI 200 / API 403 |
| ServiceKeys | `GET /api/services/{serviceId}/keys` | Admin | UI 200 / API 200 |
| ServiceKeys | `POST /api/services/{serviceId}/keys` | Admin | UI 201 |
| ServiceKeys | `POST /api/services/{serviceId}/keys/{id}/rotate` | Admin | UI 201 |
| ServiceKeys | `DELETE /api/services/{serviceId}/keys/{id}` | Admin | UI 204 |
| Services | `GET /api/services` | Read | UI 200 / API 200,401 |
| Services | `GET /api/services/{id}` | Read | UI 200,404 / API 200,401,404 |
| Services | `POST /api/services` | Admin | UI 201 / API 201,400,403 |
| Services | `PUT /api/services/{id}` | Admin | UI 200 |
| Services | `PATCH /api/services/{id}/toggle` | Admin | UI 200 / API 200 |
| Services | `DELETE /api/services/{id}` | Admin | Untested |
| Simulation | `GET /api/simulation` | Admin | API 404 |
| Simulation | `POST /api/simulation/{mode}` | Admin | API 404 |
| Users | `GET /api/users/roles` | Admin | UI 200 |
| Users | `GET /api/users` | Admin | UI 200 / API 401,403 |
| Users | `GET /api/users/{id}` | Admin | API 200 |
| Users | `POST /api/users` | Admin | UI 201,400 / API 201 |
| Users | `PUT /api/users/{id}` | Admin | UI 200 |
| Workspace | `GET /api/workspace` | Read | UI 200 |
| Workspace | `GET /api/workspace/checks` | Read | UI 200 / API 200 |
| Workspace | `GET /api/workspace/activity` | Read | UI 200 / API 200 |

For a walkthrough of the business rules behind these calls see [Project explanation](PROJECT_EXPLANATION.md).
