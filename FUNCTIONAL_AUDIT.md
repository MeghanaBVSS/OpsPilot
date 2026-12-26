# OpsPilot | Functional audit

> Historical baseline from the first release. The [correction matrix](BUG_REPORT.md#portfolio-follow-up) and [regression results](TEST_RESULTS.md#portfolio-regression-run) supersede the findings for the updated source.

Numbers marked `local` refer to the private [audit capture index](TEST_RESULTS.md#screenshot-index). Only selected synthetic views are public.

**26 December 2026 · [Running Docker site](https://127.0.0.1:8443/overview) · Mixed result**

A simulated payment failure reached the browser as a live incident. Repeated failures updated one alert. An operator investigated it, the monitor detected recovery, and the operator closed it. SQL retained that sequence. The principal demo risks are a broken search by displayed ID, misleading assignment and anomaly labels, and visible AI actions that cannot complete in this deployment.

[Tests and screenshot index](TEST_RESULTS.md) · [Bug reproductions](BUG_REPORT.md) · [How actions work](PROJECT_EXPLANATION.md) · [Architecture and endpoint inventory](ARCHITECTURE.md)

## What the labels mean

**Working** means the stated path produced an observable expected outcome. **Partial** means only part of the flow worked or the UI disagreed with the server. **Broken** means a specific observed behavior contradicted expected use. **Unimplemented** identifies a missing surface in the inspected application. **Untested** covers blocked, unsafe or unobserved outcomes. A deployment restriction can work correctly while the underlying feature remains untested.

## Page and control audit

Feature filenames below are relative to OpsPilot.Web/src/app/features. The table covers all 21 named page patterns including direct links, guarded pages and nested forms. Tests sampled combinations of values and states. Seeing a control is insufficient to establish its success.

| View and component | Controls and behavior checked | Result and evidence |
|---|---|---|
| /login · login.ts Login | Blank submit, rejected sign-in, valid administrator and role accounts, refresh, logout, disabled user and revoked session | Working. Denial (local 02) and return to login (local 86) |
| Shared Shell · layout/shell.ts | Brand link, navigation, collapse and restore, light/dark theme, bell empty and populated, notification navigation and read state, profile, settings, sign out, Escape and overlays, mobile menu | Working on retry. Mobile (local 35) and reconnected (local 69) |
| /overview · overview.ts Overview | Empty state, four activity windows, three metrics, refresh, View all, All incidents and Investigate links | Working for rendered charts and navigation. Before (local 03) and [after](screenshots/76-final-overview.png) |
| /services · services.ts Services | Empty table, search Payments, environment Development, health Operational, status sort and detail link | Working. Filtered result (local 16) |
| /services/new · ServiceForm | Name, type, team, environment, health URL, interval, timeout, threshold, cancel and save | Partial. Valid create persisted, numeric constraints enforced, invalid URL text could enable Save. Registration (local 09) |
| /services/:id/edit · ServiceForm | Pre-population, description change, save and navigation | Working. API confirmed edit. Form (local 11) |
| /services/:id · ServiceDetails | Refresh, disable cancel/confirm, enable, history, latency, incident, graph and log links, create/rotate/revoke keys and dismiss secret, unknown ID | Working for normal path. Unknown service key list ambiguous. History (local 71) and revoked keys (local 15) |
| /incidents · incidents.ts Incidents | Refresh, title, team, severity, status, service, dates, sort by severity/status/title, detail and service links | Partial. Displayed number search broken. Zero hits (local 77) and fragment match (local 78) |
| /incidents/:id · IncidentDetails | Assign, acknowledge, investigate, identify, monitor, resolve dialog, close, timeline, alerts, evidence, RCA, Copilot and report links, unknown ID | Partial. Automated recovery worked, manual success untested. Invalid actions offered and denied. Closed (local 29) and evidence (local 39) |
| /logs · logs.ts Logs | Refresh, message, service, level, source, trace, correlation, dates, sort, previous/next, expand log, template, empty results | Working for valid inputs. Invalid range reached server. Expanded (local 42) and Critical (local 84) |
| /dependencies · dependencies.ts Dependencies | Search, inspect service, Fit graph, impact paths, detail link | Working for tested chain. Mutations via API only. [Graph](screenshots/17-graph.png) and blast radius (local 72) |
| /patterns · patterns.ts Patterns | Switch service, three windows, Critical/Error severity, normalized pattern, related incidents | Working for seeded events. [Pattern](screenshots/44-patterns.png) |
| /anomalies · Anomalies | Service picker, 0 and 15 minute inputs, incident link, uninstrumented service | Partial. Spike detected during outage. Missing observations shown as Baseline. No telemetry (local 79) |
| /rca · rca.ts Rca | Incident picker, run twice, history selection, deep link | Working. Ranking (local 49) and saved snapshot (local 50) |
| /copilot · copilot.ts Copilot and Answer | Select incident, history load, summary, explanation, troubleshooting, new conversation, three suggested prompts, Send and retry | Partial. UI opened, protected requests returned 404. Successful answer and thread operations untested. Denial (local 52) |
| /postmortems · Reports | Choose incident and generate | Untested generation. Deployment gate observed. Report (local 53) |
| /handover · Reports | Generate shift handover | Untested generation. Same restriction. Handover (local 53) |
| /chaos · chaos.ts Chaos | Hidden navigation, direct route, refresh, simulation GET and POST | Production guard working. Interactive mode switches unavailable. Restricted (local 54) |
| /users · admin.ts Users | Create, blank save, name/email/password and roles, manage, unlock checkbox, cancel confirmation, deactivate and confirm | Partial. Successful writes and denied disabled login. Empty submission reached server. No real lockout recovery tested. Manage (local 59) |
| /audit · Audit | Refresh and next/previous, restricted API checks | Working. Page two (local 62) |
| /settings · Settings | Profile, current and new password, empty button state, synthetic Viewer change and re-login | Working. Settings (local 63) |
| /forbidden · login.ts Forbidden | Viewer direct navigation to logs, forbidden page, unknown route fallback | Working. Denied (local 66) |

## Implementation gaps and fixed values

- **Unimplemented in Angular** — no graph edge editor, raw log ingestion form, standalone alert administration, service deletion control or manual incident creation screen was found. Logs enter through the API. Alerts live under incidents. Service and edge deletion exist on the API and were deliberately skipped.
- **Environment-specific** — chaos.ts embeds localhost:17001 in the subtitle, link and equality test. The Docker probe uses simulator:17001. ServiceForm prefers workspace simulatorProbe and has localhost fallbacks. Its initial Development, RestApi, 30-second interval, five-second timeout and threshold three are form defaults. The audit overrode the interval and threshold.
- **Evidence versus simulation** — the test records were deliberately synthetic. Chart data changed after ingestion and probes. Their backing requests succeeded. Fixed chart labels, suggested questions and severity options are UI configuration. The mock provider is a simulation option. No assistant response was established here.
- **Untested** — every possible filter permutation, high-cardinality pagination, complex or cyclic legacy graphs, successful manual resolution, real external AI, deletion, competing writers, full keyboard and screen reader behavior, and exhaustive security testing. No application fixes were applied.

## Safe review path

Open Overview → Services → Audit26-a787d9 Payments → Open graph. Inspect Checkout and Store. Then open the Closed incident and compare its timeline, alerts and saved RCA. Widen the log date range to include the audit period. A rolling anomaly window can return to normal after the burst ages out. Historical screenshots preserve the original observations. Avoid generating new outages for this review.
