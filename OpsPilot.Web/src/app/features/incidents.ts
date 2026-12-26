import { incidents, shortIncident, intelligence } from '../core/live';
import { Component, signal, input } from '@angular/core';

import { of, forkJoin, switchMap, tap } from 'rxjs';

import { UI } from '../shared/ui';
import { Impact, IncidentTable } from '../shared/operations';

import { utc, query, optional, fromLocal } from '../core/api';
import * as M from '../core/models';
import { Base } from '../shared/base';
@Component({
  imports: [...UI, IncidentTable],
  template: `
    <op-header title="Incidents"><button (click)="list.reload()">Refresh</button></op-header>
    <div class="filters" (input)="reset()" (change)="reset()">
      @if (auth.can('operate')) {
        <input placeholder="Search incidents" [(ngModel)]="search" />
        <input placeholder="Team" [(ngModel)]="team" />
      }
      <select aria-label="Severity" [(ngModel)]="level">
        <option value="">All severities</option>
        @for (l of levels; track l) {
          <option>{{ l }}</option>
        }
      </select>
      <select aria-label="Status" [(ngModel)]="status">
        <option value="">All statuses</option>
        @for (s of phases; track s) {
          <option>{{ s }}</option>
        }
      </select>
      <select aria-label="Service" [(ngModel)]="service">
        <option value="">All services</option>
        @for (s of ws.list(); track s.id) {
          <option [value]="s.id">{{ s.name }}</option>
        }
      </select>
      <label>
        From
        <input type="datetime-local" [(ngModel)]="from" />
      </label>
      <label>
        Until
        <input type="datetime-local" [(ngModel)]="to" />
      </label>
      <select aria-label="Sort" [(ngModel)]="sort">
        <option value="">Newest</option>
        <option>Severity</option>
        <option>Status</option>
        <option>Title</option>
      </select>
    </div>
    <op-state [state]="list.state()" />
    @if (list.data(); as d) {
      <section class="panel">
        <op-incidents [items]="d.items" />
        <op-pager [page]="page()" [total]="d.totalCount" (change)="page.set($event)" />
      </section>
    }
  `,
})
export class Incidents extends Base {
  levels = M.severities;
  phases = M.phases;
  team = signal('');
  private changes = this.ws.live.watch(incidents, () => this.list.refresh());
  list = query(() =>
    this.api.incidents({
      serviceId: this.service(),
      severity: this.level(),
      status: this.status(),
      assignedTeam: this.team(),
      search: this.search(),
      sortBy: this.sort(),
      sortDescending: !this.sort(),
      fromDate: fromLocal(this.from()),
      toDate: fromLocal(this.to()),
      pageNumber: this.page(),
      pageSize: 20,
    }),
  );
}
@Component({
  imports: [...UI, Impact],
  template: `
    <op-state [state]="data.state()" />
    @if (data.data(); as d) {
      <op-header [title]="d.i.title" [sub]="shortIncident(d.i.incidentNumber) + ' · ' + d.i.serviceName">
        <op-badge [value]="d.i.severity" />
        <op-badge [value]="d.i.status" />
        <button (click)="data.reload()">Refresh</button>
      </op-header>
      <div class="panel pad stack">
        <div class="row wrap">
          Detected {{ stamp(d.i.detectedAt, true) }} · Resolved {{ stamp(d.i.resolvedAt, true) }} ·
          {{ ownership(auth.can('operate'), d.i.assignedTeam) }}
        </div>
        <p>{{ d.i.description }} {{ d.i.resolutionNotes }}</p>
        <div class="row wrap">
          @for (t of d.ops?.transitions; track t.name) {
            @if (t.name === 'Resolved' && needsRecovery(d.i, serviceHealth())) {
              <small>
                Resolve requires an Operational health check. Monitoring can resolve this incident
                automatically.
              </small>
            } @else {
              <button (click)="change(t.name)">{{ titles[t.name] || t.name }}</button>
            }
          }
          @if (canAssign(auth.can('manage'), d.i.status)) {
            <button (click)="change('Assign')">Assign</button>
          }
        </div>
      </div>
      @if (d.ops; as o) {
        <div class="row wrap">
          <a class="btn primary" routerLink="/rca" [queryParams]="{ incidentId: id() }">
            Root cause analysis
          </a>
          @if (ws.copilotAvailable()) {
            <a class="btn" routerLink="/copilot" [queryParams]="{ incidentId: id() }">AI Copilot</a>
            @if (auth.can('manage')) {
              <a class="btn" routerLink="/postmortems" [queryParams]="{ incidentId: id() }">Postmortem</a>
            }
          }
        </div>
        <div class="split">
          <op-panel title="Timeline"><op-timeline [items]="o.timeline" /></op-panel>
          <div class="stack">
            <op-panel title="Potential blast radius"><op-impact [radius]="o.radius" /></op-panel>
            <op-panel title="Alerts">
              @for (a of o.alerts; track a.id) {
                <div class="pad">{{ a.title }} · {{ a.occurrenceCount }} occurrences · {{ a.status }}</div>
              }
            </op-panel>
          </div>
        </div>
        <op-panel title="Correlated evidence">
          <div class="pad stack">
            <p>{{ o.evidence.interpretation }}</p>
            @for (l of o.evidence.logs.items; track l.observed.logId) {
              <button (click)="show(l.observed.logId)">
                {{ stamp(l.observed.loggedAt, true) }} · {{ l.observed.service.name }} ·
                {{ l.observed.level }} · {{ l.explanation }}
              </button>
            } @empty {
              No correlated errors
            }
            @if (log(); as l) {
              <pre>{{ l.message }}</pre>
            }
            @for (p of o.evidence.patterns.items; track p.patternId) {
              <code>{{ p.patternId }} · ×{{ p.occurrences }}</code>
            }
            <p>Anomaly assessment · {{ o.anomaly?.assessment?.explanation || 'Insufficient data' }}</p>
            <h3>Latest RCA</h3>
            {{ o.rca?.findings?.summary || 'No analysis yet' }}
          </div>
        </op-panel>
      }
    }
  `,
})
export class IncidentDetails extends Base {
  ownership = ownership;
  needsRecovery = needsRecovery;
  canAssign = canAssign;
  serviceHealth() {
    const id = this.data.data()?.i.serviceId;
    return this.ws.list().find((s) => s.id === id)?.status;
  }
  id = input.required<string>();
  log = signal<M.Log | null>(null);
  titles: Record<string, string> = {
    Acknowledged: 'Acknowledge',
    Investigating: 'Investigate',
    Identified: 'Identify',
    Monitoring: 'Monitor',
    Resolved: 'Resolve',
    Closed: 'Close',
  };
  data = query(() => {
    const path = 'incidents/' + this.id();
    return this.api.get<M.Incident>(path).pipe(
      switchMap((i) =>
        forkJoin({
          i: of(i),
          ops: this.auth.can('operate')
            ? forkJoin({
                transitions: this.api.get<{ name: string }[]>(path + '/transitions'),
                timeline: this.api.get<M.EventRow[]>(path + '/timeline'),
                alerts: this.api.get<M.AlertRow[]>(path + '/alerts'),
                evidence: this.api.get<M.Evidence>(path + '/correlation'),
                radius: this.api.get<M.Radius>('dependencies/services/' + i.serviceId + '/blast-radius'),
                anomaly: optional(
                  this.api.get<M.Anomaly>('anomalies/' + i.serviceId, {
                    toDate: new Date(Date.parse(utc(i.detectedAt)) + 60000).toISOString(),
                  }),
                ),
                rca: optional(this.api.get<M.Analysis>(path + '/root-cause/latest')),
              })
            : of(null),
        }),
      ),
    );
  });
  private changes = this.ws.live.watch(
    [...incidents, 'RootCauseCompleted', 'ServiceHealthChanged', ...intelligence],
    this.data.refresh,
    (e) =>
      e.incidentId
        ? e.incidentId === this.id()
        : !e.serviceId ||
          !this.data.data() ||
          e.serviceId === this.data.data()?.i.serviceId ||
          e.type === 'ServiceHealthChanged',
  );
  shortIncident = shortIncident;
  show(id: string) {
    this.run(this.api.get<M.Log>('logs/' + id), (l) => this.log.set(l));
  }
  async change(status: string) {
    const assign = status === 'Assign',
      resolve = status === 'Resolved';
    const notes = await this.ui.ask({
      title: this.titles[status] || status,
      body: 'Confirm this incident update.',
      label: assign ? 'Team' : resolve ? 'Resolution notes' : 'Notes',
      min: assign ? 2 : resolve ? 10 : 0,
      max: assign ? 100 : resolve ? 2000 : 1000,
    });
    if (notes === undefined) return;
    this.run(
      this.api
        .patch(
          'incidents/' +
            this.id() +
            '/' +
            (assign ? 'assign' : resolve ? 'resolve' : status === 'Acknowledged' ? 'acknowledge' : 'status'),
          assign ? { assignedTeam: notes } : resolve ? { resolutionNotes: notes } : { status, notes },
        )
        .pipe(
          tap({
            error: (e) => {
              if (e.status === 409) {
                this.ws.invalidate();
                this.data.reload();
              }
            },
          }),
        ),
      () => this.data.reload(),
      'Incident updated',
    );
  }
}

export function ownership(visible: boolean, team: string | null) {
  return visible ? team || 'Unassigned' : 'Ownership restricted';
}
export function canAssign(manager: boolean, status: M.Phase) {
  return manager && status !== 'Closed' && status !== 'Resolved';
}
export function needsRecovery(i: Pick<M.Incident, 'isAutomaticallyCreated'>, status?: M.Health) {
  return i.isAutomaticallyCreated && status !== 'Operational';
}
