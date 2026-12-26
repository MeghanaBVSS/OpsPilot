# OpsPilot project status

Updated 2026-12-26. Phase 19 is running locally in Docker Desktop. The container tests passed. GitHub Actions remains unexecuted. See [deployment instructions](DEPLOYMENT.md). See [SignalR event flow and verification](REALTIME_ARCHITECTURE.md). See [frontend setup and design](FRONTEND_ARCHITECTURE.md). See [setup, client flow and interview notes](SECURITY_ARCHITECTURE.md).

## Solution audit

All six projects target .NET 10. Runtime verification covers the incident state machine, logs, dependency management, graph analysis, operational analytics, root cause analysis, the mock-backed Copilot and API security.

| Project | Current implementation |
| --- | --- |
| OpsPilot.Domain | Ten persistent entities, enums, base identity and timestamps, incident transition and recovery rules, and directed graph algorithms. |
| OpsPilot.Application | DTOs, paging, manager and repository interfaces, monitored service operations, dependency analysis, business exceptions, fingerprinting, correlation, root cause scoring, prompt templates, response validation and security contracts. |
| OpsPilot.Infrastructure | SQL Server IdentityDbContext and five migrations, user accounts, sessions, refresh grants, machine key and audit stores, service repository, periodic HTTP probes with consecutive failure thresholds, incident processing, alert deduplication, automatic recovery, lifecycle operations, analytics, log and dependency managers, evidence retrieval, RCA snapshots, workers, Copilot orchestration and provider adapters. |
| OpsPilot.API | Service CRUD and toggle, incident queries, timeline, alerts, assignment, acknowledgement, transitions, resolution, statistics, logs, dependency, analytics, root cause and local Copilot endpoints. Exception middleware, development OpenAPI and localhost Angular CORS are wired. JWT bearer, service keys, named policies, security audit, CSRF protection and credential throttling are enabled. |
| OpsPilot.Simulator | Health endpoint and mode controls for healthy, slow, down and error responses. |
| OpsPilot.Tests | 26 incident state machine, eight log, 16 graph, 28 analytics, 18 root cause, 27 Copilot and 16 security and workspace cases. Six use SQL Server. Additional coverage includes three real-time cases and nine probe allowlist cases. |

ServiceDependency and RootCauseAnalysis both use the original entity mappings. OpsPilot.Web is a separate Angular CLI project. SignalR is integrated. Container builds and CI jobs are defined and await execution.

## Phase 10

The controller, contracts, scoped manager, log entity and schema were already present. This pass preserved the routes, added UTC handling on database reads, normalized date bounds before comparison, guarded null batch requests and added regression tests. No migration or persistent database changes were needed. The local SQL Server table has the expected primary key and indexes on correlation ID, trace ID, service with timestamp, and level with timestamp.

| Method and path | Behavior |
| --- | --- |
| POST /api/logs | Validates a registered service, level and message. Returns 201 with a Location header. |
| POST /api/logs/batch | Accepts a logs array of 1–500 entries within the 30,000,000 byte request limit. Returns 201 with ingestedCount. |
| GET /api/logs | Filters by service, severity, time, text, source, trace, correlation and exception presence. Defaults to newest first and 20 per page, capped at 100. |
| GET /api/logs/{id} | Returns a single entry or 404. |
| GET /api/logs/correlation/{correlationId} | Returns matching entries across services in chronological order. |
| GET /api/logs/statistics | Counts severities, exceptions, unique services and correlations, recent volume, and the percentage of Error or Critical entries. |

### Design decisions for interviews

- The API depends on ILogManager. Infrastructure owns EF Core queries and persistence. Keeping validation in the manager also protects callers outside MVC.
- Batch validation runs before tracking inserts. One lookup checks distinct service IDs and one SaveChangesAsync call gives transactional persistence. A rejected batch leaves no partial entries. Repeating a successful request can create duplicates.
- LoggedAt represents event time. Missing timestamps default to UTC now, offset-free inputs are treated as UTC, and clock skew up to five minutes is allowed. SQL Server datetime2 drops DateTimeKind. The EF converter restores UTC on read without shifting the stored clock value.
- Read queries project DTOs and use an ID tie-breaker for stable sorting. Correlation IDs group events for a request. Phase 12 uses them as a signal for incident evidence.

## Phase 11 — Service dependency graph and blast radius

**A → B means A depends on B.** In a chain Gateway → Orders → Database, a hypothetical Database failure could affect Orders directly and Gateway indirectly. A Gateway failure alone implies no impact on Orders or Database through these edges.

### HTTP contract

| Method and path | Behavior |
| --- | --- |
| POST /api/dependencies | Send serviceId and dependsOnServiceId as GUIDs. Optional isCritical defaults to true. Optional description allows up to 1,000 characters. Returns 201 and a Location header. |
| GET /api/dependencies | Lists directed relationships, including IDs, descriptions and criticality. |
| GET /api/dependencies/{id} | Returns one relationship by its edge ID. |
| DELETE /api/dependencies/{id} | Removes only that relationship and returns 204. |
| GET /api/dependencies/graph | Returns nodes, edges and hasCycle across all components. Use node.id for Angular keys, edge.serviceId for source and edge.dependsOnServiceId for target. |
| GET /api/dependencies/services/{serviceId}/chains | Returns the forward DFS discovery tree in visit order. Each row has service, parentServiceId and depth. The root has depth zero and no parent. |
| GET /api/dependencies/services/{serviceId}/blast-radius | Models that service failing. Returns failedService, potentiallyImpactedServices, directImpactCount, indirectImpactCount, totalImpactCount and maxDepth. |

