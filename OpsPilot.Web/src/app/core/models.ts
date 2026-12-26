export type Role = 'Viewer' | 'Engineer' | 'IncidentManager' | 'Administrator';
export interface Account {
  id: string;
  displayName: string;
  email: string;
  roles: Role[];
  isActive: boolean;
  createdAt: string;
  updatedAt: string;
  lockoutEnd: string | null;
}
export interface Access {
  accessToken: string;
  sessionId: string;
  expiresAt: string;
}
export interface Info {
  simulatorProbe?: string | null;
  environment: string;
  chaos: boolean;
  provider: string | null;
}
export interface Audit {
  createdAt: string;
  action: string;
  actorId: string | null;
  resourceId: string | null;
  statusCode: number;
  traceId: string;
}
export interface Key {
  id: string;
  label: string;
  serviceId: string;
  createdAt: string;
  expiresAt: string;
  revokedAt: string | null;
}
export interface Page<T> {
  items: T[];
  totalCount: number;
  pageNumber: number;
  pageSize: number;
  totalPages: number;
}
export const statuses = ['Operational', 'Degraded', 'Down', 'Unknown', 'Maintenance'] as const;
export const types = [
  'WebApplication',
  'RestApi',
  'Database',
  'Microservice',
  'BackgroundWorker',
  'MessageQueue',
  'ExternalService',
] as const;
export const severities = ['Critical', 'High', 'Medium', 'Low'] as const;
export const phases = [
  'Open',
  'Acknowledged',
  'Investigating',
  'Identified',
  'Monitoring',
  'Resolved',
  'Closed',
] as const;
export const levels = ['Trace', 'Debug', 'Information', 'Warning', 'Error', 'Critical'] as const;
export type Health = (typeof statuses)[number];
export type Phase = (typeof phases)[number];
export type Severity = (typeof severities)[number];
export interface NodeInfo {
  id: string;
  name: string;
  environment: string;
  serviceType: (typeof types)[number];
  isActive: boolean;
  lastCheckedAt: string | null;
}
export interface Service extends NodeInfo {
  status: Health;
  ownerTeam: string | null;
  healthCheckUrl: string | null;
  description: string | null;
  checkIntervalSeconds: number;
  timeoutSeconds: number;
  failureThreshold: number;
  createdAt: string;
  lastStatusChangedAt: string | null;
}
export interface Probe {
  serviceId: string;
  checkedAt: string;
  responseTimeMs: number;
  status: Health;
  httpStatusCode: number | null;
}
export interface Incident {
  id: string;
  incidentNumber: string;
  serviceName: string;
  serviceId: string;
  title: string;
  description: string | null;
  severity: Severity;
  status: Phase;
  isAutomaticallyCreated: boolean;
  assignedTeam: string | null;
  detectedAt: string;
  resolvedAt: string | null;
  resolutionNotes: string | null;
  alertCount: number;
}
export interface EventRow {
  id: string;
  eventType: string;
  description: string;
  occurredAt: string;
}
export interface AlertRow {
  id: string;
  title: string;
  severity: Severity;
  status: string;
  occurrenceCount: number;
  lastOccurredAt: string;
}
export interface Stats {
  totalIncidents: number;
  activeIncidents: number;
  resolvedIncidents: number;
  alertReductionPercentage: number;
  totalAlertOccurrences: number;
  uniqueAlerts: number;
  averageResolutionTimeMinutes: number;
}
export interface Activity {
  intervalMinutes: number;
  points: { from: string; responseMs: number | null; errors: number; incidents: number }[];
  severity: Partial<Record<Severity, number>>;
}
export interface Log {
  id: string;
  serviceId: string;
  serviceName: string;
  level: (typeof levels)[number];
  loggedAt: string;
  message: string;
  source: string | null;
  traceId: string | null;
  correlationId: string | null;
  exception: string | null;
  stackTrace: string | null;
  metadataJson: string | null;
}
export interface GraphNode extends NodeInfo {
  observedStatus: Health;
}
export interface Graph {
  nodes: GraphNode[];
  edges: { id: string; serviceId: string; dependsOnServiceId: string; isCritical: boolean }[];
  hasCycle: boolean;
}
export interface Radius {
  failedService: GraphNode;
  directImpactCount: number;
  indirectImpactCount: number;
  maxDepth: number;
  potentiallyImpactedServices: { service: GraphNode; depth: number; shortestDependencyPath: string[] }[];
}
export interface Pattern {
  patternId: string;
  serviceId: string;
  serviceName: string;
  occurrences: number;
  firstSeen: string;
  lastSeen: string;
  severity: string;
  representativeLogId: string;
}
export interface Assessment {
  isAnomaly: boolean;
  observed: number | null;
  expected: number | null;
  score: number | null;
  explanation: string;
}
export interface Anomaly {
  serviceId: string;
  serviceName: string;
  from: string;
  to: string;
  baseline: (number | null)[];
  assessment: Assessment;
}
export interface Ranked {
  observed: { logId: string; loggedAt: string; level: string; service: { name: string } };
  relation: string;
  relevanceScore: number;
  explanation: string;
}
export interface Evidence {
  logs: Page<Ranked>;
  patterns: Page<{ patternId: string; occurrences: number; explanation: string }>;
  interpretation: string;
}
export interface Candidate {
  service: { id: string; name: string };
  relation: string | null;
  explanation: string;
  score: {
    total: number;
    coveragePercent: number;
    factors: {
      factor: string;
      value: number | null;
      weight: number;
      contribution: number;
      explanation: string;
    }[];
  };
  impact: { serviceId: string; depth: number; shortestPath: string[]; observedFailure: boolean }[];
  anomaly: Assessment;
  patterns: { patternId: string; occurrences: number }[];
  correlatedLogs: Ranked[];
  contradictions: string[];
  missingEvidence: string[];
  firstFailure: { at: string; status: Health } | null;
}
export interface Analysis {
  analysisId: string;
  analyzedAt: string;
  evidenceCutoff: string;
  algorithmVersion: string;
  evidence: { services: { id: string; name: string }[] };
  findings: {
    inconclusive: boolean;
    summary: string;
    candidates: Candidate[];
    investigationSteps: string[];
    limitations: string[];
  };
}
export interface Snapshot {
  analysisId: string;
  analyzedAt: string;
  summary: string;
  evidenceScore: number | null;
}
export interface Conversation {
  id: string;
  incidentId: string;
  createdAt: string;
  turnCount: number;
}
export interface Briefing {
  answer: string;
  observedFacts: string[];
  inferences: string[];
  suspectedCauses: string[];
  supportingEvidence: {
    incidentId?: string | null;
    key: string;
    kind: string;
    classification: string;
    detail: string;
    at: string;
    serviceName: string | null;
  }[];
  investigationSteps: string[];
  missingInformation: string[];
  limitations: string[];
  generation: { provider: string; model: string; generatedAt: string; durationMs: number };
  postmortem: {
    executiveSummary: string;
    impact: string;
    timeline: string[];
    symptoms: string[];
    causeAssessment: string;
    recordedMitigations: string[];
    recovery: string;
    preventiveRecommendations: string[];
    outstandingItems: string[];
  } | null;
  handover:
    | {
        incidentId: string;
        severity: Severity;
        status: Phase;
        assignedTeam: string | null;
        outstandingIssue: string;
        nextAction: string;
      }[]
    | null;
}
export interface Turn {
  conversationId: string;
  id: string;
  question: string;
  response: Briefing;
  sequence: number;
  createdAt: string;
}
export type Mode = 'healthy' | 'down' | 'slow' | 'error';
