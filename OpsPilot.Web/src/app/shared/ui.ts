import { Component, computed, inject, Injectable, input, output, signal, DestroyRef } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule, ReactiveFormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { MatTooltipModule } from '@angular/material/tooltip';
import { Dialog, DialogRef, DIALOG_DATA } from '@angular/cdk/dialog';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Observable, finalize, firstValueFrom } from 'rxjs';
import {
  LucideAngularModule,
  Activity,
  LayoutDashboard,
  Server,
  TriangleAlert,
  ScrollText,
  Network,
  ScanLine,
  ChartNoAxesCombined,
  Workflow,
  Sparkles,
  FlaskConical,
  FileText,
  NotebookText,
  Users,
  ShieldCheck,
  Settings,
  ChevronRight,
  ChevronLeft,
  ChevronsUpDown,
  PanelLeft,
  Bell,
  Moon,
  Sun,
  LogOut,
  Search,
  Plus,
  ArrowRight,
  RefreshCw,
  Clock3,
  Shield,
  Check,
  ArrowUpRight,
  ChevronDown,
  Ellipsis,
  Copy,
  KeyRound,
  Menu,
  Send,
  Play,
  LockKeyhole,
  Maximize2,
  Filter,
  CheckCircle2,
  Info,
  X,
  CalendarDays,
  ArrowDown,
  ArrowUp,
  Radio,
  Layers,
  Trash2,
  PenLine,
} from 'lucide-angular';
import { message, stamp } from '../core/api';
import { EventRow } from '../core/models';

const icons = {
  Activity,
  LayoutDashboard,
  Server,
  TriangleAlert,
  ScrollText,
  Network,
  ScanLine,
  ChartNoAxesCombined,
  Workflow,
  Sparkles,
  FlaskConical,
  FileText,
  NotebookText,
  Users,
  ShieldCheck,
  Settings,
  ChevronRight,
  ChevronLeft,
  ChevronsUpDown,
  PanelLeft,
  Bell,
  Moon,
  Sun,
  LogOut,
  Search,
  Plus,
  ArrowRight,
  RefreshCw,
  Clock3,
  Shield,
  Check,
  ArrowUpRight,
  ChevronDown,
  Ellipsis,
  Copy,
  KeyRound,
  Menu,
  Send,
  Play,
  LockKeyhole,
  Maximize2,
  Filter,
  CheckCircle2,
  Info,
  X,
  CalendarDays,
  ArrowDown,
  ArrowUp,
  Radio,
  Layers,
  Trash2,
  PenLine,
};
@Component({
  selector: 'op-icon',
  imports: [LucideAngularModule],
  template: '<lucide-icon aria-hidden="true" [img]="icon()" [size]="size()" [strokeWidth]="1.8" />',
})
export class Icon {
  name = input.required<string>();
  size = input(17);
  icon = computed(() => icons[this.name() as keyof typeof icons] ?? Activity);
}

@Component({
  selector: 'op-badge',
  template: `
    <span class="badge" [attr.data-tone]="tone()">
      <i></i>
      {{ value() }}
    </span>
  `,
})
export class Badge {
  value = input.required<string>();
  tone = computed(() => tone(this.value()));
}
export function tone(s: string) {
  if (['Operational', 'Resolved', 'Healthy', 'healthy', 'Active', 'Success', 'Enabled'].includes(s))
    return 'green';
  if (['Down', 'Critical', 'Error', 'down', 'error', 'Failed', 'Denied'].includes(s)) return 'red';
  if (['Degraded', 'High', 'Warning', 'Open', 'slow', 'Anomaly'].includes(s)) return 'amber';
  if (['Disabled', 'Closed', 'Unknown', 'Maintenance', 'Trace', 'Debug', 'Low'].includes(s)) return 'gray';
  return 'violet';
}
@Component({
  selector: 'op-header',
  template: `
    <header class="page-head">
      <div>
        <h1>{{ title() }}</h1>
        @if (sub()) {
          <p>{{ sub() }}</p>
        }
      </div>
      <div class="row actions"><ng-content /></div>
    </header>
  `,
})
export class Header {
  title = input.required<string>();
  sub = input('');
}
@Component({
  selector: 'op-panel',
  template: `
    <section class="panel">
      <div class="panel-title">
        <h2>{{ title() }}</h2>
        <ng-content select="[action]" />
      </div>
      <ng-content />
    </section>
  `,
})
export class Panel {
  title = input.required<string>();
}
@Component({
  selector: 'op-kpi',
  imports: [Icon],
  template: `
    <section class="panel kpi">
      <div class="row between">
        <span>{{ label() }}</span>
        <op-icon [name]="icon()" />
      </div>
      <strong>{{ value() }}</strong>
      <div class="caption"><ng-content /></div>
    </section>
  `,
})
export class Kpi {
  label = input.required<string>();
  value = input.required<string | number>();
  icon = input('Activity');
}
@Component({
  selector: 'op-state',
  imports: [Icon],
  template: `
    @if (state().pending) {
      <div class="skeleton" role="status" aria-label="Loading">
        <i></i>
        <i></i>
        <i></i>
      </div>
    } @else if (state().error) {
      <div class="empty error" role="alert">
        <op-icon name="TriangleAlert" />
        {{ state().error }}
        @if (canRetry()) {
          <button (click)="retry.emit()">Retry</button>
        }
      </div>
    } @else if (empty()) {
      <div class="empty">
        <op-icon name="Layers" />
        {{ text() }}
      </div>
    } @else {
      <ng-content />
    }
  `,
})
export class State {
  state = input<{ pending: boolean; error: string }>({ pending: false, error: '' });
  empty = input(false);
  text = input('No matches in this view');
  canRetry = input(false);
  retry = output<void>();
}
@Component({
  selector: 'op-pager',
  imports: [Icon],
  template: `
    @if (page() > 1 || more() || total() > size()) {
      <footer class="pager">
        <span>
          Page {{ page() }}
          @if (total() >= 0) {
            · {{ total() }} results
          }
        </span>
        <div class="row">
          <button aria-label="Previous page" [disabled]="page() <= 1" (click)="change.emit(page() - 1)">
            <op-icon name="ChevronLeft" />
          </button>
          <button
            aria-label="Next page"
            [disabled]="total() >= 0 ? page() * size() >= total() : !more()"
            (click)="change.emit(page() + 1)"
          >
            <op-icon name="ChevronRight" />
          </button>
        </div>
      </footer>
    }
  `,
})
export class Pager {
  page = input.required<number>();
  size = input(20);
  total = input(-1);
  more = input(false);
  change = output<number>();
}
@Component({
  selector: 'op-table',
  template: `
    <div class="table-wrap" tabindex="0" role="region" [attr.aria-label]="label()">
      <table>
        <thead>
          <tr>
            @for (h of headers(); track $index) {
              <th scope="col">{{ h }}</th>
            }
          </tr>
        </thead>
        <tbody><ng-content /></tbody>
      </table>
    </div>
  `,
})
export class Table {
  headers = input.required<string[]>();
  label = input('Data table');
}
@Component({
  selector: 'op-timeline',
  template: `
    <ol class="timeline">
      @for (e of items(); track e.id) {
        <li>
          <small>{{ stamp(e.occurredAt, true) }} · {{ e.eventType.replaceAll('_', ' ') }}</small>
          <p>{{ e.description }}</p>
        </li>
      } @empty {
        <li>No events recorded</li>
      }
    </ol>
  `,
})
export class Timeline {
  items = input.required<EventRow[]>();
  stamp = stamp;
}

