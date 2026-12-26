import { of } from 'rxjs';
import { Component, signal, effect, computed } from '@angular/core';

import { UI } from '../shared/ui';
import { LogEntry } from '../shared/operations';

import { query, fromLocal } from '../core/api';
import * as M from '../core/models';
import { Base } from '../shared/base';
@Component({
  imports: [...UI, LogEntry],
  template: `
    <op-header title="Log Explorer"><button (click)="logs.reload()">Refresh</button></op-header>
    <div class="filters" (change)="reset()" (input)="reset()">
      <input placeholder="Search messages" [(ngModel)]="search" />
      <select aria-label="Level" [(ngModel)]="level">
        <option value="">All levels</option>
        @for (l of levels; track l) {
          <option>{{ l }}</option>
        }
      </select>
      <select aria-label="Service" [(ngModel)]="service">
        <option value="">All services</option>
        @for (s of ws.list(); track s.id) {
          <option [value]="s.id">{{ s.name }}</option>
        }
      </select>
      <input placeholder="Trace ID" [(ngModel)]="trace" />
      <input placeholder="Correlation ID" [(ngModel)]="correlation" />
      <input placeholder="Source" [(ngModel)]="source" />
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
        <option>Level</option>
        <option>Source</option>
      </select>
    </div>
    @if (invalidRange()) {
      <p role="alert">Until must be later than From.</p>
    }
    <op-state [state]="logs.state()" />
    @if (logs.data(); as data) {
      <section class="panel">
        @for (l of data.items; track l.id) {
          <op-log [log]="l" />
        } @empty {
          <op-state [empty]="true" text="No logs found" />
        }
        <op-pager [page]="page()" [total]="data.totalCount" (change)="page.set($event)" />
      </section>
    }
  `,
})
export class Logs extends Base {
  levels = M.levels;
  trace = signal('');
  correlation = signal('');
  source = signal('');
  constructor() {
    super();
    effect(() => {
      this.correlation.set(this.params().get('correlationId') || '');
      this.reset();
    });
  }
  invalidRange = computed(
    () => !!this.from() && !!this.to() && Date.parse(this.from()) >= Date.parse(this.to()),
  );
  logs = query(() =>
    this.invalidRange()
      ? of(null)
      : this.api.get<M.Page<M.Log>>('logs', {
          serviceId: this.service(),
          level: this.level(),
          search: this.search(),
          pageNumber: this.page(),
          source: this.source(),
          traceId: this.trace(),
          correlationId: this.correlation(),
          fromDate: fromLocal(this.from()),
          toDate: fromLocal(this.to()),
          sortBy: this.sort(),
        }),
  );
}
