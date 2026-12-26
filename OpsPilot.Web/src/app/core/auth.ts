import { computed, inject, Injectable, InjectionToken, signal } from '@angular/core';
import { HttpBackend, HttpClient, HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { CanActivateFn, Router } from '@angular/router';
import { catchError, firstValueFrom, from, switchMap, throwError } from 'rxjs';
import { Access, Account, Role } from './models';

export const BASE = new InjectionToken<string>('api', {
  providedIn: 'root',
  factory: () => {
    const value = document.querySelector<HTMLMetaElement>('meta[name=opspilot-api]')?.content || '/api';
    return value.replace(/\/$/, '');
  },
});
export const grants = {
  read: ['Viewer', 'Engineer', 'IncidentManager', 'Administrator'],
  operate: ['Engineer', 'IncidentManager', 'Administrator'],
  manage: ['IncidentManager', 'Administrator'],
  admin: ['Administrator'],
} as const;
export type Permission = keyof typeof grants;
export function permitted(roles: Role[], scope: Permission) {
  return roles.some((r) => (grants[scope] as readonly string[]).includes(r));
}

@Injectable({ providedIn: 'root' })
export class Session {
  private raw = new HttpClient(inject(HttpBackend));
  private url = inject(BASE) + '/auth/';
  private router = inject(Router);
  private active?: Access;
  private flight?: Promise<string>;
  private epoch = 0;
  user = signal<Account | null>(null);
  expired = signal(false);
  initials = computed(() =>
    this.user()
      ?.displayName.split(/\s+/)
      .slice(0, 2)
      .map((s) => s[0])
      .join('')
      .toUpperCase(),
  );
  can(scope: Permission) {
    return permitted(this.user()?.roles ?? [], scope);
  }
  get token() {
    return this.active?.accessToken;
  }
  async liveToken() {
    if (!this.active || !this.user()) throw new Error('Signed out');
    if (Date.parse(this.active.expiresAt) - Date.now() > 15000) return this.active.accessToken;
    try {
      return await this.renew();
    } catch (err) {
      if ((err as HttpErrorResponse).status === 401) this.clear(true);
      throw err;
    }
  }
  private async exchange(path: string, body: object | null) {
    const epoch = this.epoch;
    const request = async () => {
      const { token } = await firstValueFrom(
        this.raw.get<{ token: string }>(this.url + 'csrf', { withCredentials: true }),
      );
      return firstValueFrom(
        this.raw.post<Access>(this.url + path, body, {
          withCredentials: true,
          headers: { 'X-CSRF-Token': token },
        }),
      );
    };
    // Serialize the cookie exchange across tabs as well as concurrent requests in this tab.
    const access = navigator.locks
      ? await navigator.locks.request('opspilot-session', request)
      : await request();
    const profile = await firstValueFrom(
      this.raw.get<Account>(this.url + 'me', { headers: { Authorization: 'Bearer ' + access.accessToken } }),
    );
    if (epoch !== this.epoch || (this.user() && this.user()!.id !== profile.id))
      throw new Error('Account changed');
    this.active = access;
    this.user.set(profile);
    this.expired.set(false);
    return access.accessToken;
  }
  async login(email: string, password: string) {
    await this.exchange('login', { email, password });
  }
  renew() {
    return (this.flight ??= this.exchange('refresh', null).finally(() => (this.flight = undefined)));
  }
  async restore() {
    if (this.user()) return true;
    try {
      await this.renew();
      return true;
    } catch {
      return false;
    }
  }
  clear(expired = false) {
    this.epoch++;
    this.active = undefined;
    this.user.set(null);
    this.expired.set(expired);
    void this.router.navigateByUrl('/login');
  }
}

export const sessionGuard: CanActivateFn = async (route, state) => {
  const auth = inject(Session),
    router = inject(Router);
  if (!(await auth.restore())) return router.createUrlTree(['/login'], { queryParams: { next: state.url } });
  return auth.can(route.data['scope'] ?? 'read') || router.parseUrl('/forbidden');
};

export const authInterceptor: HttpInterceptorFn = (request, next) => {
  const base = inject(BASE);
  if (!request.url.startsWith(base + '/')) return next(request);
  const auth = inject(Session);
  const send = (token?: string) =>
    next(
      request.clone({ withCredentials: true, setHeaders: token ? { Authorization: 'Bearer ' + token } : {} }),
    );
  const previous = auth.token;
  return send(previous).pipe(
    catchError((e: HttpErrorResponse) => {
      if (e.status !== 401 || !previous || !auth.user()) return throwError(() => e);
      const renewed = auth.token !== previous && auth.token ? Promise.resolve(auth.token) : auth.renew();
      return from(renewed).pipe(
        catchError((error) => {
          auth.clear(true);
          return throwError(() => error);
        }),
        switchMap((token) =>
          send(token).pipe(
            catchError((error) => {
              if (error.status === 401) auth.clear(true);
              return throwError(() => error);
            }),
          ),
        ),
      );
    }),
  );
};
