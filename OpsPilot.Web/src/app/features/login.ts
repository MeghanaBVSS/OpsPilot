import { Component, inject, signal } from '@angular/core';
import { FormBuilder, Validators } from '@angular/forms';
import { Router, ActivatedRoute } from '@angular/router';
import { UI } from '../shared/ui';
import { Session } from '../core/auth';
import { message } from '../core/api';

@Component({
  imports: [...UI],
  template: `
    <main class="login">
      <section class="login-card">
        <div class="brand">
          <img src="logo.svg" width="36" alt="" />
          OpsPilot
        </div>
        <h1>Sign in to your workspace</h1>
        <p>Monitor services and respond to incidents.</p>
        <form class="stack" [formGroup]="form" (ngSubmit)="submit()">
          <label>
            Email address
            <input
              type="email"
              formControlName="email"
              autocomplete="username"
              placeholder="you@company.com"
            />
          </label>
          <label>
            Password
            <input
              type="password"
              formControlName="password"
              autocomplete="current-password"
              placeholder="Enter your password"
            />
          </label>
          @if (error() || auth.expired()) {
            <div class="error" role="alert">{{ error() || 'Session expired. Sign in again.' }}</div>
          }
          <button class="primary" [disabled]="busy()">
            {{ busy() ? 'Signing in…' : 'Sign in' }}
            <op-icon name="ArrowRight" />
          </button>
        </form>
        <div class="row muted">
          <op-icon name="LockKeyhole" [size]="14" />
          Access is managed by your administrator
        </div>
      </section>
    </main>
  `,
})
export class Login {
  auth = inject(Session);
  router = inject(Router);
  route = inject(ActivatedRoute);
  form = inject(FormBuilder).nonNullable.group({
    email: ['', [Validators.required, Validators.email]],
    password: ['', Validators.required],
  });
  busy = signal(false);
  error = signal('');
  async submit() {
    if (this.busy()) return;
    if (this.form.invalid) {
      this.error.set('Enter a valid email address and password.');
      return;
    }
    this.busy.set(true);
    const { email, password } = this.form.getRawValue();
    try {
      await this.auth.login(email, password);
      const next = this.route.snapshot.queryParamMap.get('next');
      await this.router.navigateByUrl(next?.startsWith('/') && !next.startsWith('//') ? next : '/overview');
    } catch (e) {
      this.error.set(message(e));
    } finally {
      this.busy.set(false);
    }
  }
}
@Component({
  imports: [...UI],
  template: `
    <op-header title="Access restricted" sub="Your current role does not permit this view." />
    <a class="btn" routerLink="/overview">Back to overview</a>
  `,
})
export class Forbidden {}
