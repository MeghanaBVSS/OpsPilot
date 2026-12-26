import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { Session } from './auth';
import { Live, HUB_FACTORY, OperationEvent, shortIncident } from './live';

describe('Operations feed', () => {
  let receive: (events: OperationEvent[]) => void, reconnect: () => void, recovered: () => void;
  const hub = {
    on: (_: string, fn: typeof receive) => (receive = fn),
    off: vi.fn(),
    start: vi.fn(async () => {}),
    stop: vi.fn(async () => {}),
    onclose: vi.fn(),
    onreconnecting: (fn: () => void) => (reconnect = fn),
    onreconnected: (fn: () => void) => (recovered = fn),
  };
  const entry: OperationEvent = {
    eventId: '1',
    type: 'IncidentCreated',
    incidentId: 'i',
    occurredAt: new Date().toISOString(),
  };
  let live: Live;
  const refresh = vi.fn();
  beforeEach(async () => {
    vi.useFakeTimers();
    TestBed.configureTestingModule({
      providers: [
        Live,
        { provide: Session, useValue: { user: () => ({}) } },
        { provide: HUB_FACTORY, useValue: () => hub },
      ],
    });
    live = TestBed.inject(Live);
    await Promise.resolve();
    TestBed.runInInjectionContext(() => live.watch(['IncidentCreated'], refresh));
  });
  afterEach(() => {
    TestBed.resetTestingModule();
    vi.clearAllMocks();
    vi.useRealTimers();
  });
  it('batches matching updates and ignores repeated events and routine probes', () => {
    receive([entry, entry, { ...entry, eventId: '2', type: 'HealthCheckCompleted' }]);
    vi.advanceTimersByTime(500);
    receive([entry]);
    vi.advanceTimersByTime(500);
    expect(refresh).toHaveBeenCalledTimes(1);
    expect(live.unread()).toBe(1);
    expect(live.notices()[0].route).toBe('/incidents/i');
    live.mark('1');
    expect(live.unread()).toBe(0);
  });
  it('resynchronizes subscribers after reconnect without creating notices', () => {
    reconnect();
    expect(live.status()).toBe('Reconnecting');
    recovered();
    expect(live.status()).toBe('Connected');
    expect(refresh).toHaveBeenCalledOnce();
    expect(live.unread()).toBe(0);
  });
  it('cancels pending updates and detaches handlers at logout', () => {
    receive([entry]);
    live.stop();
    live.stop();
    recovered();
    vi.advanceTimersByTime(600);
    expect(refresh).not.toHaveBeenCalled();
    expect(hub.stop).toHaveBeenCalledOnce();
    expect(hub.off).toHaveBeenCalledWith('Operations', receive);
    expect(live.status()).toBe('Disconnected');
    expect(live.notices()).toEqual([]);
  });
  it('shortens display numbers only', () => {
    expect(shortIncident('INC-20261201-abcdef0123456789abcdef0123456789')).toBe('INC-ABCDEF01');
    expect(shortIncident('INC-123')).toBe('INC-123');
  });
});