Creation returns 400 for missing or empty IDs, invalid input and self-links, 404 for missing services, and 409 for duplicate or cycle-forming edges. Unknown edge IDs and analysis roots return 404. An isolated registered service returns zero impacts and maxDepth zero. An empty graph returns empty node and edge arrays.

Each potential impact includes the service, its minimum depth and a shortestDependencyPath of service IDs **from dependent to failed service**. For Gateway above the path is [Gateway, Orders, Database] with depth two. The failed root is excluded from all counts. Ties use the first discovery in database ID order. The response reports one shortest path per affected service.

The failedService field identifies the hypothetical starting point. Every service includes observedStatus and lastCheckedAt from the monitoring store, plus isActive, name, environment and serviceType. Even an Operational service can have potential exposure. Analysis never changes health, emits alerts or creates incidents. Inactive services and noncritical links are included so the result is a conservative view of structural exposure. Check observation age before interpreting health.

### Components and design

- **Domain — DependencyGraph** builds forward and reverse adjacency lists from ID pairs. It has no EF or HTTP dependency. Forward links answer what a service needs. Reverse links answer who relies on it.
- **Application — DependencyAnalysis** joins traversal results to observed service metadata and computes unique impact counts and maximum depth. IDependencyManager and the dependency DTOs define the API boundary.
- **Infrastructure — DependencyManager** implements that contract with EF Core. It reuses ServiceDependency and the original DbContext configuration. The local schema has both foreign keys, the unique directed pair index, the reverse lookup index and the self-reference check. No schema changes or migrations were needed.
- **API — DependenciesController** handles routing, HTTP results and cancellation. The existing middleware maps business validation and conflict exceptions. The manager is scoped to the request.

### Algorithms and interview questions

**Why reverse BFS for blast radius?** A queue visits dependents in layers. The HashSet starts with the failed root and marks each service on enqueue. With unit edge costs the first discovery is shortest, even if two branches merge. A parent link points one hop closer to the root. Depth one counts as direct impact and larger depths count as indirect. A visited root cannot reappear through a cycle.

**Why iterative DFS?** An explicit stack stores the current service and the next neighbor index, so the traversal can finish a branch before resuming the parent without using the runtime call stack. The chains endpoint exposes one discovery tree. The graph endpoint retains all cross-links. DFS depth can exceed shortest distance.

**How is a diamond different from a cycle?** Reaching an already finished vertex can simply mean two services share a dependency. Reaching an active ancestor closes a directed cycle. The graph check starts DFS in each unseen component. Before adding A → B, search forward from B for A. Only a return path would close a new cycle, so an unrelated legacy cycle does not block valid changes. Deletion can repair a legacy cycle.

**Why is a unique index insufficient?** A → B and B → A have distinct keys. Concurrent checks can both pass against stale data. Creation uses a serializable transaction and a SQL Server update and range lock on the edge scan through insertion. The database also enforces uniqueness, referential integrity and the self-link constraint. All writers must follow the cycle check because direct SQL can bypass that rule.

**How many database queries?** Graph, chains and blast radius each run two ordered projections in a short transaction, one for service metadata including isolated nodes and one for edges. Analysis loads just the endpoint IDs for edges. No navigation properties are fetched during traversal. Creation checks both endpoint IDs in one count, reads edge pairs once and saves the new relationship. Reads finish before traversal and serialization.

**What does it cost?** With V services and E edges, adjacency construction and full traversal each take O(V + E) time and the graph uses O(V + E) space. BFS and DFS use O(V) extra state. Database ordering is separate from these in-memory costs. Parent links are shared. Emitting paths adds O(P) time and response bytes proportional to the total number P of IDs returned across paths. A long chain can make P quadratic.

### Known limitations

- Graph reads load the whole topology. Large graphs may need versioned snapshots or bounded queries. Serializable reads can briefly block writes and the creation lock serializes topology inserts. Lock contention under load was not benchmarked.
- Impact is unweighted. Redundancy, fallbacks, criticality and propagation probabilities do not change traversal. There is no inference of a confirmed outage or root cause.
- The endpoint tests run in-process through ASP.NET Core TestServer. They exercise actual SQL Server and SQLite providers but do not test a deployed network, Kestrel limits or concurrent production traffic. Phase 15 enforces role policies.

## Phase 12 — Error patterns, anomaly detection and incident evidence

### Architecture and migration

Application owns LogNormalizer, ErrorFingerprint, AnomalyDetector and CorrelationScorer, along with DTOs and manager interfaces. The domain reuses ApplicationLog and DependencyGraph. Infrastructure owns EF queries, PatternBackfill and PatternWorker. Three API controllers expose the results using the existing validation middleware and PagedResult.

The original schema had an alert fingerprint but no log pattern key. Migration `20261225072955_IndexErrorFingerprints` adds a nullable varchar(64) ErrorFingerprint on ApplicationLogs. One filtered index on the key and LoggedAt supports pattern lookups. A second on CreatedAt, Id and ErrorFingerprint covers pending rows with a null key and Level >= 5. No new tables or duplicate aggregate records are needed.

Applied to local SQL Server. Both indexes and migration history were verified. EF reported no pending model changes. A bounded pass populated the new field for three existing errors, leaving zero pending. Original messages and alert keys were preserved.

Apply the migration before starting an updated API in any other environment. After a Release build, run one optional bounded pass against the configured database without starting HTTP or health monitoring with the following command.

~~~powershell
dotnet run --project OpsPilot.API -c Release --no-build --no-launch-profile -- --backfill-error-patterns
~~~

### Read-only HTTP endpoints

