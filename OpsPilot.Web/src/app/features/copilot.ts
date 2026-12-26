import { Component, signal, computed, input } from '@angular/core';

import { of, switchMap } from 'rxjs';

import { UI } from '../shared/ui';
import { Picker } from '../shared/operations';

import { query } from '../core/api';
import * as M from '../core/models';
import { Base } from '../shared/base';
import { marked } from 'marked';
@Component({
  imports: [...UI],
  selector: 'op-answer',
  template: `
    @let b = answer();
    <section class="panel pad stack">
      <div class="row between">
        <strong>
          {{
            b.generation.provider.toLowerCase() === 'mock'
              ? 'Mock · Simulated response'
              : b.generation.provider
          }}
          · {{ b.generation.model }}
        </strong>
        <button (click)="ui.copy(copy())">Copy response</button>
      </div>
      <div class="briefing" [innerHTML]="markdown()"></div>
      @if (b.postmortem; as p) {
        <h2>Draft · Requires human review</h2>
        @for (row of p | keyvalue; track row.key) {
          <h3>{{ title(row.key) }}</h3>
          <p>{{ row.value }}</p>
        }
      }
      @for (i of b.handover; track i.incidentId) {
        <a [routerLink]="['/incidents', i.incidentId]">
          {{ i.severity }} · {{ i.status }} · {{ i.assignedTeam || 'Unassigned' }}
        </a>
        {{ i.outstandingIssue }}
        <p>{{ i.nextAction }}</p>
      }
      @for (s of b.investigationSteps; track s) {
        <p>{{ s }}</p>
      }
      <details>
        <summary>Supporting evidence · {{ b.supportingEvidence.length }}</summary>
        @for (e of b.supportingEvidence; track e.key) {
          <details>
            <summary>{{ e.key }} · {{ e.kind }} · {{ stamp(e.at) }}</summary>
            <small>{{ e.classification }}</small>
            <p>{{ e.detail }}</p>
            @if (e.incidentId) {
              <a [routerLink]="['/incidents', e.incidentId]">Open incident</a>
            }
          </details>
        }
      </details>
    </section>
  `,
})
export class Answer extends Base {
  answer = input.required<M.Briefing>();
  title(key: string) {
    return key.replace(/[A-Z]/g, (x) => ' ' + x).toUpperCase();
  }
  markdown = computed(() =>
    marked.parse(this.answer().answer.replaceAll('<', '&lt;').replaceAll('![', '['), { async: false }),
  );
  copy() {
    const b = this.answer();
    return [b.answer, JSON.stringify(b.postmortem || b.handover || b.supportingEvidence, null, 2)].join('\n');
  }
}
@Component({
  imports: [...UI, Picker, Answer],
  template: `
    <op-header
      title="AI Copilot"
      [sub]="(ws.info.data()?.provider || 'Unavailable') + ' · Evidence-grounded assistant'"
    >
      @if (ws.copilotAvailable()) {
        <button [disabled]="!incident() || pending()" (click)="create()">New conversation</button>
      }
    </op-header>
    @if (!ws.copilotAvailable()) {
      <p role="status">Copilot requires an enabled, direct local Development connection.</p>
    } @else {
      <op-picker [id]="incident()" (select)="choose($event)" />
      @if (incident()) {
        <div class="filters">
          <select aria-label="History" [(ngModel)]="chat" (change)="brief.set(null)">
            <option value="">Conversation history</option>
            @for (c of history.data(); track c.id) {
              <option [value]="c.id">{{ stamp(c.createdAt, true) }} · {{ c.turnCount }} turns</option>
            }
          </select>
          @for (task of ['summary', 'explain-root-cause', 'troubleshooting']; track task) {
            <button (click)="generate(task)">{{ task.replaceAll('-', ' ') | titlecase }}</button>
          }
        </div>
        <op-state [state]="history.state()" />
        <op-state [state]="turns.state()" />
        @for (t of turns.data()?.items; track t.id) {
          <div class="question">{{ t.question }}</div>
          <op-answer [answer]="t.response" />
        }
        @if (brief(); as b) {
          <op-answer [answer]="b" />
        }
        <div class="panel stack pad">
          <div class="filters">
            @for (
              q of ['What happened?', 'What is the likely root cause?', 'What should I investigate?'];
              track q
            ) {
              <button (click)="question = q">{{ q }}</button>
            }
          </div>
          <form class="row" (ngSubmit)="ask()">
            <input
              class="grow"
              aria-label="Question"
              name="question"
              placeholder="Ask about this incident…"
              [(ngModel)]="question"
              required
              minlength="2"
              maxlength="1000"
            />
            <button class="primary" [disabled]="pending() || question.trim().length < 2">Send</button>
          </form>
        </div>
      }
      @if (pending()) {
        <p role="status">Generating…</p>
      }
    }
    @if (error()) {
      <button (click)="retry()">{{ error() }} · Retry</button>
    }
  `,
})
export class Copilot extends Base {
  chat = signal('');
  question = '';
  brief = signal<M.Briefing | null>(null);
  path = 'copilot/conversations';
  retry = () => {};
  history = query(() =>
    this.ws.copilotAvailable() && this.incident()
      ? this.api.get<M.Conversation[]>(this.path, { incidentId: this.incident(), pageSize: 100 })
      : of([]),
  );
  turns = query(() =>
    this.ws.copilotAvailable() && this.chat()
      ? this.api.get<M.Page<M.Turn>>(this.path + '/' + this.chat() + '/messages', { pageSize: 100 })
      : of(null),
  );
  choose(id: string) {
    this.incident.set(id);
    this.chat.set('');
    this.brief.set(null);
  }
  start() {
    return this.api.post<M.Conversation>(this.path, { incidentId: this.incident() });
  }
  create() {
    this.run(this.start(), (c) => {
      this.chat.set(c.id);
      this.brief.set(null);
      this.history.reload();
    });
  }
  generate(task: string) {
    this.retry = () => this.generate(task);
    this.run(this.api.post<M.Briefing>('incidents/' + this.incident() + '/copilot/' + task), (b) =>
      this.brief.set(b),
    );
  }
  ask() {
    const question = this.question.trim();
    if (question.length < 2) return;
    this.retry = () => this.ask();
    this.run(
      (this.chat() ? of({ id: this.chat() }) : this.start()).pipe(
        switchMap((c) => this.api.post<M.Turn>(this.path + '/' + c.id + '/messages', { question })),
      ),
      (t) => {
        this.question = '';
        this.chat.set(t.conversationId);
        this.turns.reload();
        this.history.reload();
        this.brief.set(null);
      },
    );
  }
}
@Component({
  imports: [...UI, Picker, Answer],
  template: `
    <op-header
      [title]="shift ? 'Shift handover' : 'Postmortems'"
      [sub]="shift ? 'Active incidents and outstanding actions' : 'AI draft · Human review required'"
    />
    @if (!ws.copilotAvailable()) {
      <p role="status">Copilot reports require an enabled, direct local Development connection.</p>
    } @else {
      @if (!shift) {
        <op-picker [id]="incident()" (select)="incident.set($event); report.set(null)" />
      }
      <button class="primary" [disabled]="pending() || (!shift && !incident())" (click)="generate()">
        {{ pending() ? 'Generating…' : shift ? 'Generate handover' : 'Generate postmortem' }}
      </button>
      @if (report(); as b) {
        <op-answer [answer]="b" />
      }
    }
  `,
})
export class Reports extends Base {
  shift = this.route.snapshot.routeConfig?.path === 'handover';
  report = signal<M.Briefing | null>(null);
  generate() {
    this.run(
      this.api.post<M.Briefing>(
        this.shift ? 'copilot/handover' : 'incidents/' + this.incident() + '/copilot/postmortem',
      ),
      (b) => this.report.set(b),
    );
  }
}
