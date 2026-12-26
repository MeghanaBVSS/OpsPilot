# OpsPilot Web · Phase 16

## Run locally

Use .NET 10, a migrated SQL Server development database, Node 22.17.1 and a recent Chrome. The original API configuration points to your existing database. For isolated demonstrations set ConnectionStrings__DefaultConnection to a dedicated development database **before** applying migrations or starting the API. The monitoring worker writes health records and incidents to that database. Use the [security guide](SECURITY_ARCHITECTURE.md) for administrator setup. Keep secrets outside this folder.

From the solution root in PowerShell, install the dependencies once.

~~~powershell
dotnet build OpsPilot.slnx -c Release -m:1
dotnet ef database update --project OpsPilot.Infrastructure --startup-project OpsPilot.API --configuration Release --no-build
Set-Location OpsPilot.Web
npx.cmd --yes npm@11 ci
~~~

Use three separate terminals from the solution root. For the isolated simulator run

~~~powershell
dotnet run --project OpsPilot.Simulator -c Release --no-build --no-launch-profile --urls http://localhost:17001
~~~

For the backend, keep the same isolated connection and bootstrap environment. Use a local trusted developer certificate. No certificate trust or system settings are changed by this project.

~~~powershell
$env:Demo__SimulatorEnabled='true'
$env:Copilot__Provider='Mock'
$env:Copilot__AllowExternalRequests='false'
dotnet run --project OpsPilot.API -c Release --no-build --launch-profile https
~~~

For the frontend run

~~~powershell
Set-Location OpsPilot.Web
npm.cmd start
~~~

Open https://localhost:4200/login and sign in. Use npm start so Angular loads the same trusted localhost certificate as Kestrel. Running ng serve --ssl alone can generate an unrelated untrusted certificate. The launcher checks trust first, exports temporary PEM files outside the project in a private directory and removes them on normal exit. If the check fails, run dotnet dev-certs https --trust as the Windows user running Chrome, approve the local development certificate, then restart both processes. Use localhost consistently for both host-only cookies. If Chrome requests access to local services, grant it only for your own local test site. Register a Development service with http://localhost:17001/health, a five-second interval and a threshold of one for the demo. Select the healthy mode before and after demonstrations. A mode change affects all services pointing to this instance. Wait for the Connected indicator and allow a monitoring cycle for the live update. The simulator is a development tool and must stay on loopback.

Without the Development demo switch, the original probe allowlist uses port 7001. The new proxy enforces Development, explicit opt-in, a local peer, administrator policy, a fixed origin and four allowed actions. Redirects and proxies are disabled. The browser cannot supply target URLs. The app uses the existing HTTPS CORS origin and direct requests to preserve local-only Copilot checks. Change the opspilot-api meta element in src/index.html at deployment to set the API base. Never put a credential in the client.

## Code tour

- **Components** combine a template and a TypeScript class. A page owns a workflow. Shared controls receive inputs and emit events, e.g. Pager reports the selected page to the feature. SCSS controls colors, density, radius, focus outlines, responsive columns and elevation. Inter is bundled locally. Material tooltips and CDK dialogs supply accessible interaction primitives.
- **Dependency injection** asks Angular for a service using inject(). The application shares Session. The signed-in shell creates Workspace, so navigation reuses its service directory and logout destroys that cache.
- **Signals** hold current values. A computed signal derives a result such as service counts and recalculates when its inputs change. **RxJS** handles events over time. The query helper bridges signals to switchMap, cancels obsolete reads, then exposes loading, error and value state. Independent reads can use forkJoin. The [SignalR feed](REALTIME_ARCHITECTURE.md) batches changes and triggers background reads on the affected screens.
- **Routing** maps URLs to feature pages. Lazy import functions fetch each feature as needed. Guards attempt session restoration and check named permission groups before activating a route. The server always makes the final authorization decision.
- **HTTP interceptors** attach in-memory bearer credentials only to the configured API. A 401 triggers one shared refresh and at most one retry. Login and refresh use a separate HttpBackend client, anonymous antiforgery tokens, credentials and HttpOnly cookies. Browser Web Locks serialize cookie rotation between tabs when supported. A 403 leaves the current session intact. Only the theme preference is persisted in localStorage.
- **Forms** use a reactive FormBuilder login with validation in TypeScript. Simple filters and editor forms use Angular form controls and ngModel. Server validation and allowed incident transitions determine which updates succeed.
- **Charts and graphs** use ECharts and Cytoscape with resize observers and disposal on destruction. A → B means A depends on B. Reverse traversal identifies possible impact. Observed health is independent. The dashboard time selector applies to activity and severity. Counts, MTTR and deduplication use the existing lifetime statistics. Time buckets include the partially elapsed current interval and align the first interval down. Missing response times stay null.
- **Content boundaries** render logs through text interpolation. Generated Markdown passes through Angular's HTML sanitizer. No provider key enters the browser. Normalized messages can still contain private text, so the pattern view requests them only on demand using the operational log policy.

## Backend additions

GET /api/workspace supplies environment, demo availability and configured provider. GET /api/workspace/checks returns latest readings or 120 recent readings for serviceId. GET /api/workspace/activity aggregates by time, hours and optional serviceId. GET /api/copilot/conversations filters by authenticated owner and incidentId. GET /api/logs/{id}/template normalizes one authorized message. GET /api/simulation reads mode and POST /api/simulation/{mode} changes it. The original database mappings remain unchanged.

## Verification

~~~powershell
dotnet test OpsPilot.Tests -c Release --no-build -m:1
Set-Location OpsPilot.Web
npm.cmd run build
npm.cmd test
~~~

The Playwright smoke harness targets only a separate synthetic backend. Run the simulator as above. Use a fresh dedicated SQL database with migrations applied and a synthetic bootstrap identity supplied through Security__AdminEmail and Security__AdminPassword in both test terminals. Launch the API in Development with the demo and mock options above using this command instead of the launch profile.

~~~powershell
$env:ASPNETCORE_ENVIRONMENT='Development'
dotnet run --project OpsPilot.API -c Release --no-build --no-launch-profile --urls https://localhost:17164
~~~

Start Angular as above. In OpsPilot.Web run

~~~powershell
$env:OPSPILOT_SYNTHETIC='yes'
npm.cmd run smoke
~~~

The test uses installed Chrome with certificate validation enabled. Node uses the system trust store for its own HTTPS requests. For an authentication-only check against the standard API port, supply the development account through Security__AdminEmail and Security__AdminPassword and run node e2e/https.mjs in OpsPilot.Web. This verifies dashboard access, secure cookie attributes, refresh and logout. It changes the API URL in the served document for this run. Synthetic records persist for review. It attempts to restore healthy mode on failure. Screenshots are under ignored artifacts. Never point this workflow at an operational database.

## Interview practice

**Why use both signals and RxJS?** Signals give templates synchronous state. RxJS manages cancellation, composition and asynchronous errors.

**Why keep route guards if controllers authorize each operation?** Guards prevent confusing navigation. Anyone can call HTTP directly, so controllers must enforce every policy.

**Why share refresh work?** Simultaneous 401s could rotate the same token twice and trigger reuse detection. A shared promise keeps concurrent requests in one tab on one exchange.

**How do you avoid a misleading dashboard?** Aggregate all relevant events on the server, label time windows, distinguish missing samples from zero and separate actual failures from predicted effects.

**Why request incident transitions?** The backend owns workflow rules and can reject obsolete updates. Maintaining a second state machine in the browser would invite inconsistency.