Use ISO 8601 dates with offsets. Windows include the start and exclude the end. Lists use pageNumber (default 1) and pageSize (1–100, default 20). New responses omit raw messages, normalized text, sources, exceptions, stack traces, metadata and correlation ID values.

| GET route | Behavior |
| --- | --- |
| /api/error-patterns | Per-pattern count, service, first and last seen, highest severity and representative log ID. Filter by serviceId, level, minOccurrences or emergingOnly. sortBy accepts Occurrences, FirstSeen, LastSeen or Severity. sortDescending defaults to true. |
| /api/error-patterns/{patternId} | Window summary by 64-digit hex fingerprint. Invalid format returns 400, no match returns 404. |
| /api/error-patterns/top | Requires at least two occurrences and ranks by descending frequency. |
| /api/error-patterns/trends | Per-service Error, Critical and total counts in intervals with errors. intervalMinutes defaults to 60 and accepts 1–1440. |
| /api/anomalies | Flagged service windows by descending score. Optional serviceId filter. includeNormal=true includes unflagged services with telemetry. |
| /api/anomalies/{serviceId} | One assessment including baseline history, observed and expected counts, deviation, score and explanation. Pass the same toDate and parameters to reproduce the window. |
| /api/incidents/{id}/logs | Ranked supporting log IDs, pattern IDs, service, time, severity, relationship, depth, shared-ID flag, score and breakdown. |
| /api/incidents/{id}/error-patterns | Ranked patterns with frequency, first and last occurrence, highest severity and up to ten supporting log IDs. |
| /api/incidents/{id}/correlation | Incident service, detection time, effective window and independently paged logs and patterns. |

Pattern and trend requests default to the last 24 hours ending at toDate or now. Set fromDate and toDate for a positive interval of up to 90 days. Emerging means no indexed occurrence of that key before the window across all severities. A new pattern can also be recurring. Each stored log counts once.

### Interview guide

**How are similar errors recognized?** Compiled nonbacktracking regexes with a 250 ms timeout recognize GUIDs, date-time tokens, labelled IDs and numbered requests, orders and transactions. Whitespace is collapsed. Other numbers, HTTP status, SQL codes, durations and case remain meaningful. Hash an ordered, versioned JSON array of service GUID, normalized message, leading exception type and trimmed source using UTF-8 and SHA-256. Field boundaries remain unambiguous. Severity is measured separately so a pattern can escalate. The alert hash format is unchanged and regression tested.

**Why persist only the key?** Single and batch ingestion assign one key per Error or Critical log. Counts are derived from rows, so a retry cannot increment an independent counter twice. Reposting the same log still creates a separate occurrence. The worker processes at most 100 missing keys immediately and then every ten seconds in a fresh scope. A null concurrency token condition on UPDATE prevents a stale worker from overwriting a winner. EF rolls back a lost batch for a later retry. The worker honors cancellation and reports failure types without payloads. Health monitoring runs independently.

**What counts as a spike?** Compare the latest windowMinutes (default 15, range 1–1440) against the preceding baselineWindows equal periods (default 8, range 3–60). Baseline counts run oldest first. Routine telemetry with no errors contributes zero. Missing telemetry contributes null and is excluded. Return no score for missing recent telemetry, fewer than three usable historical windows, or less than half coverage.

For baseline mean μ and population standard deviation σ, the score is `max(0, (observed − μ) / max(1, σ))`. Flag only when observed >= minimumCount (default 5) and unrounded score >= threshold (default 3). A one-event floor protects quiet and constant baselines from division by zero. A flat history of two errors and a recent count of eight gives score six. This is an investigation signal. It cannot confirm an outage.

**How is incident evidence ranked?** beforeMinutes and afterMinutes each default to 15 and allow 1–1440 around DetectedAt. Phase 11 BFS runs in both directions to obtain shortest depth. Eligible errors come from the incident service, dependencies, dependents or a service sharing a nonempty correlation ID with a different incident-service log in the window. The anchor can be a routine request. Incidents themselves have no correlation ID column.

| Signal | Points |
| --- | --- |
| Structural relationship | 40 for the incident service, max(5, 30 − 5 × depth) for either direction, zero for a shared ID alone |
| Time proximity | round(20 × (1 − absolute offset / window length on that side)) |
| Severity | 15 for Critical, 10 for Error |
| Pattern frequency | min(10, 2 × (occurrences − 1)) |
| Shared ID | 15 for an observed match |

Maximum score is 100. Log ties use latest time then ID. A pattern takes its highest log score. Observed events and inferred structural relationships are separate fields. Relevance prioritizes investigation and does not establish causation.

**Complexity** — Normalization and hashing are linear in input length for fixed rules. Backfill memory is bounded by batch size. SQL Server groups and pages patterns and trends in the database. Anomalies aggregate by service and bucket in SQL, then process at most 61 windows per service and sort results. SQLite streams selected fields for precise interval boundaries. Correlation uses O(V + E) graph traversal, O(K log K) ranking and O(V + E + K) memory for K candidates. Above 10,000 candidates the API requests a narrower window.

### Known limitations

- Summaries depend on indexed history. Imported records may lag until backfilled. Unrecognized IDs, source changes and unfamiliar exception formats may split or merge groups. Changing normalization versions requires a reindex plan.
- Trends and anomalies include eligible errors even during backfill. The baseline uses adjacent periods without seasonality or traffic adjustment. Assessments are calculated on demand. No anomaly lifecycle is persisted.
- Correlation uses current topology, which may differ from the incident-time graph. Correlation IDs may be reused and comparisons follow database collation. Heuristic weights are uncalibrated. No incident state is changed.
- Raw logs require an operational role under Phase 15. Throughput under production load has not been benchmarked.

