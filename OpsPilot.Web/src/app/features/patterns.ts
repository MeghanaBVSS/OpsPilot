import { of } from 'rxjs';
import { intelligence } from '../core/live';
import { Component, signal, computed } from '@angular/core';

import { UI } from '../shared/ui';

import { Chart } from '../shared/chart';
import { query, stamp, windowStart } from '../core/api';
import * as M from '../core/models';
import { Base } from '../shared/base';
const filters = `<div class="filters" (change)="reset()"><select aria-label="Service" [(ngModel)]="service"><option value="">All services</option>@for(s of ws.list();track s.id){<option [value]="s.id">{{s.name}}</option>}</select></div>`;
@Component({
  imports: [...UI, Chart],
  template:
    `<op-header title="Error patterns"><select aria-label="Window" [(ngModel)]="hours" (change)="reset()">@for(n of [1,24,168];track n){<option [ngValue]="n">{{n}} hours</option>}</select><select aria-label="Severity" [(ngModel)]="level" (change)="reset()"><option value="">All errors</option><option>Error</option><option>Critical</option></select></op-header>` +
    filters +
    `
<op-panel title="Error and critical frequency"><op-chart label="Errors" [values]="values()" [labels]="labels()" [bar]="true"/></op-panel>
<op-state [state]="rows.state()"/>@if(rows.data();as d){@for(p of d.items;track p.patternId){<section class="panel pad stack"><div class="row between"><a routerLink="/incidents" [queryParams]="{serviceId:p.serviceId}">{{p.serviceName}} · {{p.occurrences}} {{p.occurrences===1?'event':'events'}}</a><op-badge [value]="p.severity"/></div><code>{{p.patternId}}</code><small>{{stamp(p.firstSeen)}} — {{stamp(p.lastSeen)}}</small><button (click)="show(p)">View normalized pattern</button>@if(current()===p.patternId){<pre>{{text()}}</pre>}</section>}@empty{<op-state [empty]="true"/>}<op-pager [page]="page()" [total]="d.totalCount" (change)="page.set($event)"/>}`,
})
export class Patterns extends Base {
  current = signal('');
  text = signal('');
  rows = query(() =>
    this.api.get<M.Page<M.Pattern>>('error-patterns', {
      fromDate: windowStart(this.hours()),
      level: this.level(),
      serviceId: this.service(),
      pageNumber: this.page(),
    }),
  );
  series = query(() =>
    this.api.get<M.Activity>('workspace/activity', { hours: this.hours(), serviceId: this.service() }),
  );
  values = computed(() => this.series.data()?.points.map((p) => p.errors) ?? []);
  labels = computed(() => this.series.data()?.points.map((p) => stamp(p.from)) ?? []);
  private updates = this.ws.live.watch(intelligence, () => {
    this.rows.refresh();
    this.series.refresh();
  });
  show(p: M.Pattern) {
    this.run(this.api.get<{ message: string }>('logs/' + p.representativeLogId + '/template'), (v) => {
      this.current.set(p.patternId);
      this.text.set(v.message);
    });
  }
}
@Component({
  imports: [...UI, Chart],
  template:
    `<op-header title="Anomalies"><label>Window in minutes<input type="number" min="1" max="1440" [(ngModel)]="minutes"></label></op-header>` +
    filters +
    `@if (!validWindow()) { <p role="alert">Enter a whole number from 1 to 1440 minutes.</p> }
    <op-state [state]="rows.state()"/>@if(rows.data();as d){@for(a of d.items;track a.serviceId){<op-panel [title]="a.serviceName"><op-badge action [value]="assessmentLabel(a.assessment)"/><div class="pad stack">Observed {{a.assessment.observed??'—'}} · Expected {{(a.assessment.expected|number:'1.0-2')??'—'}} · Score {{(a.assessment.score|number:'1.0-2')??'—'}}<p>{{a.assessment.explanation}}</p><a routerLink="/incidents" [queryParams]="{serviceId:a.serviceId}">Related incidents →</a></div><op-chart [values]="a.baseline" [labels]="labels" label="Previous windows"/></op-panel>}@empty{<op-state [empty]="true"/>}<op-pager [page]="page()" [total]="d.totalCount" (change)="page.set($event)"/>}`,
})
export class Anomalies extends Base {
  private updates = this.ws.live.watch(intelligence, () => this.rows.refresh());
  minutes = signal(15);
  assessmentLabel = assessmentLabel;
  validWindow = computed(
    () => Number.isInteger(this.minutes()) && this.minutes() >= 1 && this.minutes() <= 1440,
  );
  labels = ['-8', '-7', '-6', '-5', '-4', '-3', '-2', '-1'];
  rows = query(() =>
    !this.validWindow()
      ? of(null)
      : this.api.get<M.Page<M.Anomaly>>('anomalies', {
          includeNormal: true,
          serviceId: this.service(),
          windowMinutes: this.minutes(),
          pageNumber: this.page(),
        }),
  );
}

export function assessmentLabel(a: M.Assessment) {
  if (a.observed == null) return 'No telemetry';
  if (a.expected == null || a.score == null) return 'Insufficient history';
  return a.isAnomaly ? 'Anomaly' : 'Baseline';
}
