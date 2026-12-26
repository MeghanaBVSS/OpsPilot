import { TestBed } from '@angular/core/testing';
import { provideHttpClient, withInterceptors, HttpClient } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { provideRouter, Router } from '@angular/router';
import { Session, BASE, authInterceptor, permitted, sessionGuard } from './auth';
import { clean } from './api';
import { Badge, tone } from '../shared/ui';
import { of } from 'rxjs';
describe('Workspace boundary', () => {
  it('separates permissions', () => {
    expect(permitted(['Viewer'], 'operate')).toBe(false);
    expect(permitted(['Engineer'], 'manage')).toBe(false);
    expect(permitted(['IncidentManager'], 'manage')).toBe(true);
  });
  it('retains false and zero', () =>
    expect(clean({ a: false, b: 0, c: null, d: '' })).toEqual({ a: 'false', b: '0' }));
  it('shows a text health label alongside tone', () => {
    const view = TestBed.createComponent(Badge);
    view.componentRef.setInput('value', 'Down');
    view.detectChanges();
    expect(view.nativeElement.textContent).toContain('Down');
    expect(tone('Down')).toBe('red');
  });
  it('retries after refresh and omits bearer headers on unrelated requests', async () => {
    const renew = vi.fn(async () => 'second');
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([authInterceptor])),
        provideHttpClientTesting(),
        { provide: BASE, useValue: '/api' },
        { provide: Session, useValue: { token: 'first', user: () => ({}), renew } },
      ],
    });
    const http = TestBed.inject(HttpClient),
      mock = TestBed.inject(HttpTestingController);
    http.get('/unrelated').subscribe();
    const other = mock.expectOne('/unrelated');
    expect(other.request.headers.has('Authorization')).toBe(false);
    other.flush({});
    http.get('/api/services').subscribe();
    mock.expectOne('/api/services').flush(null, { status: 401, statusText: 'Expired' });
    await Promise.resolve();
    const request = mock.expectOne('/api/services');
    expect(request.request.headers.get('Authorization')).toBe('Bearer second');
    request.flush([]);
    mock.verify();
  });
  it('shares a real in-flight restoration', () => {
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    });
    const session = TestBed.inject(Session);
    expect(session.renew()).toBe(session.renew());
  });
  it('redirects denied routes', async () => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: Session, useValue: { restore: async () => true, can: () => false } },
      ],
    });
    const result = await TestBed.runInInjectionContext(() =>
      sessionGuard({ data: { scope: 'admin' } } as never, {} as never),
    );
    expect(String(result)).toEqual('/forbidden');
  });
});
