import { inject, signal } from '@angular/core';
import { ActivatedRoute, Router } from '@angular/router';
import { toSignal } from '@angular/core/rxjs-interop';
import { Action } from './ui';
import { Workspace, stamp } from '../core/api';
export class Base extends Action {
  ws = inject(Workspace);
  api = this.ws.api;
  auth = this.ws.auth;
  router = inject(Router);
  route = inject(ActivatedRoute);
  params = toSignal(this.route.queryParamMap, { initialValue: this.route.snapshot.queryParamMap });
  stamp = stamp;
  page = signal(1);
  service = signal(this.params().get('serviceId') || '');
  incident = signal(this.params().get('incidentId') || '');
  search = signal('');
  hours = signal(24);
  level = signal('');
  sort = signal('');
  from = signal('');
  to = signal('');
  status = signal('');
  reset() {
    this.page.set(1);
  }
}
