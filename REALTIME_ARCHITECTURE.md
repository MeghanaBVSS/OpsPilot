# OpsPilot real-time monitoring

## How an incident reaches the browser

SignalR gives ASP.NET Core a way to call a named client handler over a persistent connection. Angular negotiates with the server and opens a secure WebSocket. This keeps a two-way channel open between the browser and API. OpsPilot uses it for server push. The hub exposes no commands for changing services, joining groups or broadcasting messages.

Polling the dashboard every few seconds would send queries even while nothing changed. Here the monitoring worker still probes services on schedule because those probes measure health. A browser waits for a change signal and then reads the affected views over authenticated HTTP. This separation lets the existing API enforce permissions, calculate aggregates and apply filters in one place.

1. The health worker records a check. Its existing threshold logic determines the observed status. The incident processor opens or resolves incidents and updates deduplicated alerts and timelines.
2. Infrastructure's OperationChanges reads original and current EF values before the asynchronous save accepts changes. OpsPilotDbContext hands immutable events to the application interface IOperationsPublisher only after the normal implicit transaction succeeds. Failed writes produce no notifications. Publish errors are logged without payloads and leave the committed result intact.
3. The API's OperationsQueue buffers up to 4,096 events in memory. OperationsFeed drains up to 512 every 300 ms. A slow recipient cannot block the monitoring worker. When there is error activity and at least one subscriber, the existing anomaly detector assesses the default window. The feed compares active services with its previous assessment to limit repeated notices. Detection runs on new errors, so expiration of a time window alone does not generate an event.
4. The feed checks subscriber sessions and sends permitted batches through the typed Operations client method. A successful simulator command produces a separate mode event. Only the next actual probe can change observed health.
5. Angular's shell owns a Live instance. It remembers 2,048 event IDs, batches changes for 450 ms and combines repeated changes by type, service and incident. Each matching view issues at most one refresh per batch. A query already in flight gets one trailing refresh. Signals update the rendered values, while RxJS switches away from obsolete filters and destroys subscriptions with each view.

## Contract and access

POST `/api/hubs/operations/negotiate?negotiateVersion=1` establishes the connection parameters. The browser then upgrades at `wss://localhost:7014/api/hubs/operations`. The client uses WebSockets only. Reverse proxies must support upgrades.

The JSON envelope has eventId, occurredAt (UTC), type and optional serviceId, incidentId, resourceId, status, severity and count. Resource IDs identify checks, alerts or analysis snapshots. No log text, health URL, account name, assignment value, prompt, conversation, password or key belongs in an event.

| Minimum audience | Events |
| --- | --- |
| Authenticated dashboard reader | HealthCheckCompleted, ServiceHealthChanged, ServiceChanged, IncidentCreated, IncidentStatusChanged, IncidentResolved |
| Operations policy | IncidentAssigned, AlertCreated, AlertOccurrenceUpdated, ErrorActivity, AnomalyDetected, RootCauseCompleted |
| Local development administrator with simulator enabled | SimulatorModeChanged |

The current read model is shared across services. The hub derives audiences from server policies and connection metadata. It keeps connection IDs on the server and has no client-controlled subscriptions. HTTP still authorizes every detail read. A future per-service or tenant ACL would also require recipient filtering before sending identifiers. Private Copilot conversations stay outside this feed.

Negotiation uses the normal bearer header. Browser WebSocket APIs require SignalR to transmit the short-lived access token in the upgrade query. The JWT handler accepts that parameter only for the HTTPS hub upgrade. The hub checks the exact allowed browser origin. API request diagnostics are filtered and the Angular SignalR logger is disabled. In deployment, suppress query strings in proxy, tracing and access logs too. Never share a captured WebSocket URL. See Microsoft's [authentication guidance](https://learn.microsoft.com/en-us/aspnet/core/signalr/authn-and-authz?view=aspnetcore-10.0) and [logging precautions](https://learn.microsoft.com/en-us/aspnet/core/signalr/security?view=aspnetcore-10.0).

JWT expiration closes the connection. The feed validates expiry, session ownership, revocation, active account, lockout and security stamp in a batch before delivery and about every ten seconds while idle. A failed validation query prevents delivery. Renewal uses the existing in-memory token and secure refresh cookie flow. Logout removes handlers, cancels timers, clears pending events and notices, and stops the connection.

## Delivery and recovery

