import { incidents, shortIncident } from '../core/live';
import { Component, inject, input, signal, output, computed } from '@angular/core';
import { of } from 'rxjs';
import { UI } from './ui';
import { Incident, Radius, Log, Probe } from '../core/models';
import { query, Workspace, stamp } from '../core/api';

@Component({
  selector: 'op-incidents',
  imports: [...UI],
  template: `
    @if (items().length) {
      <op-table label="Incidents" [headers]="['Incident', 'Severity', 'Status', 'Service', 'Detected']">
        @for (i of items(); track i.id) {
          <tr>
            <td>
              <a class="strong" [routerLink]="['/incidents', i.id]">{{ i.title }}</a>
              <small>
                {{ shortIncident(i.incidentNumber) }} {{ i.assignedTeam ? ' · ' + i.assignedTeam : '' }}
              </small>
            </td>
            <td><op-badge [value]="i.severity" /></td>
            <td><op-badge [value]="i.status" /></td>
            <td>
              <a [routerLink]="['/services', i.serviceId]">{{ i.serviceName }}</a>
            </td>
            <td>{{ stamp(i.detectedAt) }}</td>
          </tr>
        }
      </op-table>
    } @else {
      <op-state [empty]="true" text="No incidents in this view" />
    }
  `,
})
export class IncidentTable {
  shortIncident = shortIncident;
  items = input.required<Incident[]>();
  stamp = stamp;
}

@Component({
  selector: 'op-picker',
  imports: [...UI],
  template: `
    <div class="filters">
      <label class="search">
        <op-icon name="Search" />
        <input
          aria-label="Search incidents"
          placeholder="Search incidents"
          [ngModel]="text()"
          (ngModelChange)="text.set($event)"
        />
      </label>
      <select aria-label="Select incident" [ngModel]="id()" (ngModelChange)="select.emit($event)">
        <option value="">Select incident</option>
        @for (i of rows(); track i.id) {
          <option [value]="i.id">{{ shortIncident(i.incidentNumber) }} · {{ i.title }}</option>
        }
      </select>
      @if (results.state().pending) {
        <small>Searching…</small>
      } @else if (results.state().error) {
        <span class="error">{{ results.state().error }}</span>
      } @else if (!rows().length) {
        <small>No matching incidents</small>
      }
    </div>
  `,
})
export class Picker {
  shortIncident = shortIncident;
  ws = inject(Workspace);
  id = input('');
  select = output<string>();
  text = signal('');
  results = query(() => this.ws.api.incidents({ search: this.text(), pageSize: 50 }));
  private updates = this.ws.live.watch(incidents, this.results.refresh);
  current = query(() =>
    this.id() && !this.results.state().pending && !this.results.data()?.items.some((i) => i.id === this.id())
      ? this.ws.api.get<Incident>('incidents/' + this.id())
      : of(null),
  );
  rows = computed(() => {
    const item = this.current.data(),
      rows = this.results.data()?.items ?? [];
    return item ? [item, ...rows] : rows;
  });
}
@Component({
  selector: 'op-impact',
  imports: [...UI],
  template: `
    <div class="pad stack">
      <div class="row wrap">
        <b>{{ radius().directImpactCount }} direct</b>
        · {{ radius().indirectImpactCount }} indirect · Max depth {{ radius().maxDepth }}
      </div>
      <p>Potential impact from dependencies. Badges show observed health.</p>
      @for (node of radius().potentiallyImpactedServices; track node.service.id) {
        <div class="line-item">
          <a [routerLink]="['/services', node.service.id]">{{ node.service.name }}</a>
          <op-badge [value]="node.service.observedStatus" />
          <small>Depth {{ node.depth }} · {{ path(node.shortestDependencyPath) }}</small>
        </div>
      } @empty {
        <p>No dependent services.</p>
      }
    </div>
  `,
})
export class Impact {
  ws = inject(Workspace);
  radius = input.required<Radius>();
  path(ids: string[]) {
    return ids.map((id) => this.ws.name(id)).join(' → ');
  }
}
@Component({
  selector: 'op-checks',
  imports: [...UI],
  template: `
    <op-table label="Checks" [headers]="['Checked', 'Observed', 'Response', 'HTTP']">
      @for (c of items(); track $index) {
        <tr>
          <td>{{ stamp(c.checkedAt, true) }}</td>
          <td><op-badge [value]="c.status" /></td>
          <td>{{ c.responseTimeMs }} ms</td>
          <td>{{ c.httpStatusCode ?? '—' }}</td>
        </tr>
      }
    </op-table>
    @if (!items().length) {
      <op-state [empty]="true" text="No checks yet" />
    }
  `,
})
export class Checks {
  items = input.required<Probe[]>();
  stamp = stamp;
}

@Component({
  selector: 'op-log',
  imports: [...UI],
  template: `
    <details class="log">
      <summary>
        <time>{{ stamp(log().loggedAt, true) }}</time>
        <op-badge [value]="log().level" />
        <b>{{ log().serviceName }}</b>
        <code>{{ log().message }}</code>
        <op-icon name="ChevronDown" />
      </summary>
      <div class="pad stack">
        <div class="row wrap">
          <span>Source · {{ log().source || '—' }}</span>
          <span>Trace · {{ log().traceId || '—' }}</span>
          @if (log().correlationId) {
            <a routerLink="/logs" [queryParams]="{ correlationId: log().correlationId }">
              Correlation · {{ log().correlationId }}
            </a>
          }
        </div>
        <pre>{{ log().message }}</pre>
        @if (log().exception) {
          <pre>{{ log().exception }}</pre>
        }
        @if (log().stackTrace) {
          <pre>{{ log().stackTrace }}</pre>
        }
        @if (log().metadataJson) {
          <pre>{{ metadata() }}</pre>
        }
      </div>
    </details>
  `,
})
export class LogEntry {
  stamp = stamp;
  log = input.required<Log>();
  metadata = computed(() => {
    const raw = this.log().metadataJson!;
    try {
      return JSON.stringify(JSON.parse(raw), null, 2);
    } catch {
      return raw;
    }
  });
}