## Phase 13 — Intelligent root cause analysis

Phase 13 uses deterministic rules. It records a ranked investigation and leaves incident state, observed health and remediation decisions untouched. The analysis uses no LLM, external AI endpoint or remediation command.

### Routes

| Method and route | Contract |
| --- | --- |
| POST /api/incidents/{incidentId}/root-cause/analyze | Optional JSON body with beforeMinutes (default 15), afterMinutes (default 5) and evidenceCutoff (ISO 8601 with offset, default now). Each window accepts 1–120 minutes. Returns 201 with Location for a new snapshot or 200 for a replay. |
| GET /api/incidents/{incidentId}/root-cause/latest | Most recently computed Phase 13 snapshot by analysis time. This may have an earlier evidence cutoff than an older analysis. |
| GET /api/incidents/{incidentId}/root-cause/history | Summary-only pages, newest first. pageNumber defaults to 1 and pageSize to 20 (maximum 100). An existing incident without snapshots returns an empty page. |
| GET /api/root-cause/{analysisId} | Original immutable result, including its evidence, scores, version, limitations and investigation steps. |

Missing incidents and missing snapshots return 404. Future cutoffs, cutoffs before incident detection or recording, invalid paging and excessive evidence requests return 400. The incident window includes both bounds and ends at the earlier of detection plus afterMinutes and the requested cutoff. An explicit historical request also checks when each fact was recorded, excluding later arrivals even if their event timestamps are earlier.

### How the evidence becomes a ranked result

1. **Infrastructure** — EvidenceReader projects eligible registered services, timestamped dependency edges, probe outcomes, timeline event types, log IDs, severity and fingerprints. It checks creation and update times. Snapshot facts omit original log text, exception details, stack traces, raw correlation IDs, raw metadata, incident titles and timeline descriptions. A shared request stores an anchor log ID. Mutable service labels updated after the cutoff are withheld. Service status needs an eligible observation time.
2. **Graph** — Phase 11 DFS identifies the connected component and the providers used by the primary service. Reverse BFS from each candidate yields one shortest dependent-to-provider path per reachable service. An affected sibling can help identify a shared upstream. A disconnected service requires shared request evidence to become a candidate. Status and probe observations establish the first failure or degradation per service. A later observed dependent failure is a possible cascade. Simultaneous failures do not count as propagation.
3. **Logs** — Phase 12 correlation operates on the cutoff-filtered observations. The result stores up to ten highest-ranked matches per candidate and the pattern membership of all relevant errors. Its composite correlation score is informational. Only shared request evidence enters the RCA correlation factor, avoiding repeated credit for timing, severity, frequency and graph proximity. A small structured metadata field naming an unknown component produces an unverified hypothesis linked to a log ID, never a new service.
4. **Anomalies** — The interval immediately before detection is compared with four preceding intervals of equal width using the Phase 12 detector, a five-error minimum and a score threshold of three. The detection instant is excluded from the anomaly interval and included in incident evidence. Quiet observed windows count as zero. Missing windows remain unknown.
5. **Application** — RootCauseEngine constructs the timeline, factors, contradictory evidence, missing factors, independent candidates and read-only investigation suggestions. EvidenceScorer validates the six weights. A score is a weighted measure of support on a 0–100 scale. It has no statistical probability interpretation.

### Scoring and coverage

| RootCause.Weights setting | Default points | Factor in the range 0–1 |
| --- | ---: | --- |
| Timing | 25 | 1 before the first primary failure, 0.5 at the same instant, 0 later. Detection is the reference for the primary service and the fallback when its failure time is unknown. |
| Dependency | 25 | 1 for a shared upstream of at least two observed failures, 0.8 direct provider, 0.6 indirect provider. No upstream support earns zero. |
| Severity | 20 | Critical 1 or Error 0.75, using the highest severity once. |
| Anomaly | 15 | 1 for an eligible spike, 0 when an adequate baseline shows no spike. |
| Health | 10 | Average of 1 for failed or down probes, 0.5 for successful degraded probes, 0 for other successes. |
| Correlation | 5 | 1 for a shared ID with a separate primary-service log, 0 for an available unmatched ID. |

Each contribution equals weight × normalized factor. Missing evidence has a null factor and contributes zero. Coverage sums the weights with available measurements. No missing weight is redistributed. Nonnegative weights must total 100. Use the RootCause configuration section or environment overrides such as RootCause__Weights__Timing.

Rank by descending total, descending coverage, then service GUID. Exact top-score ties preserve all ranked candidates and produce an inconclusive verdict. A lead also needs at least 45 points, a failure observation, and either error evidence or a possible later cascade. A low score, a temporal lead alone or weak evidence leaves SuspectedServiceId null. Contradictory observations remain visible. An inconclusive analysis can still have a numeric leading score.

### Storage, concurrency and background work

Migration `20261225080105_RootCauseSnapshots` extends the original RootCauseAnalyses table with nullable AnalysisKey and EvidenceCutoff fields. It adds a unique filtered (IncidentId, AnalysisKey) index and a separate (IncidentId, EvidenceCutoff) lookup index. Both indexes and migration history were verified on local SQL Server. EF reported no pending model changes. Apply this migration before deploying the new API elsewhere.

EvidenceJson stores the versioned result. The existing ConfidenceScore field holds the leading evidence points only for a conclusive ranking. No row is marked verified or AI-generated. Pre-existing rows without a Phase 13 key remain untouched and are outside the new snapshot endpoints. The key hashes ordered safe facts, algorithm version, weights, window parameters and any explicit UTC cutoff. Live retries ignore wall-clock advancement alone and return the original cutoff. A unique key resolves concurrent identical writes across processes. Changed inputs append another result.

