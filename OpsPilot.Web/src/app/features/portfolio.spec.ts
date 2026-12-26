import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, Router } from '@angular/router';
import { of } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { Workspace } from '../core/api';
import { Feedback } from '../shared/ui';
import { Logs } from './logs';
import { Anomalies } from './patterns';
import { canAssign, needsRecovery, ownership } from './incidents';
import { assessmentLabel } from './patterns';
import { validProbe } from './services';

describe('Operator decisions', () => {
  it('distinguishes hidden ownership from an empty or assigned team', () => {
    expect(ownership(false, null)).toBe('Ownership restricted');
    expect(ownership(false, 'Private')).toBe('Ownership restricted');
    expect(ownership(true, null)).toBe('Unassigned');
    expect(ownership(true, 'Ops')).toBe('Ops');
  });
  it('only exposes assignment to managers on active incidents', () => {
    expect(canAssign(true, 'Open')).toBe(true);
    expect(canAssign(false, 'Open')).toBe(false);
    expect(canAssign(true, 'Resolved')).toBe(false);
    expect(canAssign(true, 'Closed')).toBe(false);
  });
  it('requires observed recovery for automatic incidents even when monitoring is paused', () => {
    const auto = { isAutomaticallyCreated: true };
    expect(needsRecovery(auto, 'Down')).toBe(true);
    expect(needsRecovery(auto, undefined)).toBe(true);
    expect(needsRecovery(auto, 'Operational')).toBe(false);
    expect(needsRecovery({ isAutomaticallyCreated: false }, 'Down')).toBe(false);
  });
  it('keeps unknown and sparse windows distinct from measured zero and a spike', () => {
    const quiet = { isAnomaly: false, observed: 0, expected: 0, score: 0, explanation: '' };
    expect(assessmentLabel(quiet)).toBe('Baseline');
    expect(assessmentLabel({ ...quiet, observed: null })).toBe('No telemetry');
    expect(assessmentLabel({ ...quiet, expected: null, score: null })).toBe('Insufficient history');
    expect(assessmentLabel({ ...quiet, isAnomaly: true, observed: 25, score: 25 })).toBe('Anomaly');
  });
  it('accepts optional probes but rejects malformed and credential-bearing URLs', () => {
    for (const url of ['', 'http://simulator:17001/health', 'https://localhost/health'])
      expect(validProbe(url)).toBe(true);
    for (const url of ['invalid address', 'https://', 'ftp://localhost', 'https://user@localhost'])
      expect(validProbe(url)).toBe(false);
  });
});

describe('Query validation', () => {
  function setup() {
    const get = vi.fn(() => of({ items: [], totalCount: 0 }));
    const queryParamMap = convertToParamMap({});
    TestBed.configureTestingModule({
      providers: [
        { provide: Workspace, useValue: { api: { get }, live: { watch: vi.fn() } } },
        { provide: Router, useValue: {} },
        { provide: Feedback, useValue: {} },
        {
          provide: ActivatedRoute,
          useValue: { snapshot: { queryParamMap }, queryParamMap: of(queryParamMap) },
        },
      ],
    });
    return get;
  }

  it('loads logs initially, pauses on inverted dates and resumes on correction', () => {
    const get = setup();
    const logs = TestBed.runInInjectionContext(() => new Logs());
    TestBed.tick();
    expect(get).toHaveBeenCalledTimes(1);
    logs.from.set('2026-12-02T12:00');
    logs.to.set('2026-12-01T12:00');
    TestBed.tick();
    expect(get).toHaveBeenCalledTimes(1);
    logs.to.set('2026-12-03T12:00');
    TestBed.tick();
    expect(get).toHaveBeenCalledTimes(2);
  });

  it('suppresses invalid anomaly queries until a valid integer is entered', () => {
    const get = setup();
    const anomalies = TestBed.runInInjectionContext(() => new Anomalies());
    TestBed.tick();
    for (const n of [0, -1, 1.5, 1441]) {
      anomalies.minutes.set(n);
      TestBed.tick();
    }
    expect(get).toHaveBeenCalledTimes(1);
    anomalies.minutes.set(1440);
    TestBed.tick();
    expect(get).toHaveBeenCalledTimes(2);
  });
});
