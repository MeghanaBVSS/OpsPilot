# Explaining OpsPilot in an interview

[Functional evidence](FUNCTIONAL_AUDIT.md) · [Code, routes and tables](ARCHITECTURE.md) · [Results](TEST_RESULTS.md) · [Limitations](BUG_REPORT.md)

## A two-minute walkthrough

OpsPilot checks whether applications respond, records what happened and helps an operator decide what to investigate. In the audit, a test store depended on Checkout, which depended on Payments. Only Payments had an actual HTTP probe. Making it return 503 twice opened an incident. More failures increased the same alert's count. The browser updated live. An operator acknowledged the outage, investigated it and watched recovery. A healthy check resolved the incident and the operator closed it. We could still inspect the history in SQL.

There are three different questions. **Health** answers what the monitor saw. **Blast radius** answers which consumers could be affected. **Root cause analysis** ranks explanations supported by the available evidence. Store could be affected even though it had no independent measurement. Calling it Down would overstate the evidence.

## Follow one click through the stack

Take Edit service. Angular reads the ID from the route. ServiceForm loads the current DTO, which is a plain set of fields sent over HTTP. Editing the description changes browser state. Cancel navigates away. Save sends a PUT request with the form values. Nginx forwards it to ASP.NET Core. Authentication establishes the operator. Authorization requires the Admin policy. ServicesController calls MonitoredServiceManager. The repository uses EF Core to update SQL. A successful response lets Angular invalidate the shared service list and open the saved detail. In the audit, a separate API read confirmed the changed description.

This distinction matters for debugging. If no request leaves the browser, inspect validation and the click handler. A 400 suggests invalid input, 401 an unusable identity, 403 insufficient authority, 404 a missing or deliberately unavailable resource and 409 a conflict with current state. A 200 with a stale page suggests inspecting the returned DTO, filters, cache and rendering. Verify persistence with an independent read.

## Action guide

| User action | What happens internally | What to look for |
|---|---|---|
| Sign in | Login obtains CSRF material and submits credentials to AuthController. Identity checks the password and account. Sessions issues revocable session state and AccessTokens supplies a short-lived JWT. Angular obtains the profile. | Overview and role-appropriate menu. The password is never a dashboard input. |
| Reload or sign out | The in-memory access token can be replaced via refresh. Logout terminates the session. A revoked session fails later validation. | A reload can stay signed in. A revoked session returns to login. |
| Open navigation, change theme or expand details | Angular changes presentation state. Route guards check scope. Detail links can start new API queries. | Presentation changes need no incident write. Hiding a menu item alone would be insufficient protection. |
| Switch chart or activity period | Overview requests Workspace data and incident statistics. A metric selects chart values. A changed window changes the activity query. | Activity covers a period. Global incident totals need not equal the sum of visible buckets. |
| Register, disable or enable | ServicesController validates input through the manager. The worker checks active, eligible services with a probe URL. Toggle changes eligibility. | Pausing a failing service does not supply a healthy observation. |
| Open a notification | Live stores a bounded browser list. Opening an item marks it read and navigates to the linked record. | Reading a notification does not acknowledge an incident. |
| Search, sort or page incidents | Incidents binds filters to GET parameters. IncidentManager filters and projects query results. An operator opens detail by stable ID. | A displayed short number and a stored number can differ. See finding 1. |
| Open incident detail | IncidentDetails requests summary plus allowed timeline, alerts, transitions, correlation and optional analytics. Controllers redact fields according to scope. | A Viewer can lack sensitive data while still seeing the summary. |
| Assign or change status | A dialog collects team or notes. Confirm sends a PATCH. IncidentManager applies policy and state checks and records accepted actions. | Verify both current status and chronological history. |
| Create or rotate a service key | ServiceKeys generates a credential bound to the selected service. The full key is shown at creation. The server keeps a hash. Revocation makes it unusable. | Treat the key as a write credential. The audit excluded key-reveal screens. |
| Submit or inspect logs | ServiceKeyHandler authenticates a machine. LogManager validates the service and payload, stores a single record or batch and projects filtered pages. Expansion exposes detail and template. | A trace follows work across steps. Correlation identifies related entries. Neither proves causation. |
| Explore a dependency | Dependencies draws returned nodes and edges using Cytoscape. Selecting a service fetches blast radius. Fit graph adjusts the viewport. | The graph is read-only in this UI. API commands create edges. |
| Select a pattern or anomaly | ErrorAnalytics groups matching error events. AnomalyManager constructs time buckets and calls AnomalyDetector. Related links pass the service selection to incidents. | A changing rolling window can change the result without editing a log. |
| Run root cause analysis | RootCauseManager loads evidence through EvidenceReader, ranks candidates with RootCauseEngine and returns a saved or reused analysis. History requests earlier snapshots. | A 201 can indicate creation and 200 reuse. Inspect the factors and coverage. |
| Request AI help or a report | Copilot and Reports target protected endpoints. Where permitted, CopilotManager uses IncidentContextReader and application prompt and rendering rules. | Production denied these requests before a usable answer. Provider output remains unverified. |
| Open Chaos Lab | The workspace capability determines menu visibility. The API separately guards simulator commands. | This deployment refused direct API control. The audit operated the isolated simulator process separately. |
| Manage accounts or view audit | Accounts integrates with Identity for users and roles. Admin confirmation submits updates. SecurityAudit supplies paged records. Settings sends the operator's own password change. | A disabled synthetic account could no longer sign in. Audit entries and operational logs serve different purposes. |

## Why repeated failures create one alert

HealthMonitoringWorker schedules work. HttpHealthCheckExecutor measures a probe. Each HealthCheck records an individual result. The worker compares consecutive failures with the configured threshold and updates MonitoredService. IncidentProcessor handles outage and recovery effects. IncidentManager handles operator commands. A timeline preserves the order of actions even after current status changes.

