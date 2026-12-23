import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { AuthService } from '../../core/services/auth.service';
import { LogoComponent } from '../logo/logo.component';

/** Public-site footer. Links only to pages that exist. */
@Component({
  selector: 'app-site-footer',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, LogoComponent],
  template: `
    <footer class="border-t border-[var(--line)] bg-white">
      <div class="mx-auto grid w-full max-w-content gap-10 px-5 py-14 sm:px-8 md:grid-cols-[1.4fr_1fr_1fr_1fr] md:gap-8">
        <div class="max-w-xs">
          <a routerLink="/" aria-label="Netrufy home" class="inline-flex no-underline"><app-logo /></a>
          <p class="mt-4 text-sm leading-6 text-[var(--muted)]">The people, skills and services in your church community, easy to find.</p>
        </div>
        <nav aria-label="Explore">
          <h2 class="text-xs font-bold uppercase tracking-[0.12em] text-[var(--ink)]">Explore</h2>
          <ul class="mt-4 grid gap-3 p-0 text-sm" role="list">
            <li><a routerLink="/directory" class="footer-link">Search the directory</a></li>
            <li><a routerLink="/directory" [queryParams]="{ q: 'Service' }" class="footer-link">Find a service</a></li>
            <li><a routerLink="/apply" class="footer-link">Apply to join a unit</a></li>
          </ul>
        </nav>
        <nav aria-label="For churches">
          <h2 class="text-xs font-bold uppercase tracking-[0.12em] text-[var(--ink)]">For churches</h2>
          <ul class="mt-4 grid gap-3 p-0 text-sm" role="list">
            <li><a routerLink="/pricing" class="footer-link">Plans and pricing</a></li>
            <li><a routerLink="/start" class="footer-link">Start a free trial</a></li>
          </ul>
        </nav>
        <nav aria-label="Account">
          <h2 class="text-xs font-bold uppercase tracking-[0.12em] text-[var(--ink)]">Account</h2>
          <ul class="mt-4 grid gap-3 p-0 text-sm" role="list">
            @if (auth.isAuthed()) {
              <li><a routerLink="/profile" class="footer-link">My profile</a></li>
            } @else {
              <li><a routerLink="/login" class="footer-link">Member sign in</a></li>
            }
          </ul>
        </nav>
      </div>
      <div class="border-t border-[var(--line)]">
        <div class="mx-auto flex w-full max-w-content flex-col gap-2 px-5 py-6 text-[13px] text-[var(--muted)] sm:flex-row sm:items-center sm:justify-between sm:px-8">
          <p class="m-0">© {{ year }} Netrufy</p>
          <p class="m-0">Membership is confirmed by unit leaders. It is not a professional certification.</p>
        </div>
      </div>
    </footer>
  `,
  styles: [`
    .footer-link { color: var(--muted); text-decoration: none; transition: color var(--duration) ease; }
    .footer-link:hover { color: var(--brand); }
  `],
})
export class SiteFooterComponent {
  protected readonly auth = inject(AuthService);
  protected readonly year = new Date().getFullYear();
}
