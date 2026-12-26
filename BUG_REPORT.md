# OpsPilot | Reproducible findings

Numbers marked `local` refer to the private [audit capture index](TEST_RESULTS.md#screenshot-index). Only selected synthetic views are public.

26 December 2026 · [Evidence and scope](TEST_RESULTS.md). This section records the original audit before corrections. Priorities reflect operational confusion and frequency. Suggested fixes are design recommendations. Regression checks describe future acceptance criteria.

## Portfolio follow-up

The reproductions below describe the original release. See [current verification](TEST_RESULTS.md#portfolio-regression-run) for the local follow-up.

| Finding | Correction | Regression coverage |
|---|---|---|
| 1 | Match the eight displayed hex digits at offset 13 before paging. Retain title and full-number matching and return collisions. | IncidentSearchTests plus browser search against SQL Server |
| 2 | Render restricted ownership for summaries while retaining the redacted server DTO. | portfolio.spec.ts checks three ownership states and smoke.mjs checks a Viewer |
| 3 | Distinguish missing observations and insufficient history from measured baseline and spikes. | Four assessments in Vitest and an unprobed service in Chrome |
| 4 | Offer Assign only for active incidents with management scope. Reload after a conflict. | Role and status matrix, browser checks and a SQL-backed concurrent closure test with one winning writer |
| 5 | Require measured Operational status for automatic Resolve and explain the monitoring condition. Keep the server's independent conflict check. | Automatic, manual and unknown health cases, live investigation during failure and successful SQL-backed manual resolution |
| 6 | Derive workspace provider availability from the same local request predicate as the resource filter. Gate navigation, deep links, generation actions and conversation reads. | CopilotApiTests exercises direct, disabled, forwarded, remote and production contexts. Smoke checks production controls. |
| 7 | Guard account submission and validate form fields, window bounds, chronological dates and optional HTTP probe syntax. | Invalid-input browser scenarios and URL unit cases |

## 1 · Medium · Searching by the number on screen loses the incident

Open Incidents and copy the short identifier from a row. Enter **INC-5F9AA5F0** into Search incidents. Expected one matching audit row. Actual zero. Enter the full stored incident number or just **5F9AA5F0** and the row appears. Compare short ID (local 77) and fragment (local 78).

In core/live.ts, shortIncident removes the date and reduces the hexadecimal part to eight characters. shared/operations.ts shows the formatted result. IncidentManager.GetAllAsync searches stored title and incident number with Contains. The short string is no longer contiguous in the stored number.

Recognize the specific short format, match its prefix against the correct stored segment and keep existing title and full-number search. Return every match when prefixes collide. Test case variations, a shared prefix, full ID and unrelated text.

## 2 · Medium · Viewer sees an assigned incident as unassigned

Open the same INC-5F9AA5F0 detail under Viewer and Engineer. The Viewer rendering (local 65) indicates Unassigned while Engineer (local 65) shows Audit Ops. An operator could incorrectly conclude that no team owns the response.

IncidentsController.Summarize removes sensitive fields including assigned team. features/incidents.ts substitutes Unassigned for a missing value. Hide the ownership line for restricted summaries or render Restricted. Keep the server projection intact. Test assigned, genuinely unassigned and intentionally hidden values separately.

## 3 · Medium · Missing observations receive a Baseline badge

Choose Audit26-a787d9 Checkout in Anomalies. Observed screen (local 79) labels it Baseline, shows dashes for the measurements and says error frequency is unknown. The service has no recent telemetry. The badge implies a comparison that could not be made.

AnomalyDetector returns false with null statistics for insufficient data. features/patterns.ts collapses the result into Anomaly or Baseline. Check for an unavailable assessment before checking the Boolean. Test absent recent data, sparse history, measured zero and a confirmed spike.

## 4 · Medium · Closed incident still offers Assign

With Administrator, open a Closed incident, click Assign, enter Audit Team and confirm. The UI offers the action (local 70). PATCH assign returns 409 because only active incidents can be assigned. The rule in IncidentManager prevented an invalid write.

Combine management permissions with current incident eligibility. Refresh if a concurrent close produces 409. Test Open, Resolved and Closed with a manager and an engineer.

## 5 · Low · Resolve can be offered when the health rule forbids it

During an automatic HTTP 500 incident, acknowledge and investigate, pause the probe while status is still unhealthy, then submit adequate resolution notes. The dialog (local 31) accepted input. The request returned 409. Pausing checks did not establish recovery.

IncidentStateMachine allows Investigating → Resolved. IncidentManager.ResolveAsync also requires Operational for an automatic incident. Explain this condition beside the action, preferably with server-provided eligibility. Retain the server guard. Repeat with healthy evidence and cover automatic recovery racing with a human action. No successful manual resolve was observed.

## 6 · Medium · Restricted AI entry points look available

In this Docker deployment, select an incident and try Summary, Explain Root Cause, Troubleshooting, New conversation or Send. Try generating a postmortem and handover. Browser requests returned 404, with generic resource feedback. Copilot (local 52) · Postmortem (local 53) · Handover (local 53).

The local-only API filter is intentional. A safe capability flag like the Chaos navigation flag could suppress unavailable controls or explain the environment constraint without exposing server internals. Keep all existing server restrictions. Confirm both a disabled production experience and a permitted local mock experience before claiming end-to-end AI support.

## 7 · Low · Form errors can reach the server unnecessarily

| Steps | Actual | Recommended regression |
|---|---|---|
| Users → Create user → Save blank | 400 with generic feedback (local 58) | Require name, email, password and appropriate role input for creation. Show field errors. Preserve edit semantics. |
| Set anomaly minutes to zero | Request rejected 400 (local 46) | Delay query until positive and within allowed range |
| Enter log start later than end | 400 (local 74) | Explain the range locally and suppress invalid request |
| Enter invalid address, fix only numeric values | Save enabled. Earlier invalid range state (local 85) | Validate URL shape locally. Keep server destination controls. This exact malformed form was cancelled, so acceptance was not established. |

## Contract and portability observations

- Unknown service returned 404 while its keys endpoint returned 200 and an empty list. Confirm the intended collection contract before classifying this as a defect. Missing service (local 55).
- Chaos uses fixed localhost text and equality checks. This is a portability concern for alternate development networks. Its controls were intentionally disabled here.
- The initial direct bearer 401 and the first overlay timeout were test interruptions. A new authenticated run reached the business rule and both overlays closed on retry. Neither interruption establishes a product defect.
- No distinct assignment notification was captured for a same-team assignment. Repeat with a genuinely different team in an isolated dataset before diagnosing a delivery problem.
