import { Injectable, effect, signal } from '@angular/core';
@Injectable({ providedIn: 'root' })
export class Theme {
  light = signal(localStorage.getItem('op-theme') === 'light');
  constructor() {
    effect(() => {
      document.documentElement.classList.toggle('light', this.light());
      localStorage.setItem('op-theme', this.light() ? 'light' : 'dark');
    });
  }
  toggle() {
    this.light.update((v) => !v);
  }
}
