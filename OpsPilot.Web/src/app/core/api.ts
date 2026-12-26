import { computed, inject, Injectable, signal } from '@angular/core';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import {
  catchError,
  map,
  Observable,
  of,
  startWith,
  switchMap,
  Subject,
  exhaustMap,
  tap,
  repeat,
  EMPTY,
  defer,
} from 'rxjs';
import { Live, health } from './live';
import { BASE, Session } from './auth';
import { Info, Service, Incident, Page } from './models';

export type Params = Record<string, string | number | boolean | null | undefined>;
export function clean(params: Params) {
  const result: Record<string, string> = {};
  for (const [key, value] of Object.entries(params))
    if (value !== undefined && value !== null && value !== '') result[key] = String(value);
  return result;
}
export function message(e: unknown): string {
  if (!(e instanceof HttpErrorResponse)) return 'Unable to complete the request.';
  if (!e.status) return 'Cannot reach the API. Check the HTTPS connection.';
  if (e.status === 401) return 'Sign-in failed or your session has expired.';
  if (e.status === 403) return 'Your role does not permit this action.';
  if (e.status === 429) return 'Too many requests. Try again in a minute.';
  if (e.status === 404) return 'This resource is unavailable.';
  return e.error?.message || e.error?.detail || e.error?.title || 'Request failed. Please try again.';
}
@Injectable({ providedIn: 'root' })
export class Api {
  private http = inject(HttpClient);
  private base = inject(BASE);
  get<T>(path: string, params: Params = {}) {
    return this.http.get<T>(this.base + '/' + path, { params: clean(params) });
  }
  post<T>(path: string, body: unknown = null) {
    return this.http.post<T>(this.base + '/' + path, body);
  }
  put<T>(path: string, body: unknown) {
    return this.http.put<T>(this.base + '/' + path, body);
  }
  patch<T>(path: string, body: unknown = {}) {
    return this.http.patch<T>(this.base + '/' + path, body);
  }
  delete(path: string) {
    return this.http.delete<void>(this.base + '/' + path);
  }
  incidents(params: Params = {}) {
    return this.get<Page<Incident>>('incidents', params);
  }
}
export function optional<T>(source: Observable<T>) {
  return source.pipe(
    catchError((e) => {
      if (e.status === 404) return of(null);
      throw e;
    }),
  );
}
export function query<T>(factory: () => Observable<T>) {
  const refresh = new Subject<void>();
  const revision = signal(0);
  const source = computed(() => {
    revision();
    return factory();
  });
  const waiting = { pending: true, error: '', value: undefined as T | undefined };
  const state = toSignal(
    toObservable(source).pipe(
      switchMap((stream) => {
        // Keep one request in flight and at most one trailing refresh, even during a burst.
        let dirty = false;
        return refresh.pipe(
          startWith(undefined),
          tap(() => (dirty = true)),
          exhaustMap(() =>
            defer(() => {
              dirty = false;
              return stream.pipe(
                map((value) => ({ pending: false, error: '', value })),
                catchError((e) => of({ pending: false, error: message(e), value: undefined })),
              );
            }).pipe(repeat({ delay: () => (dirty ? of(0) : EMPTY) })),
          ),
          startWith(waiting),
        );
      }),
    ),
    { initialValue: waiting },
  );
  return {
    state,
    refresh: () => refresh.next(),
    data: computed(() => state().value),
    reload: () => revision.update((x) => x + 1),
  };
}

// Scoped to a signed-in shell. Live notifications invalidate the same signals.
@Injectable()
export class Workspace {
  api = inject(Api);
  auth = inject(Session);
  live = inject(Live);
  info = query(() => this.api.get<Info>('workspace'));
  copilotAvailable = computed(() => !!this.info.data()?.provider && this.auth.can('operate'));
  services = query(() => this.api.get<Service[]>('services'));
  private updates = this.live.watch(health, this.services.refresh);
  list = computed(() => this.services.data() ?? []);
  names = computed(() => new Map(this.list().map((s) => [s.id, s.name])));
  name(id: string) {
    return this.names().get(id) ?? id.slice(0, 8);
  }
  invalidate() {
    this.services.reload();
  }
}
export function utc(value: string) {
  return /Z$|[+-]\d\d:\d\d$/.test(value) ? value : value + 'Z';
}
export function stamp(value?: string | null, seconds = false) {
  if (!value) return '—';
  const d = new Date(utc(value));
  return d.toLocaleString('en-GB', {
    month: 'short',
    day: '2-digit',
    hour: '2-digit',
    minute: '2-digit',
    ...(seconds ? { second: '2-digit' } : {}),
  });
}
export function fromLocal(s: string) {
  return s ? new Date(s).toISOString() : undefined;
}
export function windowStart(hours: number) {
  return new Date(Date.now() - hours * 3600000).toISOString();
}