RootCauseWorker polls in its own scopes. Defaults under RootCause are Automatic=true, PollSeconds=60, CooldownMinutes=10 and BatchSize=5. It considers incidents recorded in the previous 24 hours. New incidents, in-window timeline changes and primary-service errors can trigger analysis. Routine probes alone do not. Failures are isolated per incident and retried with a cooldown. The worker does not run in the incident or monitoring transaction. Manual requests can analyze older incidents or dependency-only changes immediately.

### Reproducible demonstration

Run both scenarios in an isolated SQLite database after a Release build.

~~~powershell
dotnet test OpsPilot.Tests -c Release --no-build -m:1 --filter FullyQualifiedName~RootCauseApiTests.SqliteDemo
~~~

For the SQL Server repeat, use the same command with RootCauseApiTests.SqlServerDemo and the secure test environment setting described under Verification. Both demonstrations are in OpsPilot.Tests/RootCause/RootCauseApiTests.cs.

| Scenario | Verified result |
| --- | --- |
| Gateway depends on Orders and Billing, both depend on Database | Database failed six minutes before detection. Eight timeout errors grouped into one pattern against four quiet intervals. Orders, Billing and Gateway failed later. Database ranked first with 100 evidence points, 100% coverage, two direct impacts and one indirect impact. This deliberately aligned fixture exercises all six factors. |
| Isolated incident without telemetry | Zero support and coverage. Inconclusive verdict with no suspected service. |
| Historical replay | Later-ingested errors, a late failure, a future check, recovery, a later edge and a changed status were excluded from the chosen cutoff. A subsequent live run recorded new evidence without changing the original snapshot. |

### Boundaries and trade-offs

- A single analysis limits the registry to 2,000 services, 5,000 edges, 64 scoped services, 5,000 health observations, 200 timeline events and 10,000 log observations including baseline telemetry. Requests exceeding a limit fail explicitly. The reader uses a fixed set of projected queries with no query per candidate.
- Per-candidate BFS costs O(V + E). With C candidates and P IDs in emitted paths, traversal and path construction cost O(C × (V + E) + P). Ranking L correlated logs adds O(L log L). Window and component limits bound serialized snapshot size.
- Historical reconstruction relies on recorded timestamps and surviving records. Deleted dependencies, prior service names and overwritten states cannot be fully reconstructed. Separate read queries do not constitute a database-wide point-in-time backup. Stored snapshots preserve the original analysis.
- Unknown-component detection recognizes component, dependencyServiceName and upstreamService fields in JSON metadata up to 2,048 characters. It does not infer identities from arbitrary free text. No raw component name is returned.
- Sampling intervals limit temporal precision. The model does not simulate redundancy or compensating behavior. Thresholds and weights require operational calibration. High-contention load testing remains pending. Phase 15 restricts RCA to operational roles.

## Phase 14 — AI Incident Copilot

Implemented incident conversations, summaries, RCA explanations, investigation checks, draft postmortems and shift handovers. Read [AI_ARCHITECTURE.md](AI_ARCHITECTURE.md) for the complete design, prompt versions, HTTP examples, evaluation framework, safety boundaries and interview guide. Phase 15 adds authenticated operator ownership and role checks.

### Architecture and grounding

- Domain adds CopilotConversation and CopilotTurn. An incident owns a conversation and each turn is one atomic question-response pair. New conversations set OwnerUserId. Legacy null owners require administrator access. A concurrency token and unique turn sequence guard competing saves.
- Application defines ICopilotProvider, ICopilotManager, typed evidence and response DTOs, local QuestionPolicy, PromptCatalog and BriefingRenderer. Version 1 templates cover question answering, summary, RCA explanation, troubleshooting, postmortem and handover.
- Infrastructure retrieves bounded SQL projections, current blast radius, Phase 12 anomaly evidence and the latest Phase 13 snapshot. The application does not recalculate a suspect through the model. Observed, inferred, suspected and unknown claims remain distinct.
- The provider generates an ordered citation and investigation plan. Local validation enforces strict JSON, checks all references against the submitted evidence and admits only approved read-only checks. The renderer produces factual wording, missing information and limitations. No generated text is executed. Only validated conversation turns are stored. Reports are returned directly.
- Only controlled measurements, enum-derived statements, topic tags, timestamps and request-local aliases reach the provider. Free text, original questions, personal data in log messages, raw IDs, stack traces, API keys and team names are excluded from the model context. A safe topic paraphrase is stored in place of the original question.

### API and access

All nine routes require a Development host and a direct loopback connection. The controller blocks disabled, nonlocal and forwarded requests. A bearer token and operational permissions are also required. Keep the application bound to loopback.

| Method | Route | Purpose |
| --- | --- | --- |
| POST | /api/copilot/conversations | Create from incidentId |
| GET | /api/copilot/conversations/{id} | Conversation metadata |
| POST | /api/copilot/conversations/{id}/messages | Submit question, maximum 1,000 characters |
| GET | /api/copilot/conversations/{id}/messages | Ordered history with pageNumber and pageSize |
| POST | /api/incidents/{incidentId}/copilot/summary | Cited incident summary |
| POST | /api/incidents/{incidentId}/copilot/explain-root-cause | Explain a stored suspect or report insufficient evidence |
| POST | /api/incidents/{incidentId}/copilot/troubleshooting | Investigation recommendations |
| POST | /api/incidents/{incidentId}/copilot/postmortem | Draft for human review |
| POST | /api/copilot/handover | Up to ten active incidents, severity, teams, recent changes, investigation status and next checks |

