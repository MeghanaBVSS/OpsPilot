import { Component, inject } from '@angular/core';
import { bootstrapApplication } from '@angular/platform-browser';
import {
  provideRouter,
  RouterOutlet,
  withComponentInputBinding,
  withInMemoryScrolling,
} from '@angular/router';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { authInterceptor } from './app/core/auth';
import { routes } from './app/routes';
import { Feedback } from './app/shared/ui';
import { Theme } from './app/core/theme';
@Component({
  selector: 'op-root',
  imports: [RouterOutlet],
  template: `
    <router-outlet />
    <div role="status">
      @if (ui.toast(); as t) {
        <button class="toast" [class.error]="t.error" (click)="ui.toast.set(null)">{{ t.text }}</button>
      }
    </div>
  `,
})
class Root {
  ui = inject(Feedback);
  theme = inject(Theme);
}
bootstrapApplication(Root, {
  providers: [
    provideHttpClient(withInterceptors([authInterceptor])),
    provideRouter(
      routes,
      withComponentInputBinding(),
      withInMemoryScrolling({ scrollPositionRestoration: 'top' }),
    ),
  ],
}).catch(() => console.error('OpsPilot startup failed'));
