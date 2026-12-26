import { incidents, intelligence } from '../core/live';
import { Component, computed, inject, signal } from '@angular/core';
import { forkJoin, of } from 'rxjs';
import { UI } from '../shared/ui';
import { Chart } from '../shared/chart';
import { IncidentTable } from '../shared/operations';
import { Activity, Anomaly, Page, Stats, severities, statuses } from '../core/models';
import { query, Workspace, utc, stamp } from '../core/api';
@Component({
  imports: [...UI, Chart, IncidentTable],
  template: `
    <op-header title="Overview" sub="Service health and incident activity">
      <label class="range">
        <op-icon name="CalendarDays" />
        <select aria-label="Activity window" [ngModel]="hours()" (ngModelChange)="hours.set($event)">
          @for (h of [1, 6, 24, 168]; track h) {
            <option [ngValue]="h">
              {{ h === 168 ? 'Last 7 days' : h === 1 ? 'Last hour' : 'Last ' + h + ' hours' }}
            </option>
          }
        </select>
      </label>
      <button (click)="reload()" aria-label="Refresh overview" matTooltip="Refresh overview">
        <op-icon name="RefreshCw" />
      </button>
    </op-header>
    <op-state [state]="ws.services.state()" />
    <op-state [state]="dashboard.state()" />
    @if (dashboard.data(); as d) {
      <div class="kpis">
        <op-kpi label="Monitored services" [value]="active().length" icon="Server">
          <span class="green">{{ count('Operational') }} operational</span>
          · {{ count('Down') }} down
        </op-kpi>
        <op-kpi label="Active incidents" [value]="d.stats.activeIncidents" icon="TriangleAlert">
          {{ d.stats.totalIncidents }} total incidents
        </op-kpi>
        <op-kpi
          label="Mean time to resolution"
          [value]="
            d.stats.resolvedIncidents
              ? (d.stats.averageResolutionTimeMinutes | number: '1.0-1') + ' min'
              : '—'
          "
          icon="Clock3"
        >
          {{ d.stats.resolvedIncidents }} resolved incidents
        </op-kpi>
        <op-kpi
          label="Alert reduction"
          [value]="
            d.stats.totalAlertOccurrences ? (d.stats.alertReductionPercentage | number: '1.0-1') + '%' : '—'
          "
          icon="Layers"
        >
          {{ d.stats.uniqueAlerts }} unique / {{ d.stats.totalAlertOccurrences }} alerts
        </op-kpi>
      </div>
      <div class="split wide">
        <op-panel title="Activity trends">
          <div action class="tabs">
            @for (k of options; track k.key) {
              <button [class.chosen]="metric() === k.key" (click)="metric.set(k.key)">{{ k.label }}</button>
            }
          </div>
          <op-state [state]="series.state()" />
          @if (series.data(); as a) {
            <div class="plot">
              <div class="plot-legend">
                <i [style.background]="selected().color"></i>
                {{ selected().desc }} · {{ a.intervalMinutes }} min intervals
              </div>
              @if (hasValues()) {
                <op-chart
                  [label]="selected().desc"
                  [labels]="labels()"
                  [values]="values()"
                  [bar]="metric() !== 'responseMs'"
                  [color]="selected().color"
                  [unit]="metric() === 'responseMs' ? ' ms' : ''"
                />
              } @else {
                <op-state [empty]="true" text="No probe readings in this window" />
              }
            </div>
          }
        </op-panel>
        <op-panel title="Service health">
          <a action routerLink="/services">View all ↗</a>
          <div class="health">
            <div class="row between">
              <strong>
                {{ active().length ? (count('Operational') / active().length | percent: '1.0-1') : '—' }}
              </strong>
              <small>Operational</small>
            </div>
            <div class="meter">
              @for (s of statuses; track s) {
                <span [attr.data-health]="s" [style.flex-grow]="count(s)"></span>
              }
            </div>
            @for (s of statuses; track s) {
              @if (count(s) || s !== 'Maintenance') {
                <div class="row between">
                  <span class="row">
                    <i class="dot" [attr.data-health]="s"></i>
                    {{ s }}
                  </span>
                  <b>{{ count(s) }}</b>
                </div>
              }
            }
          </div>
        </op-panel>
      </div>
      <op-panel title="Recent incidents">
        <a action routerLink="/incidents">All incidents ↗</a>
        <op-incidents [items]="d.recent.items" />
      </op-panel>
      <div class="split">
        <op-panel title="Severity distribution">
          <small action>Selected window</small>
          <div class="pad stack">
            @for (s of severities; track s) {
              <div class="severity">
                <op-badge [value]="s" />
                <div class="meter">
                  <span
                    [attr.data-health]="s"
                    [style.width.%]="(100 * (series.data()?.severity?.[s] ?? 0)) / total()"
                  ></span>
                </div>
                {{ series.data()?.severity?.[s] ?? 0 }}
              </div>
            }
          </div>
        </op-panel>
        @if (d.anomalies) {
          <op-panel title="Recent anomalies">
            <a action routerLink="/anomalies">Investigate ↗</a>
            @for (a of d.anomalies.items; track a.serviceId) {
              <a class="line-item pad" routerLink="/anomalies" [queryParams]="{ serviceId: a.serviceId }">
                {{ a.serviceName }}
                <op-badge value="Anomaly" />
                <small>{{ a.assessment.observed }} errors · {{ stamp(a.to) }}</small>
              </a>
            } @empty {
              <op-state [empty]="true" text="No anomalies in the last 15 minutes" />
            }
          </op-panel>
        }
      </div>
    }
  `,
})
export class Overview {
  ws = inject(Workspace);
  api = this.ws.api;
  hours = signal(24);
  stamp = stamp;
  statuses = statuses;
  severities = severities;
  options = [
    { key: 'incidents', label: 'Incidents', desc: 'New incidents', color: '#9378ff' },
    { key: 'errors', label: 'Errors', desc: 'Error & critical logs', color: '#eb9360' },
    { key: 'responseMs', label: 'Latency', desc: 'Mean response time', color: '#43c6ae' },
  ] as const;
  metric = signal<'responseMs' | 'incidents' | 'errors'>('incidents');
  selected = computed(() => this.options.find((o) => o.key === this.metric())!);
  active = computed(() => this.ws.list().filter((s) => s.isActive));
  count(s: string) {
    return this.active().filter((x) => x.status === s).length;
  }
  dashboard = query(() =>
    forkJoin({
      stats: this.api.get<Stats>('incidents/statistics'),
      recent: this.api.incidents({ pageSize: 5 }),
      anomalies: this.ws.auth.can('operate')
        ? this.api.get<Page<Anomaly>>('anomalies', { pageSize: 4 })
        : of(null),
    }),
  );
  series = query(() => this.api.get<Activity>('workspace/activity', { hours: this.hours() }));
  // Viewers receive probe hints but no individual alert events. Refresh their authorized aggregates.
  private dashboardLive = this.ws.live.watch(
    this.ws.auth.can('operate') ? [...incidents, ...intelligence] : [...incidents, 'HealthCheckCompleted'],
    this.dashboard.refresh,
  );
  private seriesLive = this.ws.live.watch(
    ['HealthCheckCompleted', 'IncidentCreated', 'ErrorActivity'],
    this.series.refresh,
  );
  total = computed(() =>
    Math.max(
      1,
      Object.values(this.series.data()?.severity ?? {}).reduce((a, b) => a + b, 0),
    ),
  );
  labels = computed(
    () =>
      this.series
        .data()
        ?.points.map((p) =>
          new Date(utc(p.from)).toLocaleString(
            'en-GB',
            this.hours() > 24 ? { day: 'numeric', month: 'short' } : { hour: '2-digit', minute: '2-digit' },
          ),
        ) ?? [],
  );
  values = computed(() => this.series.data()?.points.map((p) => p[this.metric()]) ?? []);
  hasValues = computed(() => this.values().some((v) => v != null));
  reload() {
    this.ws.invalidate();
    this.dashboard.reload();
    this.series.reload();
  }
}
