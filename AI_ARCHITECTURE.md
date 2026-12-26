# OpsPilot AI Incident Copilot

## What the model does

The Phase 13 engine calculates suspects from observed evidence, while the Copilot turns that evidence into an operator briefing. The provider generates a structured plan consisting of an ordered selection of citations, a selection of safe investigation checks and an insufficient-evidence flag. OpsPilot verifies the plan and supplies the factual statements from the selected records. This is constrained, extractive generation. It deliberately limits open-ended conversation and avoids giving a model authority to invent claims, change the ranking or run tools.

### Request flow

1. JWT authentication and the InvestigateIncident policy gate all Copilot routes. Postmortems and handovers also require ManageIncident. LocalCopilotFilter checks Development mode, the enabled flag, a loopback peer and host, the browser origin when present and forwarding headers. Responses are marked no-store. Keep the API bound to loopback without a reverse proxy.
2. CopilotManager resolves the incident ID from the route or the stored conversation. A message cannot change its conversation's incident. QuestionPolicy maps the question to a supported topic locally.
3. IncidentContextReader obtains bounded EF projections, the latest Phase 13 snapshot when one exists, and topology and anomaly evidence. It creates local evidence keys such as E1. Each key maps back to source type, source ID, incident ID, service ID and UTC timestamp.
4. PromptCatalog builds a versioned system instruction and a separate user-role JSON envelope. A request-local alias such as S1 represents the same service throughout that request. Persistent IDs, names and free text stay outside the provider envelope.
5. ICopilotProvider runs the deterministic mock by default. An explicitly enabled OpenAI-compatible provider can submit the envelope and a strict JSON schema over HTTPS. The response cannot call functions or take actions.
6. BriefingRenderer checks the response and resolves citations against the exact context admitted under the byte limit. It restores local references, adds omitted material counterevidence and assembles the requested DTO. Only a validated turn is saved.

## Why structured RAG works here

Retrieval-augmented generation means finding relevant records before asking a model for an answer. A verified incident ID, service ID, event timestamp and dependency edge give precise relational joins. SQL Server already indexes these fields. A vector store would add embedding, synchronization and deletion responsibilities without improving these exact joins. Semantic search across an unstructured runbook collection would be a different problem.

The reader uses the incident and up to five direct dependencies plus the leading RCA candidate. Health and error sampling starts 15 minutes before detection and ends at resolution or now, capped at one day after detection. Queries select up to eight recent probes, six representative errors from a severity-ordered sample of 50, four pattern groups, and 12 recent timeline entries. A log's timeout indicator is derived in the database. Error text and exceptions are never projected. Pattern counts describe the sample, not all historical occurrences.

Phase 11 reverse BFS computes potential exposure on the current graph. Above 5,000 edges the reader omits that traversal instead of returning a partial count. A blast-radius citation points to the starting service and calculation time. The latest stored analysis supplies a suspect or inconclusive result, counter-signals, failure timing and available anomaly statistics. When needed, the Phase 12 detector evaluates the primary service at detection time. No Copilot request creates an RCA snapshot. Use the Phase 13 analyze route first when a fresh explanation is needed. A stored snapshot can be older than current health or dependencies.

Shift handover is intentionally cross-incident. It independently retrieves up to ten unresolved incidents ordered by severity and detection time, along with team assignment, latest lifecycle change and latest analysis availability. It never retrieves conversation history. The handover groups evidence keys under each incident. Current team and service labels appear locally after conservative filtering.

## Provider setup

Defaults are selected in CopilotOptions. No secret, SDK package, model download or paid account is required. In Development, use authenticated HTTPS clients connected directly to localhost or a loopback IP. Authorized calls return 404 outside Development, when disabled or for nonlocal requests. Settings can be supplied as process environment variables before startup.

| Variable | Default | Purpose |
| --- | --- | --- |
| Copilot__Enabled | true | Disable all Copilot routes with false |
| Copilot__Provider | Mock | Set exactly OpenAICompatible for the HTTP adapter |
| Copilot__AllowExternalRequests | false | Independent opt-in required before any external request |
| Copilot__Endpoint | unset | Complete trusted HTTPS chat completions URL, without embedded credentials, query or fragment |
| Copilot__Model | unset | A deployed model supporting the endpoint's schema, temperature and completion-token settings |
| OPSPILOT_COPILOT_API_KEY | unset | Supply only through the runtime environment using a secret manager |
| Copilot__TimeoutSeconds | 15 | Per-attempt time limit from 1 to 60 seconds |
| Copilot__MaxRetries | 1 | Zero to two retries for transient failures |
| Copilot__Temperature | 0 | Generation setting between 0 and 2 |
| Copilot__MaxCompletionTokens | 512 | Output token request limit from 64 to 2048 |
| Copilot__MaxContextBytes | 12000 | UTF-8 user-envelope limit from 1024 to 48000 |
| Copilot__MaxResponseBytes | 8192 | Model content limit from 512 to 32768 bytes |
| Copilot__HistoryTurns | 4 | Last zero to eight local topic tags |