| Observed step | Interpretation |
|---|---|
| Slow 200 around three seconds | Responsive but degraded |
| Healthy response, then first 503 | Failed measurement, threshold two still pending |
| Second consecutive 503 | Service Down, automatic incident and initial alert |
| Third and fourth 503 | Same outage, alert occurrence count rises to three |
| Recovery 200 | Operational service, resolved incident and alert |
| Operator closes | Terminal state retained for history |

Across all three outages there were five qualifying occurrences and three alert records. The reduction relative to one record per occurrence is (5 − 3) / 5 = 40%. This small controlled sample says nothing about production averages. The first failed check of each outage need not count as an alert.

### Lifecycle rules

The domain state machine permits Open → Acknowledged → Investigating. Investigation can move to Identified or Resolved. Identified can move to Monitoring, return to Investigating or resolve. Monitoring can return to Investigating or resolve. Resolved can move to Closed. Closed has no outgoing transitions. Assignment is separate from state. Acknowledgment means someone has accepted responsibility, identification means a cause has been proposed, and monitoring means the team is watching a remediation.

The state graph is one layer. Permissions and health conditions also apply. In the audit the operator could open Resolve, but an automatic incident still lacked an Operational measurement. The server rejected it. Automatic recovery is a separate processing path. The statistics query excludes Resolved and Closed from active totals, includes closed cases among resolved results and computes mean time to resolution from detection to resolution for records with a resolution time. Closure time would answer a different question.

## Graph algorithm by hand

**A → B means A depends on B.** The stored chain is Store → Checkout → Payments. Forward adjacency answers what a service needs. Reverse adjacency answers who needs it.

1. Put Payments into a Queue and a HashSet of seen IDs at depth zero.
2. Dequeue Payments. Its reverse neighbor is Checkout. Record the parent Payments, mark Checkout seen and enqueue at depth one.
3. Dequeue Checkout. Discover Store at depth two. Store has no additional consumers. The queue empties.
4. Follow parent pointers from Store to reconstruct Store → Checkout → Payments. Checkout is the sole direct impact. Store is the sole indirect impact. The failed service is excluded from both counts.

Breadth-first search processes shorter paths first, so the first discovery is a shortest path in number of edges. Marking on enqueue prevents double counts in a diamond or endless traversal in a cycle. Equal-length paths can have different valid parents. A disconnected component remains outside the impact set.

Depth-first search uses a stack of visits and neighbor positions. It follows a dependency chain before backtracking. A currently active node reached again signals a directed cycle. An already completed shared dependency can be harmless. Before adding A → B, check whether B can reach A. DependencyManager serializes relationship checks and insertion to reduce the risk of competing changes. The audit rejected Payments → Store because Store already reached Payments.

For V services and E edges, building the adjacency maps and full traversal cost O(V + E) time and O(V + E) storage. The search itself needs O(V) additional visited, queue or stack space. Returning every reconstructed path adds output cost proportional to all emitted path lengths. A long chain can make that quadratic. Loading projected graph data in sets avoids a database round trip for every neighbor. Exact SQL query counts were not profiled here.

## From raw messages to evidence

Two single Information messages plus a 33-entry batch produced 35 rows. The batch included eight historical Information messages and a burst of 24 Error and one Critical message with varying order numbers. A normalized template lets changing identifiers share a pattern. Filtering by the shared trace returned 33. Incident correlation selected 25 relevant entries.

AnomalyDetector uses observed windows. An Information message establishes telemetry for a window even if it contains zero errors. Silence is unknown. The detector needs at least three and at least half of the baseline windows populated. It calculates a nonnegative score using (recent − mean) divided by the greater of one and standard deviation. With eight observed zero-error windows and 25 new errors, the score is 25. The floor of one avoids division by zero. The volume and score thresholds both matter. This is a spike heuristic.

IncidentCorrelation and CorrelationScorer rank log relevance using service relationship, time distance, severity, repetition and shared identifiers. A direct incident-service match carries more weight than a distant dependency. This answers which evidence to read first.

RootCauseEngine answers a different question. It ranks candidate services. Default weights are timing 25, dependency 25, severity 20, anomaly 15, health 10 and correlation 5. Missing inputs reduce evidence coverage. Weak, tied or incomplete results can be inconclusive. The audited Payments result had 53.06 support and 100% coverage. That means all measured categories were available. It does not mean a 53.06% probability of causation or certainty of diagnosis. RootCauseWorker can save results independently of operator clicks.

Copilot is a subsequent explanation layer with its own permissions, context selection and provider restrictions. The deterministic analysis was usable while Copilot was unavailable. See [AI architecture](AI_ARCHITECTURE.md) for the intended provider path.

## Interview questions worth practicing

**Why use SignalR as well as REST?** Live events reduce the delay before the UI learns about a change. A fresh API read enforces permissions and returns current state. A bounded in-memory queue can lose notifications. A durable outbox and replay cursor would be options if delivery guarantees became a requirement.

**Why retain both checks and service status?** A single current row makes lists inexpensive to read. Individual checks explain latency, intermittent failure and the decision to open an incident.

**How do you prove a feature worked?** Show the user action, HTTP outcome, a second read or SQL record, and the visible result. For a rejected operation, confirm the reason and verify that the protected state remained intact.

**What would you improve first?** Make displayed incident IDs searchable, distinguish restricted values from missing values, label unknown telemetry correctly and expose safe capability information. Then add regression tests for each observed failure. These fixes preserve backend authority.

**What claims should you avoid?** Avoid claiming all dependency consumers failed, that an AI provider diagnosed this outage, that all controller successes establish full feature coverage, or that one browser session proves production reliability.