### Provider and database configuration

The deterministic Mock provider requires no API key. External requests require Copilot__Provider=OpenAICompatible, Copilot__AllowExternalRequests=true, a trusted complete Copilot__Endpoint HTTPS URL, a supported Copilot__Model and OPSPILOT_COPILOT_API_KEY from the runtime environment. Never commit secrets. Disable with Copilot__Enabled=false. The default byte budgets are 12,000 for the evidence envelope and 8,192 for model content. Four recent topics, 512 completion tokens, 15 seconds per attempt and one transient retry are defaults. Logs record execution metadata, usage when available, latency, validation outcomes and retries.

Migration `20261225135644_CopilotConversations` added two new tables and two supporting indexes. The incident foreign key restricts deletion. No existing data was replaced. The migration was applied and verified in the local database. Apply it to other development databases before using conversations.

### Demonstration and limitations

Run `dotnet test OpsPilot.Tests -c Release --no-build -m:1 --filter FullyQualifiedName~PaymentDemo` after a Release build. The synthetic Payment API demo ingests six database timeout events, computes a deterministic RCA, asks about the suspect, follows up for evidence and checks next steps. It also verifies incident separation, a dependent checkout service, handover, missing and later recorded recovery evidence, injection attempts and unavailable-provider behavior. The local development SQL case runs inside a rollback-only transaction.

The Copilot uses extractive answer assembly and a finite English topic vocabulary. It can miss nuanced questions. Sampled evidence is bounded and snapshot freshness depends on the latest analysis. Historical context is limited to topic tags and refreshed evidence. Phase 15 verifies owner isolation. Real-provider quality, production throughput, token cost and retention controls remain unverified.

## Phase 15 — Authentication, authorization and API security

[SECURITY_ARCHITECTURE.md](SECURITY_ARCHITECTURE.md) covers configuration, the permission matrix, Angular cookie flow, security decisions, limitations and interview questions. The supplied request ended partway through Module 5. The implementation assumes one monitored service per machine key and allows administrators to import logs manually. No later phase was started.

- Identity uses the original database and DbContext. Migration 20261225145026_ApiSecurity adds seven Identity tables and four security tables without altering operational data. Local SQL Server applied the migration after a timeout, verified rollback and successful retry. EF reported no pending changes.
- Configure Security__AdminEmail and Security__AdminPassword only for first startup. Provide a cryptographically generated Base64 Security__SigningKey via environment or .NET User Secrets. Development can use an ephemeral signing key. Run with the HTTPS profile. No default password or public registration exists.
- Access JWTs default to 15 minutes. Each request checks the account and session. Rotating refresh cookies have a seven-day absolute default lifetime. A database write claims each grant once. Replay revokes the affected family. Both token and API key stores retain only hashes of the opaque secrets.
- Policies separate dashboard reads, operational investigation, manager actions, administration and log ingestion. The incident state machine remains authoritative after authorization. Copilot additionally enforces owner checks and retains its Development and loopback restrictions.
- Audit records contain action, actor and resource identifiers where available, status, UTC time and trace ID. Writes use a separate context and are best effort. Retention, immutable export, MFA, production key management and distributed load testing remain open.

| Method | Route | Access |
| --- | --- | --- |
| GET | /api/auth/csrf | Antiforgery token and cookie |
| POST | /api/auth/login, /api/auth/refresh | Antiforgery-protected credentials or refresh cookie |
| GET | /api/auth/me, /api/auth/sessions | Current operator |
| POST | /api/auth/logout, /api/auth/change-password | Current operator |
| DELETE | /api/auth/sessions/{id} | Session owner |
| GET | /api/users, /api/users/{id}, /api/users/roles | Administrator |
| POST, PUT | /api/users, /api/users/{id} respectively | Administrator |
| GET, POST | /api/services/{serviceId}/keys | Administrator |
| POST | /api/services/{serviceId}/keys/{id}/rotate | Administrator |
| DELETE | /api/services/{serviceId}/keys/{id} | Administrator |
| GET | /api/security/audit | Administrator |
| POST | /api/logs, /api/logs/batch | Scoped X-Api-Key or administrator bearer |

## Phase 16 — Angular operations console

The new OpsPilot.Web project uses Angular 21 standalone routes, strict TypeScript, signals, RxJS, CDK dialogs, Material tooltips, Inter, ECharts and Cytoscape. See [FRONTEND_ARCHITECTURE.md](FRONTEND_ARCHITECTURE.md) for exact launch commands, the isolated simulation profile, API additions, state ownership, authentication and interview notes.

- The shell provides mobile navigation, theme selection, session notifications and role-filtered menus. Roles and conversation ownership are still enforced in the API.
- Routes cover overview, services and API keys, incidents and allowed transitions, logs, dependencies, patterns, anomalies, RCA, Copilot, reports, Chaos Lab, users, audit and profile. The simulator switch is off by default. The isolated demo uses localhost port 17001 to avoid changing the running simulator on 7001.
- API additions include aggregated trends, probe history, normalized log details, owned conversation lists and a local simulation controller. No schema changes were required. The monitoring and incident engines still run in the backend.
- Node 22.17.1 and npm 10.9.2 were present. npm 11 via npx resolved an npm 10 dependency resolver failure. Dependencies and the lockfile are local to the project. No global configuration was changed.
- Chrome smoke verification used a separate migrated SQL database, synthetic accounts, two linked services, a synthetic log, Development and Mock Copilot. The test registered records through authenticated API calls and inspected them in the UI. It exercised administrator login, simulated failure, automatic detection and incident creation, correlated evidence, dependency impact, analysis, a conversation, healthy restoration, automatic resolution, draft postmortem, logout and restricted Viewer access. The second run also verified shift handover generation, normalized pattern inspection, and navigation to anomalies, users, settings, audit and service registration. Screenshots of desktop dark and light themes, mobile, tablet and dependency views are in OpsPilot.Web/artifacts locally.
- Phase 16 limitations included session-only notifications, manual refresh, bounded health history and conversation pages, and no live-provider quality evaluation. Chaos Lab displays detailed readings for the first matching simulator service. Browser coverage does not exhaust every role, editor or responsive breakpoint. Large production graphs, multi-tab races and formal accessibility conformance need further testing. Synthetic records remain in the isolated demo database.

