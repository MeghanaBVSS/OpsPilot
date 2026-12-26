# OpsPilot | Browser and integration test results

## Portfolio regression run

26 December 2026. These checks cover the local changes in the [correction matrix](BUG_REPORT.md#portfolio-follow-up). The earlier browser audit below remains a historical baseline.

- **Hosted CI** — [run 51937331683](https://github.com/MeghanaBVSS/OpsPilot/actions/runs/51937331683) passed backend, Angular and container integration for b9a411e. GitHub annotated the older Node 20 actions. Updated checkout, setup-node and upload-artifact to v7 and setup-dotnet to v6 locally. All four manifests specify Node 24. The [CI history](https://github.com/MeghanaBVSS/OpsPilot/actions/workflows/ci.yml) records results for subsequent revisions.
- **Backend** — local Release build succeeded. Initial host xUnit run passed 147 with six SQL-dependent skips. Sequential isolated Docker builds completed. Migration and runtime login verification passed. The initial 153 tests passed. The release run passed all **155 tests** in the SQL Server container with zero skips after adding the two cases below.
- **Manual resolution** ? an isolated SQL Server API test resolved an Investigating manual incident and verified the persisted notes, resolution time, resolved alert and operator timeline event.
- **Concurrent closure** ? a save interceptor paused the first request after validation. Another request closed the same resolved incident. The winning request returned HTTP 200. The stale request returned HTTP 409. A fresh read confirmed Closed, a closure timestamp and a single winning timeline entry. The transaction rolled back after verification. The existing status column acts as an EF concurrency token. No schema migration was added.
- **Frontend** — Angular production build passed. Vitest passed 17 tests across three files, including positive and negative log date queries and invalid anomaly windows.
- **README** — all three diagrams rendered to SVG with Mermaid 11.17.2 in offline Chrome. All three selected PNGs decoded. Six public badge and workflow URLs returned HTTP 200. Local file and anchor checks used Git-eligible paths.
- **Demo** — two consecutive runs of `deploy/smoke.ps1 -Demo` against the isolated project verified Checkout at depth one, Store at depth two, 33 correlated sample rows and one RCA snapshot each time. The smoke database persists across runs.
- **Validation history** — an initial browser run caught a reversed guard that suppressed valid log queries. Corrected the branch and added direct query tests for initial load, invalid ranges and recovery. Browser navigation can cancel in-flight reads and the latest RCA endpoint can return 404 before the first snapshot.
- **Chrome Playwright** — the final container run passed after rebuilding the corrected web image. The browser signed in over HTTPS, checked secure cookies, connected to SignalR, verified restricted Copilot links and deep links, induced an outage and found it by its displayed ID. It acknowledged and investigated the incident, verified the recovery guard, read an ingested log, explored the dependency graph and ran RCA. The health check resolved the incident, then the operator closed it. Assign was absent in both inactive states. The form, missing telemetry, restricted ownership and Viewer route checks passed. This run used a persistent smoke volume and retained its synthetic records.
- **Security review** — the scan covered tracked and eligible untracked files, secret patterns, high-entropy candidates, configuration, test fixtures and exact comparisons against the ten generated deployment and smoke credential fields. The local integrated-security SQL configuration, fake redaction examples and variable references were reviewed. No matching live secret was identified. Only the three previously reviewed synthetic PNGs are tracked. Screenshots from browser reruns and local credentials remain ignored.
- **Regular Docker verification** ? rebuilt the three images sequentially with the original SQL and Data Protection volumes. The migration job exited 0. SQL Server, the simulator, API and web containers were healthy and the HTTPS login page returned 200. Chrome verified login, SignalR, retained incident history, short-number search, the absence of Assign on a closed incident, restricted Copilot, missing telemetry on a selected unprobed service, four validation controls and logout. No regular outage was triggered for these checks.
- **Scope** — external AI providers and concurrent account updates were outside this run. Manual resolution and concurrent closure used the SQL integration project. Browser lifecycle tests used an automatic incident. See the [deployment guide](DEPLOYMENT.md) for rebuild instructions.

## Original browser audit

26 December 2026 · [Local deployment](https://127.0.0.1:8443/overview) · [Functional audit](FUNCTIONAL_AUDIT.md) · [Defects](BUG_REPORT.md) · [Route ledger](ARCHITECTURE.md#controller-ledger)

**Result — mixed.** Core outage handling and recovery completed end to end. The displayed incident identifier failed a search test. Two status labels misrepresented the available evidence. Production restrictions prevented successful AI and web simulator operations.

## How to interpret the evidence

Playwright drove the existing HTTPS site in Chrome with local credentials, one tab at a time. Direct calls used the Playwright request client for cases such as machine ingestion, policy checks and graph setup. SQL checks used read-only queries against OpsPilotContainer. Tests used the regular Docker deployment, so timestamps, counters and data persist. The runtime was not rebuilt. Local source inspection explains observed behavior but does not establish exact image revision parity.

Windows memory was initially too low. After memory was freed, the stopped existing containers were started again. At the final check opspilot19-web-1, opspilot19-api-1, opspilot19-simulator-1 and opspilot19-sql-1 all reported healthy. No reset, migration, source edit, trust change or external deployment was part of this audit.

Of 76 controller method and route combinations, **71 were exercised**, including negative cases. **61 returned at least one 2xx**. Nine returned only a deployment-related 404 and one returned only a conflict. Five did not run. These are route counts, not a pass percentage. See the ledger for individual statuses. SignalR is counted separately. A UI request includes background loads. A screenshot freezes one instant and may precede the response. No assertion of exhaustive combinations, cross-browser parity or a new xUnit, Angular unit or CI run is intended.

## Reproduction and outcomes

Use the retained records for read-only checks. To repeat writes safely, choose a new prefix and a private test environment. Never change a shared simulator while unrelated probes point at it.

| Case | Steps and expected result | Actual observation | Verdict |
|---|---|---|---|
| T01 | Open protected route anonymously, try invalid credentials, then sign in with local administrator | Login screen, denial 401, success 200, overview, connected shell | Passed |
| T02 | Reload, inspect cookie flags, refresh without CSRF, sign out and reuse old bearer | Two __Host-OpsPilot- cookies had Secure, HttpOnly and Strict. Valid refresh 200, missing CSRF 400, invalidated bearer 401 | Passed |
| T03 | List sessions, revoke current synthetic test session, request own profile, reload | 200, 204, 401, login page | Passed |
| T04 | Register Payments, edit description, cancel disable, confirm disable then enable, filter by name/health/environment | 201, 200 and persisted description. Toggle state read back. One matching row | Passed |
| T05 | Try blank fields, invalid interval, threshold 21, timeout 0, invalid URL text and invalid API payload | Range errors blocked Save. Correct numbers left Save enabled for bad URL text. Invalid service API input returned 400 | Partial |
| T06 | Create, rotate and revoke test key. Ingest for original and different service | Valid keys accepted 201, wrong service 403, stale and revoked keys 401, no active test key left | Passed |
| T07 | Create Checkout → Payments and Store → Checkout. Repeat edge, add reverse cycle and self reference. Select Payments and Fit graph | Two persisted edges, invalid requests rejected 400/409. One direct, one indirect, depth two. Impact link opened service | Passed |
| T08 | Put isolated simulator in slow mode, then unavailable mode. Wait for repeated probes | Slow 200 around 3,007 ms was Degraded. First failed check recorded Down with service Degraded, second consecutive 503 promoted service to Down and opened incident | Passed |
| T09 | Keep failing across four 503 probes. Watch alerts, count and history | One High incident and one alert for this outage. Three qualifying occurrences including threshold crossing. No duplicate active incident observed | Passed |
| T10 | Try direct Open → Closed, confirm team, acknowledge, investigate, identify, monitor, try short resolution text | Invalid jump 409. Short team and short notes blocked. Team read back as Audit Ops, already the owner. Valid state changes persisted | Passed within scope |
| T11 | Restore 200, wait for recovery, then close and reopen detail view | Automatic resolution, resolved alert, service recovery entry, closure and ten timeline events for first incident | Passed |
| T12 | Attempt manual resolution of a still unhealthy automated incident during a 500 outage | A direct request initially returned 401 after a time gap. Restoring health ended that run. Repeat reached Resolve with valid notes, got 409 despite pausing monitoring. Re-enabled probes and restored health. Both 500 incidents resolved automatically | Guard passed. Manual success unverified |
| T13 | Submit single and batch logs, empty batch and malformed metadata. Page through logs, search by trace and filter Critical | Valid 201, invalid 400. Pages 20 + 15, trace matched 33, one Critical. Template and correlation reads 200 | Passed |
| T14 | Compare recent 25 errors against historical quiet windows, then inspect incident evidence | Anomaly true, live anomaly event and 25 correlated entries. Window zero returned 400. Service without telemetry showed conflicting badge | Partial |
| T15 | Run RCA twice, select history, open snapshot and follow incident link | Analyze 201 and 200, history and detail 200. Payments ranked first in inspected result, score 53.06 and coverage 100%. Six saved analyses at SQL check including background activity | Passed for retrieval and reuse |
| T16 | Use all four activity windows, Errors, Latency and Incidents, refresh, follow overview links, search and sort incidents | Charts and links responded. Visible number search failed while full ID and fragment worked | Partial |
| T17 | Open notices, read one, mark all, test theme, sidebar, profile, mobile drawer and close overlay | Desktop 1440×960 and mobile 390×844. Overview scroll width matched mobile viewport. One overlay timeout cleared on a targeted rerun of both dismiss buttons | Passed on retry |
| T18 | Observe live events and close the browser test socket once | New open socket and Connected indicator. Anonymous negotiate 401, disallowed origin 403, authorized negotiate 200 | Passed for reconnect |
| T19 | Exercise Copilot actions, conversation creation, retry, reports and Chaos controls | Restricted API routes returned 404. Zero stored turns. Simulator modes exercised separately inside simulator container | Restrictions observed, positive flows untested |
| T20 | Submit blank user, create scoped test users, cancel changes, update, change Viewer password, log in again, disable accounts | Empty submission 400. Creation 201, updates 200, password change 204, re-login worked. All three disabled, disabled login 401 | Passed with validation UX issue |
| T21 | Follow missing service and incident URLs and an unknown page, invert log dates, page audit entries | Resource 404 alerts, unknown route returned to overview, bad dates 400, audit next/previous worked. Key list for unknown service returned 200 empty | Mixed contract |
| T22 | Try assignment after closing incident | UI offered confirmation, server refused 409 | UI failed, API passed |

## Access checks

| Credential | Observed allowed | Observed denied |
|---|---|---|
| Anonymous | Login and CSRF bootstrap | Services, users, logs, incidents, profile and hub negotiation 401 |
| Viewer | Overview, restricted incident view, live connection, own password change | Logs route redirected to forbidden. Logs, timeline, administration, service and dependency writes, assignment and close 403 |
| Engineer | Overview, incident detail, timeline, logs, live connection | Administration, service and dependency creation, assignment and close 403 |
| IncidentManager | Overview, incident detail, timeline, logs, live connection | Administration and service/dependency creation 403 |
| Administrator | Successful lifecycle, keys, users, audit and graph operations above | Deployment gates still applied |
| Service key | Log submission for bound service | Different service 403. Invalidated key 401 |

Positive manager assignment, a full Engineer lifecycle, lockout thresholds, concurrent refresh reuse, long-running socket expiry, concurrent monitor workers, load, accessibility certification and destructive removal remain untested. The correct denied response to a protected operation is a successful negative check.

## SQL cross-check and retained changes

Baseline had one account, no monitored services and no incidents. The final read counted 3 services, 2 dependencies, 327 health checks, 3 incidents, 3 alerts, 5 alert occurrences, 20 timeline rows, 35 application logs, 6 root cause analyses, 0 Copilot turns and 4 users. Probe and worker counts can increase. Incident timelines contained 10, 4 and 6 rows. One incident was Closed and two Resolved. All three alerts were resolved. The first incident was `1fd05a31-452e-45a2-bdbb-eb189292cb31`.

The retained prefix is **Audit26-a787d9**. Payments remains enabled against the restored healthy simulator at a five-second interval. Checkout and Store have no probe. All three added role accounts are inactive. Synthetic key records remain revoked. Ordinary login, session and security audit history also remains. No existing business data was removed. Historical charts now include synthetic activity. Screenshots may show local identities and operational metadata. Review before publishing.

## Screenshot index

The public repository includes the [dashboard](screenshots/76-final-overview.png), [dependency graph](screenshots/17-graph.png) and [normalized error pattern](screenshots/44-patterns.png). Other capture numbers refer to the original private audit folder.

The 92 original PNGs are ordered by capture label. Missing sequence 32 reflects the rejected manual resolution. There is no screenshot of a successful manual resolve. Multiple 33 and 53 files represent different views.

### Authentication and layout

01 login · 02 login denied · 03 overview empty · 04 light collapsed · 05 empty notices · 06 profile

### Services, keys and graph

07 services empty · 08 invalid interval · 09 register · 10 service · 11 edit · 12 disable · 13 key dialog · 14 revoke · 15 keys revoked · 16 service filter · [17 graph](screenshots/17-graph.png)

### Outage and response

18 slow · 19 live failure · 20 bell · 21 open · 22 team · 23 acknowledge · 24 investigation · 25 monitoring · 26 resolution validation · 27 recovered · 28 close · 29 closed · 30 read · 31 manual resolution

### Dashboard and investigation

33 Errors · 33 Incidents · 33 Latency · 34 mobile · 35 mobile nav · 36 incidents · 37 incident filter · 38 incident detail · 39 evidence

### Logs, intelligence and RCA

40 logs · 41 next · 42 log details · 43 no logs · [44 patterns](screenshots/44-patterns.png) · 45 anomaly · 46 invalid window · 47 related · 48 rca picker · 49 rca · 50 snapshot

### Restricted tools and missing resource

51 copilot · 52 copilot denial · 53 handover · 53 postmortems · 54 chaos · 55 missing

### Administration and roles

56 users · 57 create user · 58 empty user · 59 manage · 60 account dialog · 61 audit · 62 audit next · 63 settings · 64 Engineer · 64 IncidentManager · 64 Viewer · 65 Engineer · 65 IncidentManager · 65 Viewer · 66 forbidden · 67 disabled · 68 disabled login

### Reconnect and follow-up tests

69 reconnected · 70 closed assignment · 71 service history · 72 blast · 73 link rca · 74 bad dates · 75 refresh · [76 final overview](screenshots/76-final-overview.png) · 77 short search · 78 fragment search · 79 no telemetry · 80 upstream detail · 81 mobile content · 82 service log · 83 missing incident · 84 critical · 85 invalid service · 86 expired