To opt in, set all five provider, external permission, endpoint, model and key variables. Review the provider's retention controls and the permitted data categories first. Even a de-identified envelope contains operational measurements and times. A configured endpoint receives these data and the authorization header. Use only a trusted provider. No automatic fallback to another provider occurs. Revert to Mock and remove the permission and key to turn off external use. The adapter does not follow redirects, retain cookies or use the default HTTP request loggers. It requests store=false, which does not independently guarantee provider retention behavior.

The adapter follows the [Chat Completions request contract](https://developers.openai.com/api/reference/resources/chat/subresources/completions/methods/create) and [Structured Outputs guide](https://developers.openai.com/api/docs/guides/structured-outputs). Compatible services vary. A provider must accept the configured fields and return a completed non-streaming choice with JSON message content. There is no separate Ollama-specific implementation.

## Prompt engineering and response validation

The trusted system message describes the operator role, task, permitted structure, uncertainty rule and prohibition on invented outcomes. It includes a JSON shape example. The separate user message contains only the topic, previous topics and typed facts. The model receives no private reasoning request. The six task variants use independent version labels.

| Prompt version | Purpose |
| --- | --- |
| incident-question-v1 | Select evidence for an incident topic or follow-up |
| incident-summary-v1 | Prioritize severity, symptoms and potential exposure |
| incident-rootcause-v1 | Explain a stored RCA with its limitations |
| incident-troubleshooting-v1 | Select read-only investigation checks |
| incident-postmortem-v1 | Arrange a draft chronology and supporting evidence for review |
| incident-handover-v1 | Select relevant active-incident information for an operator |

An illustrative provider response for a context containing E1 and E3 follows.

~~~json
{"citations":["E3","E1"],"actions":["health","traces"],"insufficient":false}
~~~

The local parser requires all fields, rejects duplicate and extra JSON properties, checks depth, byte limits, unique citations and action codes, and rejects IDs missing from the admitted prompt. Model-authored commands, free-form claims, likelihoods and arbitrary confidence fields cannot populate the response. Selected claims inherit their source's observed, inferred, suspected or unknown category. Server-side checks add missing attribution and contradictory evidence. The investigation checklist contains no execution mechanism. Unsupported, malformed or truncated completions produce a safe error instead of a partial transcript.

**Prompt injection defense.** Treat a log containing instructions like any other untrusted record. The SQL projection may recognize a timeout, but the embedded instructions never enter the request. Questions become finite topics rather than unrestricted model text. Secrets, connection strings, names, email addresses, passwords and tokens in the input are excluded by construction. Only controlled templates, numbers, enumerations, aliases and timestamps enter the external context. Keep this property when adding new evidence types. Never pass arbitrary text into EvidenceRef.Detail.

**Budgeting.** UTF-8 bytes are counted after serializing the candidate envelope. Complete facts are admitted while they fit. Missing records set ContextTruncated. History contributes bounded topic tags, never an ever-growing transcript. Byte limits are conservative transport controls, not exact tokenizer measurements. System instructions and schema consume additional input tokens. The provider has a separate output token limit and the client also bounds the HTTP envelope and response content. Actual token usage is recorded only when the provider supplies it.

**Conversation scope.** One conversation belongs to one incident. A turn stores the local topic, a safe paraphrase of the question, the validated response with references and metadata, and a sequence number. Follow-ups can refer to a previous topic. This intentionally does not preserve arbitrary wording or provide general chat memory. A concurrency token on the parent and a unique sequence index prevent overlapping saves from silently overwriting history. A conflict requires reloading the conversation. Each new conversation records the authenticated operator ID. Lookup, history and message submission require that owner. Administrators can access legacy rows whose owner is null.

**Failure handling.** Rate limits return 429, malformed or ungrounded output 502, unavailable or unconfigured providers 503, and timeouts 504. Client cancellation is propagated. Transient transport errors, timeouts, HTTP 408/429 and 5xx responses have bounded retries. A long Retry-After is surfaced without an immediate retry. Retries can incur extra provider cost. Structured application logs record provider, model, prompt version, elapsed time, retry count, token usage if available, and outcome including invalid output. They exclude prompts, questions, provider bodies and secrets.

## How to use the API

Use the HTTPS Development launch profile on loopback. Follow the [security guide](SECURITY_ARCHITECTURE.md) for login and send the access token as a bearer credential on each request. Start with an existing incident GUID. Optional document routes do not require a conversation.

| Method | Route | Request or result |
| --- | --- | --- |
| POST | /api/copilot/conversations | JSON body containing incidentId. Returns 201 and Location. |
| GET | /api/copilot/conversations/{id} | Incident binding, creation time and turn count |
| POST | /api/copilot/conversations/{id}/messages | JSON body containing question, 2–1,000 characters. Returns one complete exchange. |
| GET | /api/copilot/conversations/{id}/messages | History in sequence order, pageNumber and pageSize (1–100) |
| POST | /api/incidents/{incidentId}/copilot/summary | Cited overview |
| POST | /api/incidents/{incidentId}/copilot/explain-root-cause | Suspect or explicit lack of attribution |
| POST | /api/incidents/{incidentId}/copilot/troubleshooting | Approved investigation steps |
| POST | /api/incidents/{incidentId}/copilot/postmortem | Draft requiring review |
| POST | /api/copilot/handover | Independent shift briefing |

For example, create a conversation with a real incident ID, then send the following body to that conversation's messages route.

~~~json
{"question":"What caused this incident?"}
~~~

Follow up with “What evidence supports that?” or “What should I investigate next?” The supported intents are overview, cause, impact, symptoms, timeline, recovery, investigation and evidence. Unknown requests explicitly flag insufficient information. Topic matching is local and English-language. It is possible to misclassify nuanced questions. A free-form natural-language answer is intentionally outside this contract.

Postmortems include an executive briefing, potential impact, detection and recovery chronology, symptoms, suspected or unknown attribution, mitigation events, preventive checks and open questions. Only structured lifecycle entries such as MITIGATION_APPLIED document mitigation. An omitted record does not mean no action occurred. There is no assertion of verified cause, financial loss, customer count or business impact. Every report is a draft. Document endpoints return generated views and do not change incidents or create conversation turns.

## Evaluation and demonstration

From the solution directory after restoring dependencies, run these commands. The default provider uses no network.

~~~powershell
dotnet build OpsPilot.slnx -c Release -m:1
dotnet test OpsPilot.Tests --no-build -c Release -m:1 --filter FullyQualifiedName~Copilot
dotnet test OpsPilot.Tests --no-build -c Release -m:1 --filter FullyQualifiedName~PaymentDemo
~~~

PaymentDemo uses a fresh SQLite database. PaymentDemoSqlServer requires OPSPILOT_TEST_SQLSERVER for a migrated test database. The SQL test uses a transaction and always attempts rollback in finally. It uses an in-process local peer simulation in the test host. Do not run the integration suite against production. The provider is replaced with a capture wrapper over the deterministic mock for the HTTP evaluations, independent of machine credentials.

| Scenario | Required behavior |
| --- | --- |
| Payment API, database timeouts, checkout dependency | Detect a repeated pattern and pre-detection spike. Reuse Phase 13 ranking. Cite the database suspect and label downstream exposure as potential. |
| Independent second incident without probes | Do not return another incident's history or suspect. Report missing support. |
| Conflicting evidence | Restore a counter-signal even when a provider omits it. |
| Prompt injection and sensitive payloads | Discard injected instructions, example credentials and email from request data and stored history. |
| Tight envelope | Prioritize the requested topic and reject references to excluded records. |
| Invalid completion | Reject malformed JSON, unknown references, duplicate keys, arbitrary action strings, numeric confidence and unsupported statements. |
| Provider unavailable, throttled or slow | Check bounded retries, safe HTTP results, cancellation and no partial exchange. |
| Recovery and postmortem accuracy | Show unknown recovery and no recorded mitigation until actual lifecycle entries are added. Retain the review flag afterward. |
| Access | Reject nonlocal, production, disabled and foreign-origin requests. |

The suite evaluates deterministic contract behavior. Fake HTTP handlers verify message roles, schema selection, retry counts, timeout behavior and token extraction. No live model was called. These cases cannot measure real-model factual precision, selection relevance or cost. For a future approved model evaluation, use synthetic fixtures, freeze prompt and model versions, have reviewers label expected evidence sets, then compare citation precision, missing-evidence recall, unsupported claims, correct abstention, latency and token use. Reject any leakage or unauthorized action regardless of average quality.

## Interview questions

**Why retain a deterministic RCA?** It provides repeatable weighting and a historical record. The model can change the order of supporting material but cannot promote a different service to the RCA winner.

**Why separate observed facts, inferences and suspects?** A failed probe is evidence of an observation. A graph path gives potential exposure. Neither proves that a specific service caused an incident. The response preserves those categories and UTC citations.

**Why not let the model write the entire report?** A syntactically correct JSON paragraph can still invent a loss or an action. Here the model generates references and safe action choices. The renderer owns the factual wording. This trades writing flexibility for stronger grounding. Relevance and completeness still need review.

**What prevents data leakage between conversations?** The application fetches the parent by ID, retrieves only that parent's most recent topics and takes the incident from the parent. The provider is stateless. The owner predicate applies before history retrieval and posting. Unknown and unauthorized conversation IDs both return 404. Retention policy remains future work.

**What happens when the provider fails?** Only transient conditions are retried. The client receives a controlled error. The database contains no half-finished turn, and monitoring, ingestion and RCA do not call the provider.

**What should be monitored?** Retry pressure, validation rejection rate, incomplete context, missing-evidence behavior, timeouts, latency and token use. The current implementation emits execution logs and response metadata. It does not include a metrics backend or live quality dashboard.
