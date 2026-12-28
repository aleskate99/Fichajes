import { DOCUMENT } from '@angular/common';
import { inject, Injectable, signal } from '@angular/core';

@Injectable({ providedIn: 'root' })
export class ThemeService {
  private readonly document = inject(DOCUMENT);
  readonly isDark = signal(false);

  constructor() {
    let isDark = false;
    try {
      isDark = this.document.defaultView?.localStorage.getItem('fichappjes-theme') === 'dark';
    } catch {
      isDark = false;
    }
    this.apply(isDark);
  }

  toggle(): void {
    this.apply(!this.isDark());
  }

  private apply(isDark: boolean): void {
    this.isDark.set(isDark);
    this.document.documentElement.setAttribute('data-theme', isDark ? 'dark' : 'light');
    try {
      this.document.defaultView?.localStorage.setItem('fichappjes-theme', isDark ? 'dark' : 'light');
    } catch {
      // The selected theme still applies for this session when storage is unavailable.
    }
  }
}
