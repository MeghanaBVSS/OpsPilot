import { Component, signal, computed } from '@angular/core';

import { of } from 'rxjs';

import { UI } from '../shared/ui';
import { Picker } from '../shared/operations';

import { query, optional } from '../core/api';
import * as M from '../core/models';
import { Base } from '../shared/base';
@Component({
  imports: [...UI, Picker],
  template: `
    <op-header title="Root cause analysis" sub="Evidence scores rank suspects. They are not probabilities.">
      <button class="primary" [disabled]="!incident() || pending()" (click)="analyze()">
        {{ pending() ? 'Analyzing…' : 'Run analysis' }}
      </button>
    </op-header>
    <op-picker [id]="incident()" (select)="select($event)" />
    @if (incident()) {
      <select aria-label="Analysis history" [(ngModel)]="snapshot">
        <option value="">Latest snapshot</option>
        @for (h of history.data()?.items; track h.analysisId) {
          <option [value]="h.analysisId">{{ stamp(h.analyzedAt, true) }} · {{ h.evidenceScore }}</option>
        }
      </select>
      <op-state [state]="analysis.state()" [empty]="!analysis.data()" text="No analysis yet" />
    }
    @if (analysis.data(); as a) {
      <op-panel title="Suspected causes">
        <div class="pad stack">
          {{ a.findings.summary }}
          <small>{{ stamp(a.analyzedAt, true) }} · {{ a.algorithmVersion }}</small>
          @for (step of a.findings.investigationSteps; track $index) {
            <p>{{ step }}</p>
          }
        </div>
      </op-panel>
      @for (c of a.findings.candidates; track c.service.id) {
        <op-panel [title]="$index + 1 + ' · ' + c.service.name">
          <strong action>Score {{ c.score.total }} · {{ c.score.coveragePercent }}% coverage</strong>
          <div class="pad stack">
            {{ c.explanation }}
            <p>{{ c.anomaly.explanation }}</p>
            @for (f of c.score.factors; track f.factor) {
              <div>
                <b>
                  {{ f.factor }} · {{ f.value ?? '—' }} × {{ f.weight }} · Contribution
                  {{ f.contribution }}
                </b>
                <p>{{ f.explanation }}</p>
              </div>
            }
            @for (l of c.correlatedLogs; track $index) {
              <p>{{ l.observed.service.name }} · {{ l.explanation }}</p>
            }
            @for (i of c.impact; track i.serviceId) {
              <p>
                {{ i.observedFailure ? 'Observed failure' : 'Potential impact' }} ·
                {{ path(i.shortestPath) }}
              </p>
            }
            @for (t of c.contradictions; track t) {
              <p>Counterevidence · {{ t }}</p>
            }
            @for (t of c.missingEvidence; track t) {
              <p>Missing · {{ t }}</p>
            }
          </div>
        </op-panel>
      }
    }
  `,
})
export class Rca extends Base {
  snapshot = signal('');
  base = computed(() => 'incidents/' + this.incident() + '/root-cause/');
  history = query(() =>
    this.incident() ? this.api.get<M.Page<M.Snapshot>>(this.base() + 'history', { pageSize: 100 }) : of(null),
  );
  analysis = query(() =>
    this.incident()
      ? optional(
          this.api.get<M.Analysis>(
            this.snapshot() ? 'root-cause/' + this.snapshot() : this.base() + 'latest',
          ),
        )
      : of(null),
  );
  private updates = this.ws.live.watch(
    ['RootCauseCompleted'],
    () => {
      this.history.refresh();
      if (!this.snapshot()) this.analysis.refresh();
    },
    (e) => e.incidentId === this.incident(),
  );
  path(ids: string[]) {
    return ids.map((i) => this.ws.name(i)).join(' → ');
  }
  select(id: string) {
    this.incident.set(id);
    this.snapshot.set('');
  }
  analyze() {
    this.run(
      this.api.post<M.Analysis>(this.base() + 'analyze', {}),
      () => {
        this.snapshot.set('');
        this.history.reload();
        this.analysis.reload();
      },
      'Analysis ready',
    );
  }
}
