import { health, incidents } from '../core/live';
import { Component, signal, computed, input, effect } from '@angular/core';

import { of, forkJoin } from 'rxjs';

import { UI } from '../shared/ui';
import { Checks, LogEntry, IncidentTable } from '../shared/operations';
import { Chart } from '../shared/chart';
import { query, stamp } from '../core/api';
import * as M from '../core/models';
import { Base } from '../shared/base';
@Component({
  imports: [...UI],
  template: `
    <op-header title="Services" sub="Health and ownership">
      @if (auth.can('admin')) {
        <a class="btn primary" routerLink="/services/new">+ Register service</a>
      }
    </op-header>
    <div class="filters" (change)="reset()">
      <input placeholder="Search services" [(ngModel)]="search" (input)="reset()" />
      <select aria-label="Environment" [(ngModel)]="env">
        <option value="">All environments</option>
        @for (e of envs(); track e) {
          <option>{{ e }}</option>
        }
      </select>
      <select aria-label="Health" [(ngModel)]="status">
        <option value="">All statuses</option>
        @for (s of statuses; track s) {
          <option>{{ s }}</option>
        }
      </select>
      <select aria-label="Sort" [(ngModel)]="sort">
        <option value="">Name</option>
        <option value="status">Status</option>
      </select>
    </div>
    <op-state [state]="ws.services.state()" [empty]="!rows().length" />
    <op-state [state]="checks.state()" />
    <section class="panel">
      <op-table [headers]="['Service', 'Health', 'Environment', 'Team', 'Last check', 'Latency']">
        @for (s of rows().slice((page() - 1) * 20, page() * 20); track s.id) {
          <tr>
            <td>
              <a [routerLink]="['/services', s.id]">{{ s.name }}</a>
              <small>{{ s.serviceType }}</small>
            </td>
            <td><op-badge [value]="s.isActive ? s.status : 'Disabled'" /></td>
            <td>{{ s.environment }}</td>
            <td>{{ s.ownerTeam || '—' }}</td>
            <td>{{ stamp(s.lastCheckedAt) }}</td>
            <td>{{ latency().get(s.id) || '—' }}</td>
          </tr>
        }
      </op-table>
      <op-pager [total]="rows().length" [page]="page()" (change)="page.set($event)" />
    </section>
  `,
})
export class Services extends Base {
  env = signal('');
  statuses = M.statuses;
  envs = computed(() => new Set(this.ws.list().map((s) => s.environment)));
  checks = query(() => this.api.get<M.Probe[]>('workspace/checks'));
  private updates = this.ws.live.watch(['HealthCheckCompleted'], this.checks.refresh);
  latency = computed(() => new Map(this.checks.data()?.map((c) => [c.serviceId, c.responseTimeMs + ' ms'])));
  rows = computed(() =>
    this.ws
      .list()
      .filter(
        (s) =>
          s.name.toLowerCase().includes(this.search().toLowerCase()) &&
          (!this.env() || s.environment === this.env()) &&
          (!this.status() || s.status === this.status()),
      )
      .sort((a, b) => (this.sort() ? a.status.localeCompare(b.status) : a.name.localeCompare(b.name))),
  );
}
@Component({
  imports: [...UI],
  template: `
    <op-header [title]="id() ? 'Edit service' : 'Register service'" />
    <op-state [state]="record.state()" />
    @if (record.data(); as s) {
      <form
        class="panel pad stack"
        #f="ngForm"
        (ngSubmit)="f.valid && validProbe(s.healthCheckUrl) && save(s)"
      >
        <div class="split">
          <label>
            Service name
            <input name="name" required maxlength="150" [(ngModel)]="s.name" />
          </label>
          <label>
            Type
            <select name="type" [(ngModel)]="s.serviceType">
              @for (t of types; track t) {
                <option>{{ t }}</option>
              }
            </select>
          </label>
          <label>
            Environment
            <input required name="environment" [(ngModel)]="s.environment" />
          </label>
          <label>
            Owner team
            <input name="team" [(ngModel)]="s.ownerTeam" />
          </label>
        </div>
        <label>
          Health check URL
          <input type="url" name="url" [(ngModel)]="s.healthCheckUrl" />
        </label>
        @if (!validProbe(s.healthCheckUrl)) {
          <small role="alert">Enter an absolute HTTP or HTTPS URL without credentials.</small>
        }
        <small>Allowed probe · {{ url() }}</small>
        <label>
          Description
          <textarea name="description" [(ngModel)]="s.description"></textarea>
        </label>
        <div class="filters">
          <label>
            Interval (s)
            <input
              type="number"
              name="interval"
              min="5"
              max="3600"
              required
              [(ngModel)]="s.checkIntervalSeconds"
            />
          </label>
          <label>
            Timeout (s)
            <input type="number" name="timeout" min="1" max="120" required [(ngModel)]="s.timeoutSeconds" />
          </label>
          <label>
            Failure threshold
            <input
              type="number"
              name="threshold"
              min="1"
              max="20"
              required
              [(ngModel)]="s.failureThreshold"
            />
          </label>
        </div>
        <div class="row end">
          <a routerLink="/services">Cancel</a>
          <button class="primary" [disabled]="!f.valid || !validProbe(s.healthCheckUrl) || pending()">
            Save service
          </button>
        </div>
      </form>
    }
  `,
})
export class ServiceForm extends Base {
  id = input<string>();
  types = M.types;
  validProbe = validProbe;
  url = computed(
    () =>
      this.ws.info.data()?.simulatorProbe ??
      (this.ws.info.data()?.chaos ? 'http://localhost:17001/health' : 'http://localhost:7001/health'),
  );
  record = query(() =>
    this.id()
      ? this.api.get<M.Service>('services/' + this.id())
      : of({
          name: '',
          environment: 'Development',
          serviceType: 'RestApi',
          healthCheckUrl: null,
          ownerTeam: null,
          description: null,
          checkIntervalSeconds: 30,
          timeoutSeconds: 5,
          failureThreshold: 3,
        } as Partial<M.Service>),
  );
  save(s: Partial<M.Service>) {
    const body = { ...s, healthCheckUrl: s.healthCheckUrl || null };
    this.run(
      this.id()
        ? this.api.put<M.Service>('services/' + this.id(), body)
        : this.api.post<M.Service>('services', body),
      (saved) => {
        this.ws.invalidate();
        this.router.navigate(['/services', saved.id]);
      },
      'Service saved',
    );
  }
}
@Component({
  imports: [...UI, Chart, IncidentTable, Checks, LogEntry],
  template: `
    <op-state [state]="result.state()" />
    @if (result.data(); as d) {
      <op-header
        [title]="d.s.name"
        [sub]="d.s.environment + ' · ' + d.s.serviceType + ' · ' + (d.s.ownerTeam || 'Unassigned')"
      >
        <op-badge [value]="d.s.status" />
        <button (click)="result.reload()">Refresh</button>
        @if (auth.can('admin')) {
          <a class="btn" routerLink="edit">Edit</a>
          <button (click)="toggle(d.s)">{{ d.s.isActive ? 'Disable' : 'Enable' }}</button>
        }
      </op-header>
      <p>
        {{ d.s.description }} {{ d.s.healthCheckUrl }} · Every {{ d.s.checkIntervalSeconds }}s · Threshold
        {{ d.s.failureThreshold }}
      </p>
      <div class="split">
        <op-panel title="Response time">
          @if (d.checks.length) {
            <op-chart label="Latency" unit=" ms" [labels]="d.labels" [values]="d.ms" />
          } @else {
            <op-state [empty]="true" />
          }
        </op-panel>
        <op-panel title="Dependencies">
          <a action routerLink="/dependencies" [queryParams]="{ serviceId: id() }">Open graph ↗</a>
          <div class="pad stack">
            @for (e of d.edges; track e.id) {
              <span>
                {{ e.serviceId === id() ? 'Depends on' : 'Required by' }} ·
                {{ ws.name(e.serviceId === id() ? e.dependsOnServiceId : e.serviceId) }}
              </span>
            } @empty {
              No relationships
            }
          </div>
        </op-panel>
      </div>
      <op-panel title="Health checks">
        <div class="scroll"><op-checks [items]="d.checks" /></div>
      </op-panel>
      <op-panel title="Related incidents"><op-incidents [items]="d.incidents.items" /></op-panel>
      @if (auth.can('operate')) {
        <op-panel title="Recent logs">
          @for (l of d.logs?.items; track l.id) {
            <op-log [log]="l" />
          } @empty {
            <op-state [empty]="true" text="No logs" />
          }
        </op-panel>
      }
      @if (auth.can('admin')) {
        <op-panel title="Service API keys">
          <button action (click)="issue()">Create key</button>
          @if (secret()) {
            <div class="pad stack">
              Copy once and save securely
              <code>{{ secret() }}</code>
              <button (click)="secret.set('')">Dismiss</button>
            </div>
          }
          @for (k of keys.data(); track k.id) {
            <div class="row pad wrap">
              {{ k.label }} · {{ k.revokedAt ? 'Revoked' : 'Expires ' + stamp(k.expiresAt) }}
              @if (!k.revokedAt) {
                <button (click)="issue(k)">Rotate</button>
                <button (click)="revoke(k)">Revoke</button>
              }
            </div>
          }
          <op-pager [page]="page()" [more]="keys.data()?.length === 20" (change)="page.set($event)" />
        </op-panel>
      }
    }
  `,
})
export class ServiceDetails extends Base {
  id = input.required<string>();
  secret = signal('');
  constructor() {
    super();
    effect(() => {
      this.id();
      this.secret.set('');
    });
  }
  result = query(() => {
    const id = this.id(),
      p = { serviceId: id, pageSize: 5 };
    return forkJoin({
      s: this.api.get<M.Service>('services/' + id),
      checks: this.api.get<M.Probe[]>('workspace/checks', { serviceId: id }),
      incidents: this.api.incidents(p),
      logs: this.auth.can('operate') ? this.api.get<M.Page<M.Log>>('logs', p) : of(null),
      graph: this.api.get<M.Graph>('dependencies/graph'),
    }).pipe(
      map((d) => ({
        ...d,
        edges: d.graph.edges.filter((e) => [e.serviceId, e.dependsOnServiceId].includes(id)),
        labels: d.checks.map((c) => stamp(c.checkedAt, true)).reverse(),
        ms: d.checks.map((c) => c.responseTimeMs).reverse(),
      })),
    );
  });
  private updates = this.ws.live.watch(
    [...health, ...incidents, 'ErrorActivity'],
    this.result.refresh,
    (e) => e.serviceId === this.id(),
  );
  path = computed(() => 'services/' + this.id() + '/keys');
  keys = query(() =>
    this.auth.can('admin') ? this.api.get<M.Key[]>(this.path(), { pageNumber: this.page() }) : of([]),
  );
  async toggle(s: M.Service) {
    if ((await this.ui.ask({ title: 'Change monitoring', body: s.name })) !== undefined)
      this.run(this.api.patch('services/' + s.id + '/toggle'), () => {
        this.result.reload();
        this.ws.invalidate();
      });
  }
  async issue(k?: M.Key) {
    const label = await this.ui.ask({
      title: k ? 'Rotate key' : 'New service key',
      body: 'Valid for 90 days. Rotation immediately revokes the old key.',
      label: 'Label',
      min: 1,
      max: 80,
    });
    if (label)
      this.run(
        this.api.post<{ apiKey: string }>(this.path() + (k ? '/' + k.id + '/rotate' : ''), { label }),
        (v) => {
          this.secret.set(v.apiKey);
          this.keys.reload();
        },
      );
  }
  async revoke(k: M.Key) {
    if ((await this.ui.ask({ title: 'Revoke key', body: k.label })) !== undefined)
      this.run(this.api.delete(this.path() + '/' + k.id), () => {
        this.secret.set('');
        this.keys.reload();
      });
  }
}
import { map } from 'rxjs';

export function validProbe(value?: string | null) {
  if (!value) return true;
  if (!/^https?:\/\/[^\s/]/i.test(value) || /\s/.test(value)) return false;
  try {
    const url = new URL(value);
    return !!url.hostname && !url.username && !url.password;
  } catch {
    return false;
  }
}