## Verification

The Phase 16 baseline passed all 138 backend tests including SQL Server. The updated backend built in Release with zero warnings and errors. All 139 backend tests passed with SQL Server enabled. The production Angular build succeeded. The Angular test suite passed six cases for controls, roles, guards, query parameters, interceptors and session refresh.

~~~powershell
dotnet build OpsPilot.slnx -c Release -m:1
dotnet test OpsPilot.Tests --no-build -c Release -m:1
dotnet test OpsPilot.Tests --no-build -c Release -m:1 --filter FullyQualifiedName~Security
~~~

Default backend results are 133 passing and six SQL Server cases skipped. Set OPSPILOT_TEST_SQLSERVER securely for an existing migrated test database to include those six cases. Local verification uses Windows authentication over shared memory. The SQL tests share an xUnit collection and roll back their synthetic writes. The HTTP tests use isolated in-process hosting with background workers removed. Earlier feature suites inject an administrator principal. Security tests use real Identity, signed JWTs, cookies and service keys. Concurrent refresh is tested with independent SQLite connections. SQL Server covers sequential rotation and reuse within the rollback transaction. A separate read-only SQL check confirmed one applied security migration and zero synthetic Phase 15 users, services, incidents or logs after rollback.

AI quality checks use the deterministic mock and simulated HTTP responses. No live LLM, paid API or external operational data transfer was used in testing. The tests evaluate contract, safety and grounding behavior, without measuring live-model accuracy.

### Local HTTPS verification

The npm start launcher now checks the current user's .NET certificate trust and supplies that certificate and key to Angular. The existing direct API connection and credentialed CORS policy remain unchanged. Windows returned HTTP 200 and matching public certificate fingerprints on the Angular login page and API antiforgery endpoint. Fresh Chrome verified login, dashboard, both Secure HttpOnly SameSite=Strict cookies, refresh after reload and logout against the isolated development database without ignoring TLS errors. See [startup instructions](FRONTEND_ARCHITECTURE.md).

### Development administrator access

