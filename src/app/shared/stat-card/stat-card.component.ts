import { CommonModule } from '@angular/common';
import { Component, Input } from '@angular/core';
import { IconComponent, IconName } from '../icon/icon.component';

export type StatCardTone = 'green' | 'blue' | 'amber' | 'slate';

@Component({
  selector: 'app-stat-card',
  standalone: true,
  imports: [CommonModule, IconComponent],
  template: `
    <div class="dashboard-card h-full rounded-xl border border-slate-200 bg-white p-4 sm:p-5">
      <div class="flex items-center justify-between gap-3">
        <div>
          <p class="text-[13px] font-semibold text-slate-500">{{ label }}</p>
          <p class="mt-2 text-[32px] font-bold leading-none tracking-[-0.04em] text-slate-900">{{ value }}</p>
        </div>
        <div class="hidden h-11 w-11 shrink-0 items-center justify-center rounded-xl min-[400px]:flex" [ngClass]="toneClasses[tone]">
          <app-icon [name]="iconName" [size]="20" />
        </div>
      </div>

      <div class="mt-4 flex items-center justify-between gap-3">
        <p class="text-sm text-slate-500">{{ description }}</p>
        @if (delta) {
          <span class="inline-flex items-center rounded-full px-2 py-1 text-[11px] font-bold" [ngClass]="deltaClasses[tone]">
            {{ delta }}
          </span>
        }
      </div>
    </div>
  `,
})
export class StatCardComponent {
  @Input() label = 'Members';
  @Input() value = '0';
  @Input() description = 'Across your community';
  @Input() delta = '';
  @Input() icon = '•';
  @Input() tone: StatCardTone = 'green';

  readonly toneClasses: Record<StatCardTone, string> = {
    green: 'bg-netrust-paper text-netrust-green',
    blue: 'bg-[var(--blue-50)] text-[var(--blue)]',
    amber: 'bg-[var(--amber-50)] text-[var(--amber)]',
    slate: 'bg-slate-100 text-slate-700',
  };

  /** Picks an icon from the label, so callers need not change. */
  get iconName(): IconName {
    const label = this.label.toLowerCase();
    if (label.includes('home')) return 'home';
    if (label.includes('leader')) return 'shield-check';
    if (label.includes('joined') || label.includes('new')) return 'user-plus';
    if (label.includes('unit') || label.includes('group')) return 'layers';
    if (label.includes('report') || label.includes('moderation') || label.includes('trust')) return 'shield-check';
    if (label.includes('application') || label.includes('pending') || label.includes('request')) return 'user-plus';
    if (label.includes('invite')) return 'mail';
    if (label.includes('message')) return 'message';
    if (label.includes('member') || label.includes('people')) return 'users';
    return 'sparkles';
  }

  readonly deltaClasses: Record<StatCardTone, string> = {
    green: 'bg-netrust-paper text-netrust-green',
    blue: 'bg-[var(--blue-50)] text-[var(--blue)]',
    amber: 'bg-[var(--amber-50)] text-[var(--amber)]',
    slate: 'bg-slate-100 text-slate-700',
  };
}
