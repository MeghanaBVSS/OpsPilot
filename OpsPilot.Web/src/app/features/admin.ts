import { Component } from '@angular/core';

import { UI } from '../shared/ui';

import { query } from '../core/api';
import * as M from '../core/models';
import { Base } from '../shared/base';
@Component({
  imports: [...UI],
  template: `
    <op-header title="Users"><button class="primary" (click)="edit()">Create user</button></op-header>
    @if (form) {
      <form class="panel stack pad" #account="ngForm" (ngSubmit)="account.valid && save()">
        <label>
          Display name
          <input
            name="name"
            #display="ngModel"
            maxlength="100"
            pattern=".*\\S.*"
            required
            [(ngModel)]="form.displayName"
          />
        </label>
        @if (display.invalid && display.touched) {
          <small role="alert">Enter a display name.</small>
        }
        @if (!form.id) {
          <label>
            Email
            <input
              name="email"
              type="email"
              email
              #address="ngModel"
              maxlength="256"
              required
              [(ngModel)]="form.email"
            />
          </label>
          @if (address.invalid && address.touched) {
            <small role="alert">Enter a valid email address.</small>
          }
          <label>
            Temporary password
            <input
              type="password"
              name="password"
              #temporary="ngModel"
              maxlength="256"
              autocomplete="new-password"
              required
              minlength="12"
              [(ngModel)]="form.password"
            />
          </label>
          @if (temporary.invalid && temporary.touched) {
            <small role="alert">Use at least 12 characters with mixed case, a number and a symbol.</small>
          }
        }
        <label>
          Roles
          <select multiple name="roles" #access="ngModel" required [(ngModel)]="form.roles">
            @for (r of roles.data(); track r) {
              <option>{{ r }}</option>
            }
          </select>
        </label>
        @if (access.invalid) {
          <small role="alert">Choose at least one role.</small>
        }
        @if (form.id) {
          <label>
            Active
            <input type="checkbox" name="active" [(ngModel)]="form.isActive" />
          </label>
          <label>
            Unlock
            <input type="checkbox" name="unlock" [(ngModel)]="form.unlock" />
          </label>
        }
        <div class="row">
          <button class="primary" [disabled]="!account.valid || pending()">Save user</button>
          <button type="button" (click)="form = null">Cancel</button>
        </div>
      </form>
    }
    <op-state [state]="users.state()" />
    <section class="panel">
      <op-table [headers]="['User', 'Roles', 'Status', '']">
        @for (u of users.data(); track u.id) {
          <tr>
            <td>
              {{ u.displayName }}
              <small>{{ u.email }}</small>
            </td>
            <td>{{ u.roles.join(', ') }}</td>
            <td><op-badge [value]="u.isActive ? 'Active' : 'Disabled'" /></td>
            <td><button (click)="edit(u)">Manage</button></td>
          </tr>
        }
      </op-table>
      <op-pager [page]="page()" [more]="users.data()?.length === 20" (change)="page.set($event)" />
    </section>
  `,
})
export class Users extends Base {
  users = query(() => this.api.get<M.Account[]>('users', { pageNumber: this.page() }));
  roles = query(() => this.api.get<M.Role[]>('users/roles'));
  form: (Partial<M.Account> & { password?: string; unlock?: boolean }) | null = null;
  edit(u?: M.Account) {
    this.form = u ? { ...u } : { roles: ['Viewer'] };
  }
  async save() {
    const f = this.form;
    if (!f) return;
    if (
      f.id &&
      (await this.ui.ask({
        title: 'Update account',
        body: 'All existing sessions for this user will end.',
      })) === undefined
    )
      return;
    this.run(
      f.id ? this.api.put('users/' + f.id, f) : this.api.post('users', f),
      () => {
        this.form = null;
        this.users.reload();
        if (f.id === this.auth.user()?.id) this.auth.clear();
      },
      'Account saved',
    );
  }
}
@Component({
  imports: [...UI],
  template: `
    <op-header title="Audit logs"><button (click)="rows.reload()">Refresh</button></op-header>
    <op-state [state]="rows.state()" />
    <section class="panel">
      <op-table [headers]="['Time', 'Action', 'HTTP', 'Actor', 'Resource', 'Trace']">
        @for (a of rows.data(); track $index) {
          <tr>
            <td>{{ stamp(a.createdAt, true) }}</td>
            <td>{{ a.action }}</td>
            <td>{{ a.statusCode }}</td>
            <td>{{ a.actorId || 'Anonymous' }}</td>
            <td>{{ a.resourceId || '—' }}</td>
            <td>{{ a.traceId }}</td>
          </tr>
        }
      </op-table>
      <op-pager [page]="page()" [more]="rows.data()?.length === 20" (change)="page.set($event)" />
    </section>
  `,
})
export class Audit extends Base {
  rows = query(() => this.api.get<M.Audit[]>('security/audit', { pageNumber: this.page() }));
}
@Component({
  imports: [...UI],
  template: `
    <op-header title="Settings" [sub]="auth.user()?.email || ''" />
    <op-panel title="Profile">
      <p class="pad">{{ auth.user()?.displayName }} · {{ auth.user()?.roles?.join(', ') }}</p>
    </op-panel>
    <op-panel title="Change password">
      <form class="pad stack" #f="ngForm" (ngSubmit)="f.valid && change()">
        <label>
          Current password
          <input
            type="password"
            name="currentPassword"
            autocomplete="current-password"
            required
            [(ngModel)]="currentPassword"
          />
        </label>
        <label>
          New password
          <input
            type="password"
            name="newPassword"
            autocomplete="new-password"
            required
            minlength="12"
            [(ngModel)]="newPassword"
          />
        </label>
        <small>
          Use 12+ characters with upper and lower case, a number and a symbol. All sessions will end.
        </small>
        <button [disabled]="!f.valid || pending()">Change password</button>
      </form>
    </op-panel>
  `,
})
export class Settings extends Base {
  currentPassword = '';
  newPassword = '';
  change() {
    this.run(
      this.api.post('auth/change-password', {
        currentPassword: this.currentPassword,
        newPassword: this.newPassword,
      }),
      () => this.auth.clear(),
      'Password updated',
    );
  }
}
