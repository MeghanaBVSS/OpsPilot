import { incidents } from '../core/live';
import { Component, computed } from '@angular/core';

import { of, forkJoin } from 'rxjs';

import { UI } from '../shared/ui';
import { Checks, IncidentTable } from '../shared/operations';

import { query } from '../core/api';
import * as M from '../core/models';
import { Base } from '../shared/base';
@Component({
  imports: [...UI, Checks, IncidentTable],
  template: `
    <op-state [state]="details.state()" />
    <op-header title="Chaos Lab" sub="Isolated development simulator · localhost:17001">
      <button (click)="refresh()">Refresh</button>
    </op-header>
    @if (ws.info.data()?.chaos) {
      <op-state [state]="mode.state()" />
      @if (mode.data(); as m) {
        <op-panel title="Simulation mode">
          <op-badge action [value]="m.mode" />
          <div class="pad row wrap">
            @for (x of modes; track x) {
              <button [disabled]="pending() || m.mode === x" (click)="set(x)">{{ x }}</button>
            }
          </div>
        </op-panel>
      }
      @for (s of services(); track s.id) {
        <op-panel [title]="s.name">
          <op-badge action [value]="s.status" />
          <div class="pad"><a [routerLink]="['/services', s.id]">Inspect checks and recovery →</a></div>
        </op-panel>
      } @empty {
        <a routerLink="/services/new">Register http://localhost:17001/health in Development</a>
      }
      @if (details.data(); as d) {
        <op-panel title="Latest checks"><op-checks [items]="d.checks.slice(0, 5)" /></op-panel>
        <op-panel title="Incident recovery"><op-incidents [items]="d.incidents.items" /></op-panel>
      }
    } @else {
      <p>Requires an explicitly enabled Development simulator.</p>
    }
  `,
})
export class Chaos extends Base {
  modes: M.Mode[] = ['healthy', 'slow', 'down', 'error'];
  mode = query(() => (this.ws.info.data()?.chaos ? this.api.get<{ mode: M.Mode }>('simulation') : of(null)));
  services = computed(() =>
    this.ws.list().filter((s) => s.healthCheckUrl === 'http://localhost:17001/health'),
  );
  details = query(() => {
    const serviceId = this.services()[0]?.id;
    return serviceId
      ? forkJoin({
          checks: this.api.get<M.Probe[]>('workspace/checks', { serviceId }),
          incidents: this.api.incidents({ serviceId }),
        })
      : of(null);
  });
  private updateMode = this.ws.live.watch(['SimulatorModeChanged'], this.mode.refresh);
  private updateDetails = this.ws.live.watch(
    incidents,
    this.details.refresh,
    (e) => e.serviceId === this.services()[0]?.id,
  );
  refresh() {
    this.ws.invalidate();
    this.mode.reload();
  }
  async set(x: string) {
    if (
      (await this.ui.ask({
        title: 'Switch to ' + x,
        body: 'Affects all services using the isolated demo simulator.',
      })) !== undefined
    )
      this.run(this.api.post('simulation/' + x), () => this.refresh(), 'Simulator set to ' + x);
  }
}
