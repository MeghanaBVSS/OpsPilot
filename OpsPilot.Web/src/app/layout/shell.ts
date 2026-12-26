import { Component, inject, signal, computed, HostListener } from '@angular/core';
import { Router, RouterLinkActive, RouterOutlet, NavigationEnd } from '@angular/router';
import { filter, map, startWith } from 'rxjs';
import { toSignal } from '@angular/core/rxjs-interop';
import { Live } from '../core/live';
import { Workspace, stamp } from '../core/api';
import { menu } from '../routes';
import { Action, UI } from '../shared/ui';
import { Theme } from '../core/theme';
@Component({
  imports: [...UI, RouterOutlet, RouterLinkActive],
  providers: [Workspace, Live],
  template: `
    <div class="shell" [class.folded]="folded()" [class.open]="open()">
      <a class="skip" href="#main">Skip to content</a>
      @if (open()) {
        <button aria-label="Close navigation" class="veil" (click)="open.set(false)"></button>
      }
      <aside>
        <a routerLink="/overview" class="brand">
          <img src="logo.svg" alt="" width="30" />
          <span>OpsPilot</span>
        </a>
        <nav aria-label="Workspace">
          @for (group of groups; track group) {
            @if (has(group)) {
              <div class="group">{{ group }}</div>
              @for (item of links(); track item.path) {
                @if (item.group === group) {
                  <a
                    [routerLink]="'/' + item.path"
                    routerLinkActive="active"
                    [matTooltip]="folded() ? item.title : ''"
                    matTooltipPosition="right"
                    [attr.aria-label]="item.title"
                    (click)="close()"
                  >
                    <op-icon [name]="item.icon" [size]="18" />
                    <span>{{ item.title }}</span>
                  </a>
                }
              }
            }
          }
        </nav>
        <div class="side-foot">
          <op-icon name="Radio" />
          <span>{{ ws.info.data()?.environment || 'Connecting…' }}</span>
        </div>
      </aside>
      <div class="workspace">
        <header class="top">
          <button class="icon-only desktop" aria-label="Collapse sidebar" (click)="folded.set(!folded())">
            <op-icon name="PanelLeft" />
          </button>
          <button class="icon-only mobile" (click)="open.set(true)" aria-label="Open navigation">
            <op-icon name="Menu" />
          </button>
          <span class="divider"></span>
          <span class="crumb">{{ current()?.group }}</span>
          <op-icon name="ChevronRight" [size]="14" />
          <b>{{ current()?.title }}</b>
          <div class="row right">
            <span
              class="connection"
              role="status"
              [attr.data-state]="live.status()"
              [matTooltip]="'Real-time · ' + live.status()"
            >
              <i></i>
              <span>{{ live.status() }}</span>
            </span>
            <button
              class="icon-only"
              aria-label="Change theme"
              matTooltip="Change theme"
              (click)="theme.toggle()"
            >
              <op-icon [name]="theme.light() ? 'Moon' : 'Sun'" />
            </button>
            <button
              class="icon-only"
              aria-label="Notifications"
              [attr.aria-expanded]="popup() === 'notifications'"
              (click)="toggle('notifications')"
            >
              <op-icon name="Bell" />
              @if (live.unread()) {
                <span class="counter">{{ live.unread() }}</span>
              }
            </button>
            <span class="divider"></span>
            <button
              class="profile"
              [attr.aria-expanded]="popup() === 'profile'"
              aria-label="Profile menu"
              (click)="toggle('profile')"
            >
              <span class="avatar">{{ auth.initials() }}</span>
              <span class="person">
                {{ auth.user()?.displayName }}
                <small>{{ auth.user()?.roles?.join(' · ') }}</small>
              </span>
              <op-icon name="ChevronDown" [size]="14" />
            </button>
          </div>
          @if (popup()) {
            <button class="dismiss" aria-label="Dismiss menu" (click)="close()"></button>
            <div class="popup panel stack">
              @if (popup() === 'profile') {
                <strong>{{ auth.user()?.email }}</strong>
                <a routerLink="/settings" (click)="close()">Profile & settings</a>
                <button (click)="logout()">
                  Sign out
                  <op-icon name="LogOut" />
                </button>
              } @else {
                <div class="row between">
                  <h2>Notifications</h2>
                  <button (click)="live.mark()" [disabled]="!live.unread()">Mark all read</button>
                </div>
                <small>This session · {{ live.unread() }} unread</small>
                @for (n of live.notices(); track n.event.eventId) {
                  <a
                    class="notice"
                    [class.unread]="!n.read"
                    [routerLink]="n.route"
                    (click)="live.mark(n.event.eventId); close()"
                  >
                    <div class="row between">
                      <b>{{ n.label }}</b>
                      <op-badge [value]="n.level" />
                    </div>
                    <small>
                      {{
                        n.event.serviceId
                          ? ws.name(n.event.serviceId)
                          : n.event.incidentId
                            ? 'Incident ' + n.event.incidentId.slice(0, 8)
                            : 'Chaos Lab'
                      }}
                      · {{ stamp(n.event.occurredAt, true) }}
                    </small>
                  </a>
                } @empty {
                  <p>No live notifications yet.</p>
                }
                <small>Recent actions</small>
                @for (n of action.ui.notices(); track $index) {
                  <p [class.error]="n.error">{{ n.text }}</p>
                } @empty {
                  <p>No session activity yet.</p>
                }
              }
            </div>
          }
        </header>
        <main id="main" tabindex="-1" class="content">
          @if (ws.info.state().error) {
            <p class="error">{{ ws.info.state().error }}</p>
          }
          <router-outlet />
        </main>
      </div>
    </div>
  `,
})
export class Shell {
  ws = inject(Workspace);
  auth = this.ws.auth;
  live = this.ws.live;
  stamp = stamp;
  theme = inject(Theme);
  action = new Action();
  router = inject(Router);
  folded = signal(false);
  open = signal(false);
  popup = signal('');
  groups = ['operations', 'intelligence', 'tools', 'administration'];
  links = computed(() =>
    menu.filter(
      (m) =>
        this.auth.can(m.scope) &&
        (!['copilot', 'postmortems', 'handover'].includes(m.path) || this.ws.copilotAvailable()) &&
        (m.path !== 'chaos' || this.ws.info.data()?.chaos),
    ),
  );
  current = toSignal(
    this.router.events.pipe(
      filter((e) => e instanceof NavigationEnd),
      startWith(null),
      map(() => menu.find((m) => this.router.url.split(/[/?]/)[1] === m.path)),
    ),
  );
  has(group: string) {
    return this.links().some((m) => m.group === group);
  }
  toggle(name: string) {
    this.popup.update((p) => (p === name ? '' : name));
  }
  @HostListener('document:keydown.escape') close() {
    this.popup.set('');
    this.open.set(false);
  }
  logout() {
    this.action.run(this.ws.api.post('auth/logout'), () => {
      this.live.stop();
      this.action.ui.notices.set([]);
      this.auth.clear();
    });
  }
}
