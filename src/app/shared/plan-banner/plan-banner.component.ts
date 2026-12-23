import { DatePipe } from '@angular/common';
import { Component, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { AuthService } from '../../core/services/auth.service';

type Tone = 'info' | 'warning' | 'danger';

interface Banner {
  tone: Tone;
  title: string;
  text: string;
  date: string | null;
  dateLabel: string;
  action: boolean;
}

/**
 * Tells a church where it stands with its plan: trial countdown and "payment needed" for administrators,
 * and the read-only notice for everyone. The API enforces all of this; the banner only explains it.
 */
@Component({
  selector: 'app-plan-banner',
  standalone: true,
  imports: [DatePipe, RouterLink],
  template: `
    @if (banner(); as b) {
      <div role="status" class="border-b px-5 py-2.5 text-sm sm:px-7" [class]="toneClass[b.tone]">
        <div class="mx-auto flex max-w-[1600px] flex-wrap items-center justify-between gap-x-4 gap-y-1">
          <p class="m-0">
            <strong class="font-bold">{{ b.title }}</strong>
            <span class="ml-1">{{ b.text }}</span>
            @if (b.date) { <span class="ml-1">{{ b.dateLabel }} {{ b.date | date: 'd MMM y' }}.</span> }
          </p>
          @if (b.action) {
            <a routerLink="/admin" fragment="plan" class="shrink-0 text-xs font-bold underline underline-offset-2">View plan</a>
          }
        </div>
      </div>
    }
  `,
})
export class PlanBannerComponent {
  private readonly auth = inject(AuthService);

  readonly toneClass: Record<Tone, string> = {
    info: 'border-emerald-200 bg-emerald-50 text-emerald-950',
    warning: 'border-amber-200 bg-amber-50 text-amber-950',
    danger: 'border-red-200 bg-red-50 text-red-900',
  };

  readonly banner = computed<Banner | null>(() => {
    const sub = this.auth.subscription();
    if (!sub) return null;
    const role = this.auth.profile()?.role;
    const isAdmin = role === 'community_admin' || role === 'platform_admin';
    const days = sub.days_left ?? 0;

    switch (sub.state) {
      case 'trial':
        if (!isAdmin) return null;
        return {
          tone: days <= 3 ? 'warning' : 'info',
          title: `Free trial: ${days} ${days === 1 ? 'day' : 'days'} left.`,
          text: `You're trying the ${sub.plan.name} plan. Choose a plan to keep everything running after the trial.`,
          date: sub.access_ends_at, dateLabel: 'Trial ends', action: true,
        };
      case 'active':
        if (!isAdmin || sub.status !== 'cancelled' || days > 7) return null;
        return {
          tone: 'warning', title: 'Your plan will not renew.', text: 'Netrufy keeps working until the end of the paid period.',
          date: sub.access_ends_at, dateLabel: 'Paid until', action: true,
        };
      case 'grace':
        if (!isAdmin) return null;
        return {
          tone: 'danger',
          title: 'Payment needed.',
          text: `Your ${sub.status === 'trialing' ? 'free trial' : 'plan'} has ended. Everything still works for now, but Netrufy becomes read-only if the plan isn't renewed.`,
          date: sub.grace_ends_at, dateLabel: 'Read-only from', action: true,
        };
      case 'read_only':
      case 'archived':
        return {
          tone: 'warning',
          title: 'Read-only.',
          text: isAdmin
            ? "Your church's subscription has ended. Members can browse, but nothing new can be added until you renew the plan."
            : "Your church's subscription has ended. You can browse, but nothing new can be added until an administrator renews the plan.",
          date: null, dateLabel: '', action: isAdmin,
        };
      default:
        return null;
    }
  });
}