Chrome verified the existing active development administrator through the login form and confirmed the /overview redirect, profile role and refresh. The optional Windows helper uses the original protected demo credential. No administrator reset or database migration was needed. See [development login and first-run User Secrets](SECURITY_ARCHITECTURE.md#development-administrator-login).

## Phase 17 — Real-time operations

The authenticated SignalR hub at `/api/hubs/operations` uses the existing JWT and authorization policies. Events cover health probes, health transitions, service changes, incident creation, status, assignment, resolution, alert creation and recurrence, error activity, anomaly detection, RCA completion and local simulator changes. The server validates session membership and limits delivery by audience. No schema change or migration was needed.

Angular refreshes relevant dashboard, incident, service, anomaly, pattern, graph, RCA and Chaos Lab views in batches. Graph colors update in place for unchanged topology. The shell displays connection state and a session-only bell with unread counts, severity, links and read controls. Other changes include sidebar styling, shorter incident numbers for display, Copilot action titles, formatted answers, expandable evidence and explicit mock labeling.

The backend Release build completed with zero warnings or errors. All 142 backend tests passed with SQL Server enabled, including six opt-in rollback cases. Angular production compilation and all ten frontend tests passed. Chrome confirmed a forced WebSocket disconnect recovered with a fresh dashboard read. Chrome verified authenticated push across two tabs, a simulated outage, alert recurrence, automatic resolution, timeline changes and notification read controls without a reload. The simulator returned to healthy. Synthetic history remains in the isolated development database.

Delivery is best effort within one API process. Missed notifications have no replay. Authenticated REST reads recover current state on reconnect. Only normal implicit asynchronous EF saves are captured. The [architecture and test notes](REALTIME_ARCHITECTURE.md) explain these limits, authentication, event audiences and the demo.

## Phase 19 — Containerization, CI and deployment preparation

The supplied project history ends at Phase 17. No separate Phase 18 document or Git history was available to audit. These changes use the existing workspace as the baseline.

- Multi-stage API, Angular/Nginx and simulator builds use the repository root context. A separate SDK test image supports the SQL-enabled suite. HTTPS, same-origin API routing, WebSocket upgrades and SPA fallback are configured for https://127.0.0.1:8443.
- Compose separates web, API, SQL, simulator and migration services. Private networks, health checks, resource limits and named SQL and Data Protection volumes isolate state. A guarded migration command applies the existing five migrations to OpsPilotContainer and provisions an application login. The API has no SA credential. No new migration was introduced.
- Setup generates local credentials, JWT signing material and certificates. Production containers keep external AI off, Mock selected and local-only Copilot and Chaos Lab requests denied. Native development remains available. The isolated Playwright path controls the simulator through Docker.
- GitHub Actions defines .NET, Angular, image builds, repeat migration checks, SQL-backed tests, Chrome smoke and optional manually requested image packaging. No external deployment or registry push is configured. See [deployment guide and limitations](DEPLOYMENT.md).

### Local checks on 2026-12-26

A single-worker Release build of OpsPilot.Tests and its dependencies passed with zero warnings and errors, using existing packages and analyzers disabled. The selected container probe, SignalR and authorization tests passed 18 of 18. The separate earlier probe run overlaps those results. PowerShell syntax checks passed for all seven scripts. Windows setup ran twice in an isolated directory without changing saved values. Checks verified the API PFX, loopback certificate constraints and signing key length. Temporary credentials were removed. No trust store changes were made.

Docker Compose v5.8.1 accepted the main, smoke and CI configurations with placeholder values. Inspection of the rendered models confirmed port exposure, isolated volumes, private networks, resource limits and migration ordering. Empty secret values failed validation. Node syntax checks and TypeScript transpilation checks passed for changed frontend sources. The two workflow files parsed as YAML.

### Initial Docker Desktop preflight on 2026-12-26

Docker Desktop reported running. The desktop-linux engine and CLI responded at version 29.10.2 with Compose 5.8.1. WSL reported default version 2 and no registered distributions. The WSL configuration specified 4 GB and two processors, while the active LinuxKit engine exposed 1.92 GiB and 12 CPUs. Windows reported 16,069 MiB usable RAM, under 1 GiB available on repeat checks and 177.8 GiB free disk space on C.

The actual deploy/setup.ps1 run generated protected .local deployment and smoke credentials and certificates without installing trust. Regular, smoke and combined CI Compose configurations passed quiet validation with these files. No OpsPilot container, image or volume existed during preflight. Low memory initially delayed builds and startup.

### Local Docker verification on 2026-12-26

The approved Docker Desktop memory setting was raised to 4,096 MiB. The active LinuxKit engine reported 3.88 GiB after restart. Windows user trust was installed for the approved 127.0.0.1 server certificate only. WSL and native SQL Server settings were unchanged. Builds ran sequentially. Idle Docker engine restarts released memory between heavy stages.

| Image | Local image ID |
| --- | --- |
| opspilot19-api:local | 6b92872b4906 |
| opspilot19-simulator:local | 2a0a866c0f20 |
| opspilot19-web:local | 13b5a4ae7d30 |
| opspilot19-smoke-tests:latest | 87ec31b7bd4a |

SQL Server 2022 Developer was pulled from Microsoft. Both independent databases applied InitialCreate, IndexErrorFingerprints, RootCauseSnapshots, CopilotConversations and ApiSecurity. The application login check passed. The smoke SQL pre-login handshake timed out once after a long file-sharing wait. A container restart failed to receive an exit event. Restarting Docker Desktop with only smoke services present recovered the original volume, and migration replay exited successfully.

- All 151 SQL-enabled xUnit tests passed in the test container, zero skipped. The production Angular build and nginx -t passed.
- Chrome Playwright passed the isolated smoke scenario with authorization checks, denied local-only operations, WSS, simulated failure and recovery, log evidence, dependency graph, RCA and viewer restrictions. One specific incident, two services and five migration rows persisted across a controlled SQL restart.
- Smoke services were stopped before starting the regular project. Both smoke volumes were retained. The regular stack exposed only 127.0.0.1:8443. The API, SQL Server, simulator and Nginx reported healthy. The one-shot migration job exited 0.
- Chrome verified the regular [login](https://127.0.0.1:8443/login), authenticated administrator profile, overview redirect, connected SignalR WebSocket, both secure HttpOnly Strict cookies, refresh and logout. The regular SQL restart retained one administrator, ten audit entries including the bootstrap event, and five migration records. No synthetic monitored services were copied into this database.

The existing host SQL Server databases were untouched. No external push or deployment occurred. The standalone Angular unit suite, hosted workflow and optional artifact packaging were not rerun in this local verification.

## Portfolio readiness — 26 December 2026

[Original Actions run](https://github.com/MeghanaBVSS/OpsPilot/actions/runs/51937331683) passed all three jobs on b9a411e. Node 20 runtime warnings prompted local updates to four Actions dependencies. The application toolchain remains .NET 10 and Node 22. The live README badge reflects the published branch. See [GitHub Actions](https://github.com/MeghanaBVSS/OpsPilot/actions/workflows/ci.yml) for commit-specific hosted results. Image packaging is optional.

The [seven audit findings](BUG_REPORT.md#portfolio-follow-up) now have corrections and regression coverage. The updated API and browser use the same local Copilot capability decision. Server role, lifecycle, health and destination checks remain authoritative. No schema changes were needed.

The isolated project supports an [optional recruiter walkthrough](README.md#optional-recruiter-demo). It uses synthetic service registrations, two dependency edges, an actual simulator failure and recovery, 33 log records and a persisted root cause analysis. Running the demo twice verified the same counts. Keep this workload separate from the regular stack.

See the [portfolio regression results](TEST_RESULTS.md#portfolio-regression-run) for the current 155 SQL-enabled backend tests, 17 frontend tests, browser checks and limitations. Earlier results and IDs in this file describe historical builds.

The regular Docker project was rebuilt with its existing volumes. The migration job exited successfully and all four long-running containers reported healthy. The [verification record](TEST_RESULTS.md#portfolio-regression-run) includes the regular browser checks and SQL-backed concurrent closure test. The [release page](https://github.com/MeghanaBVSS/OpsPilot/releases/tag/v1.0.0) records the final hosted workflow for the tagged commit. External AI requests remain disabled in Docker and no external provider was verified.
