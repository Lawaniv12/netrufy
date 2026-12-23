import { Component, Input } from '@angular/core';
import { IconComponent, IconName } from '../icon/icon.component';

export interface ActivityItem {
  id: string;
  title: string;
  detail: string;
  at: string;
  tone?: 'green' | 'blue' | 'amber' | 'slate';
}

@Component({
  selector: 'app-activity-feed',
  standalone: true,
  imports: [IconComponent],
  template: `
    <section class="ws-card ws-pad">
      <div class="ws-head mb-5">
        <span class="ws-icon" data-tone="lime"><app-icon name="activity" [size]="20" /></span>
        <div class="ws-head-text">
          <p class="ws-eyebrow">Activity</p>
          <h2 class="ws-title">Recent updates</h2>
        </div>
      </div>

      @if (items.length) {
        <ol class="feed">
          @for (item of items; track item.id) {
            <li class="feed-item">
              <span class="feed-icon" [attr.data-tone]="item.tone ?? 'slate'"><app-icon [name]="iconFor(item)" [size]="14" /></span>
              <div class="min-w-0 flex-1">
                <div class="flex items-baseline justify-between gap-3">
                  <p class="text-sm font-semibold text-[var(--ink)]">{{ item.title }}</p>
                  <time [attr.datetime]="item.at" class="shrink-0 text-xs text-[var(--subtle)]">{{ relativeTime(item.at) }}</time>
                </div>
                <p class="mt-0.5 text-[13px] leading-relaxed text-[var(--muted)]">{{ item.detail }}</p>
              </div>
            </li>
          }
        </ol>
      } @else {
        <p class="rounded-xl bg-[var(--surface-soft)] px-4 py-3 text-[13px] text-[var(--muted)]">No recent activity yet.</p>
      }
    </section>
  `,
  styles: [`
    .feed { position: relative; margin: 0; padding: 0; list-style: none; }
    .feed-item { position: relative; display: flex; gap: 12px; padding-bottom: 18px; }
    .feed-item:last-child { padding-bottom: 0; }
    .feed-item:not(:last-child)::before { position: absolute; top: 32px; bottom: 4px; left: 14px; width: 1px; background: var(--line); content: ''; }
    .feed-icon { display: grid; width: 29px; height: 29px; flex: 0 0 29px; place-items: center; border: 1px solid var(--line); border-radius: 50%; background: var(--surface-soft); color: var(--ink-2); }
    .feed-icon[data-tone='green'] { border-color: var(--brand-100); background: var(--brand-50); color: var(--brand-700); }
    .feed-icon[data-tone='blue'] { border-color: #d7e2f8; background: var(--blue-50); color: var(--blue); }
    .feed-icon[data-tone='amber'] { border-color: #f3dfb8; background: var(--amber-50); color: var(--amber); }
  `],
})
export class ActivityFeedComponent {
  @Input() items: ActivityItem[] = [];

  iconFor(item: ActivityItem): IconName {
    const title = item.title.toLowerCase();
    if (title.includes('reject') || title.includes('declin') || title.includes('remov')) return 'x';
    if (title.includes('approv') || title.includes('verif') || title.includes('accept')) return 'check';
    if (title.includes('invite')) return 'mail';
    if (title.includes('report')) return 'flag';
    if (title.includes('appl') || title.includes('join')) return 'user-plus';
    if (title.includes('message')) return 'message';
    return 'activity';
  }

  relativeTime(value: string): string {
    const timestamp = Date.parse(value);
    if (!Number.isFinite(timestamp)) return '';
    const elapsed = Math.max(0, Date.now() - timestamp);
    const minutes = Math.floor(elapsed / 60_000);
    if (minutes < 1) return 'Just now';
    if (minutes < 60) return `${minutes}m ago`;
    const hours = Math.floor(minutes / 60);
    if (hours < 24) return `${hours}h ago`;
    const days = Math.floor(hours / 24);
    if (days < 7) return `${days}d ago`;
    return new Date(timestamp).toLocaleDateString(undefined, { month: 'short', day: 'numeric' });
  }
}
