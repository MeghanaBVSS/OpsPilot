import { computed, DestroyRef, inject, Injectable, InjectionToken, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { HubConnectionBuilder, HttpTransportType, LogLevel } from '@microsoft/signalr';
import { Subject } from 'rxjs';
import { BASE, Session } from './auth';

export type OperationType =
  | 'HealthCheckCompleted'
  | 'ServiceHealthChanged'
  | 'ServiceChanged'
  | 'IncidentCreated'
  | 'IncidentStatusChanged'
  | 'IncidentAssigned'
  | 'IncidentResolved'
  | 'AlertCreated'
  | 'AlertOccurrenceUpdated'
  | 'AnomalyDetected'
  | 'ErrorActivity'
  | 'RootCauseCompleted'
  | 'SimulatorModeChanged';
export interface OperationEvent {
  eventId: string;
  type: OperationType;
  occurredAt: string;
  serviceId?: string | null;
  incidentId?: string | null;
  resourceId?: string | null;
  severity?: string | null;
  status?: string | null;
  count?: number | null;
}
export type ConnectionState = 'Connected' | 'Connecting' | 'Reconnecting' | 'Disconnected';
export const incidents: OperationType[] = [
  'IncidentCreated',
  'IncidentStatusChanged',
  'IncidentAssigned',
  'IncidentResolved',
  'AlertCreated',
  'AlertOccurrenceUpdated',
];
export const health: OperationType[] = ['HealthCheckCompleted', 'ServiceHealthChanged', 'ServiceChanged'];
export const intelligence: OperationType[] = ['ErrorActivity', 'AnomalyDetected'];
const labels: Partial<Record<OperationType, string>> = {
  ServiceHealthChanged: 'Health changed',
  IncidentCreated: 'Incident opened',
  IncidentStatusChanged: 'Status changed',
  IncidentResolved: 'Incident resolved',
  IncidentAssigned: 'Assignment updated',
  RootCauseCompleted: 'Analysis ready',
  AnomalyDetected: 'Anomaly detected',
  SimulatorModeChanged: 'Simulator changed',
};
export function shortIncident(value: string) {
  return value.replace(
    /^INC-\d{8}-([0-9a-f]{8})[0-9a-f]{24}$/i,
    (_, prefix: string) => 'INC-' + prefix.toUpperCase(),
  );
}
export interface Notice {
  event: OperationEvent;
  label: string;
  read: boolean;
  route: string;
  level: string;
}
export const HUB_FACTORY = new InjectionToken<() => ReturnType<HubConnectionBuilder['build']>>(
  'Operations hub',
  {
    providedIn: 'root',
    factory: () => {
      const auth = inject(Session),
        base = inject(BASE);
      return () =>
        new HubConnectionBuilder()
          .withUrl(base + '/hubs/operations', {
            accessTokenFactory: () => auth.liveToken(),
            transport: HttpTransportType.WebSockets,
            withCredentials: false,
          })
          .configureLogging(LogLevel.None)
          .withAutomaticReconnect([0, 2000, 5000, 10000])
          .build();
    },
  },
);

@Injectable()
export class Live {
  private auth = inject(Session);
  private hub = inject(HUB_FACTORY)();
  private updates = new Subject<OperationEvent[] | null>();
  private seen = new Set<string>();
  private pending = new Map<string, OperationEvent>();
  private flushTimer?: ReturnType<typeof setTimeout>;
  private retryTimer?: ReturnType<typeof setTimeout>;
  private stopped = false;
  private retries = 0;
  status = signal<ConnectionState>('Connecting');
  notices = signal<Notice[]>([]);
  unread = computed(() => this.notices().filter((n) => !n.read).length);
  constructor() {
    inject(DestroyRef).onDestroy(() => this.stop());
    this.hub.on('Operations', this.receive);
    this.hub.onreconnecting(() => {
      if (!this.stopped) this.status.set('Reconnecting');
    });
    this.hub.onreconnected(() => this.connected());
    this.hub.onclose(() => this.retry());
    void this.connect();
  }
  private async connect() {
    if (this.stopped) return;
    this.status.set(this.retries ? 'Reconnecting' : 'Connecting');
    try {
      await this.hub.start();
      this.connected();
    } catch (err) {
      if (this.stopped) return;
      if ((err as { statusCode?: number })?.statusCode === 401) {
        try {
          await this.auth.renew();
        } catch (e) {
          if ((e as { status?: number })?.status === 401) {
            this.auth.clear(true);
            this.stop();
            return;
          }
        }
      }
      this.retry();
    }
  }
  private connected() {
    if (this.stopped) return;
    this.status.set('Connected');
    this.retries = 0;
    // Include the initial handshake gap. Re-read from REST, never invent missed events.
    this.updates.next(null);
  }
  private retry() {
    if (this.stopped || this.retryTimer) return;
    this.status.set('Disconnected');
    this.retryTimer = setTimeout(
      () => {
        this.retryTimer = undefined;
        void this.connect();
      },
      Math.min(30000, 1500 * 2 ** this.retries++),
    );
  }
  watch(types: OperationType[], refresh: () => void, match: (event: OperationEvent) => boolean = () => true) {
    return this.updates.pipe(takeUntilDestroyed()).subscribe((batch) => {
      if (batch === null || batch.some((e) => types.includes(e.type) && match(e))) refresh();
    });
  }
  private receive = (events: OperationEvent[]) => {
    if (this.stopped || !this.auth.user()) return;
    for (const e of events) {
      if (!e.eventId || this.seen.has(e.eventId)) continue;
      this.seen.add(e.eventId);
      if (this.seen.size > 2048) this.seen.delete(this.seen.values().next().value!);
      const key = [e.type, e.serviceId, e.incidentId].join('/');
      this.pending.set(key, e);
    }
    if (!this.flushTimer && this.pending.size)
      this.flushTimer = setTimeout(() => {
        this.flushTimer = undefined;
        const batch = [...this.pending.values()];
        this.pending.clear();
        for (const event of batch) this.notify(event);
        this.updates.next(batch);
      }, 450);
  };
  private notify(event: OperationEvent) {
    const label = labels[event.type];
    if (!label) return;
    const route = event.incidentId
      ? '/incidents/' + event.incidentId
      : event.serviceId
        ? '/services/' + event.serviceId
        : '/chaos';
    const level =
      event.type === 'IncidentResolved'
        ? 'Resolved'
        : event.status === 'Down'
          ? 'Down'
          : event.severity || event.status || (event.type === 'AnomalyDetected' ? 'Anomaly' : 'Info');
    this.notices.update((old) =>
      [
        { event, label, read: false, route, level },
        ...old.filter((n) => !(n.route === route && n.event.type === event.type)),
      ].slice(0, 40),
    );
  }
  mark(id?: string) {
    this.notices.update((rows) =>
      rows.map((n) => (!id || n.event.eventId === id ? { ...n, read: true } : n)),
    );
  }
  stop() {
    if (this.stopped) return;
    this.stopped = true;
    clearTimeout(this.retryTimer);
    clearTimeout(this.flushTimer);
    this.pending.clear();
    this.seen.clear();
    this.notices.set([]);
    this.updates.complete();
    this.hub.off('Operations', this.receive);
    this.status.set('Disconnected');
    void this.hub.stop().catch(() => {});
  }
}