interface Prompt {
  title: string;
  body: string;
  label?: string;
  min?: number;
  max?: number;
  action?: string;
}
@Component({
  imports: [FormsModule],
  template: `
    <form class="dialog stack" (ngSubmit)="submit()">
      <h2>{{ data.title }}</h2>
      <p>{{ data.body }}</p>
      @if (data.label) {
        <label>
          {{ data.label }}
          <textarea
            name="answer"
            [(ngModel)]="value"
            [maxLength]="data.max ?? 1000"
            [required]="!!data.min"
          ></textarea>
        </label>
        @if (data.min) {
          <small>Minimum {{ data.min }} characters</small>
        }
      }
      <div class="row end">
        <button type="button" (click)="ref.close()">Cancel</button>
        <button class="primary" [disabled]="value.trim().length < (data.min ?? 0)">
          {{ data.action || 'Confirm' }}
        </button>
      </div>
    </form>
  `,
})
class Confirm {
  data = inject<Prompt>(DIALOG_DATA);
  ref = inject(DialogRef);
  value = '';
  submit() {
    if (this.value.trim().length >= (this.data.min ?? 0)) this.ref.close(this.value.trim());
  }
}
@Injectable({ providedIn: 'root' })
export class Feedback {
  dialog = inject(Dialog);
  notices = signal<{ text: string; error: boolean }[]>([]);
  toast = signal<{ text: string; error: boolean } | null>(null);
  private timer?: ReturnType<typeof setTimeout>;
  notify(text: string, error = false) {
    const item = { text, error };
    this.notices.update((list) => [item, ...list].slice(0, 12));
    this.toast.set(item);
    clearTimeout(this.timer);
    this.timer = setTimeout(() => this.toast.set(null), 4800);
  }
  ask(data: Prompt) {
    return firstValueFrom(this.dialog.open<string>(Confirm, { data, ariaLabel: data.title }).closed);
  }
  async copy(value: string) {
    try {
      await navigator.clipboard.writeText(value);
      this.notify('Copied to clipboard');
    } catch {
      this.notify('Clipboard unavailable', true);
    }
  }
}
export class Action {
  private destroy = inject(DestroyRef);
  ui = inject(Feedback);
  pending = signal(false);
  error = signal('');
  run<T>(request: Observable<T>, success: (result: T) => void, notice = '') {
    if (this.pending()) return;
    this.pending.set(true);
    this.error.set('');
    request
      .pipe(
        takeUntilDestroyed(this.destroy),
        finalize(() => this.pending.set(false)),
      )
      .subscribe({
        next: (value) => {
          success(value);
          if (notice) this.ui.notify(notice);
        },
        error: (e) => {
          this.error.set(message(e));
          this.ui.notify(message(e), true);
        },
      });
  }
}
export const UI = [
  CommonModule,
  FormsModule,
  ReactiveFormsModule,
  RouterLink,
  MatTooltipModule,
  Icon,
  Header,
  Panel,
  Kpi,
  Badge,
  State,
  Pager,
  Table,
  Timeline,
] as const;