This is best-effort, process-local delivery. There is no durable replay, ordering across workers or exactly-once guarantee. Overflow discards oldest events. Disconnects, process restarts, failed sends or a crash between commit and enqueue can lose hints. Explicit or ambient outer transactions are skipped because their owner may still roll back. Synchronous saves, bulk SQL and external writers bypass the hook. No schema change was needed. A transactional outbox would be justified if a downstream action had to survive crashes. Multi-instance deployment would also need shared distribution.

The indicator reports Connecting, Connected, Reconnecting or Disconnected. SignalR retries immediately and after 2, 5 and 10 seconds, then the client retries with increasing delays capped at 30 seconds. Both initial connection and reconnection trigger REST reads for the mounted live views. This also covers changes made during negotiation. A dropped event on an otherwise healthy connection can leave a view stale until the next relevant update or manual refresh.

The bell keeps up to 40 recent notices in the current signed-in tab, replacing the previous notice of the same kind for the same route. Checks and recurring alert counts update charts and tables silently. Read state is local and clears on reload or logout. Reconnection never invents missing notifications. Graph status changes update Cytoscape data in place. Layout is rebuilt for topology changes. A dependency path indicates potential impact and does not establish an observed outage.

## Two-tab demonstration

Use the [local startup guide](FRONTEND_ARCHITECTURE.md) and an isolated development database with a synthetic active Payment API monitoring http://localhost:17001/health. Enable the simulator for the development API only. Changing its mode affects every service pointing to that simulator.

1. Sign in at [OpsPilot](https://localhost:4200/login). Open Overview and wait for Connected.
2. Open [Chaos Lab](https://localhost:4200/chaos) in a second tab. Confirm the healthy baseline, select Down and confirm.
3. Allow the check interval and configured failure threshold to elapse. Watch the health counts and open the new incident in Overview. Leave it open through another failed check to see the alert count increase.
4. Restore Healthy in Chaos Lab. Watch the incident resolve and its timeline grow. Inspect the bell and mark the notices read.

## Verification on 2026-12-25

- The pre-change baseline passed the backend build and 133 default tests. Six SQL integration cases were gated. Angular built and all six baseline tests passed.
- The updated .NET 10 Release build passed with zero warnings and errors. All 142 tests passed with SQL Server enabled. OperationsTests covers negotiation, anonymous and disabled accounts, origin rejection, audience classification, JSON shape, duplicate saves, rollback, persistence failure and a failing publisher.
- Angular production compilation succeeded. All ten Vitest cases passed. The new live.spec.ts covers batch delivery, deduplication, subscriptions, reconnect resynchronization, logout and display identifiers.
- Chrome connected two authenticated tabs with certificate verification enabled. A forced WebSocket close led to a new connection and an HTTP statistics response. The demo confirmed seven hub event kinds, the dashboard failure count, automatic incident creation, increasing occurrence count, automatic resolution, timeline growth and marking notices read. A page marker survived throughout. The simulator was restored to healthy.
- To rerun the browser scenario, prepare an isolated demo with a healthy synthetic Payment API, no other down services and a short check interval. Supply Security__AdminEmail and Security__AdminPassword via the existing protected development environment. Run `node e2e/live.mjs --isolated-demo` from OpsPilot.Web. This intentionally creates synthetic check and incident history. Keep the normal operational database separate.
- The browser run exercised an administrator. Role classification and inactive-account rejection were checked by automated backend tests. Long-running token expiry, sustained load, multi-server deployment, graph viewport behavior and every role in a live browser were outside this demonstration.

## Interview questions

**Why send identifiers and then query again?** A change can affect many derived values. One authorized snapshot gives the correct counts, joins and page order even after a missed or duplicate message.

**What is the distinction between WebSocket and SignalR?** WebSocket carries frames over a persistent connection. SignalR provides the protocol for invoking named handlers, serialization, connection management and reconnect callbacks.

**What makes this event-driven?** The writer announces a committed change without knowing which screens exist. Consumers independently decide when their data needs to be read again.

**Why capture before saving but publish afterwards?** EF accepts the new state on success. Capturing early preserves the old values for comparison. Waiting for commit avoids displaying a change that later fails.

**What protects the dashboard during a burst?** The bounded channel limits server memory, batching limits HTTP request frequency and each live query coalesces concurrent refresh requests. Aggregate reads can still become costly at large fan-out.

**How do you handle lost connectivity?** Keep the last rendered data and show the connection state. Renew authentication as needed, reconnect and read authoritative snapshots. The event stream alone cannot reconstruct history.
