import { ChangeDetectionStrategy, Component, input } from '@angular/core';

/**
 * Netrufy logo: an "n" drawn as an arch between two people, with a lime node
 * for the connection. `tone="light"` is for dark backgrounds.
 */
@Component({
  selector: 'app-logo',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'inline-flex items-center' },
  template: `
    <span class="inline-flex items-center gap-2.5">
      <svg [attr.width]="size()" [attr.height]="size()" viewBox="0 0 36 36" aria-hidden="true">
        <rect width="36" height="36" rx="10" [attr.fill]="tone() === 'light' ? '#d9f36a' : '#123d32'" />
        <path d="M11.5 26V18a6.5 6.5 0 0 1 13 0v8" fill="none" [attr.stroke]="tone() === 'light' ? '#123d32' : '#ffffff'" stroke-width="3.4" stroke-linecap="round" />
        <circle cx="26.6" cy="9.4" r="2.9" [attr.fill]="tone() === 'light' ? '#123d32' : '#d9f36a'" />
      </svg>
      @if (showWordmark()) {
        <span class="text-[17px] font-bold tracking-[-0.03em]" [class]="tone() === 'light' ? 'text-white' : 'text-[var(--ink)]'">netrufy</span>
      }
    </span>
  `,
})
export class LogoComponent {
  readonly tone = input<'dark' | 'light'>('dark');
  readonly size = input(32);
  readonly showWordmark = input(true);
}
