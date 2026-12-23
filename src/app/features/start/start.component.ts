import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { PlanCatalog } from '../../core/models/models';
import { ApiService } from '../../core/services/api.service';
import { AuthService } from '../../core/services/auth.service';
import { SessionStore, StoredSession } from '../../core/services/session.store';

interface SlugCheck { slug: string; available: boolean; reason: string | null }
interface SignupResponse { session: StoredSession | null; confirmation_required: boolean; slug: string }

/**
 * "Start your free trial": creates the church, its trial, and the admin's account in one step.
 * The admin then confirms their email and lands on /setup.
 */
@Component({
  selector: 'app-start',
  standalone: true,
  imports: [FormsModule, RouterLink],
  templateUrl: './start.component.html',
})
export class StartComponent {
  private readonly api = inject(ApiService);
  private readonly auth = inject(AuthService);
  private readonly sessions = inject(SessionStore);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);

  readonly origin = window.location.origin.replace(/^https?:\/\//, '');
  readonly catalog = signal<PlanCatalog | null>(null);
  readonly chosenPlan = this.route.snapshot.queryParamMap.get('plan');

  churchName = '';
  readonly slug = signal('');
  slugEdited = false;
  fullName = '';
  phone = '';
  email = '';
  password = '';

  readonly slugCheck = signal<SlugCheck | null>(null);
  readonly checkingSlug = signal(false);
  readonly busy = signal(false);
  readonly error = signal<string | null>(null);
  readonly sentTo = signal<string | null>(null);

  readonly trialPlanName = computed(() => {
    const c = this.catalog();
    return c?.plans.find((p) => p.code === c.trial_plan)?.name ?? '';
  });
  readonly chosenPlanName = computed(() => this.catalog()?.plans.find((p) => p.code === this.chosenPlan)?.name ?? null);

  private slugTimer: ReturnType<typeof setTimeout> | undefined;

  constructor() {
    void this.api.get<PlanCatalog>('/api/plans').then(({ data }) => this.catalog.set(data));
  }

  onChurchNameChange(value: string) {
    this.churchName = value;
    if (!this.slugEdited) this.setSlug(toSlug(value));
  }

  onSlugChange(value: string) {
    this.slugEdited = true;
    this.setSlug(toSlug(value, false));
  }

  private setSlug(value: string) {
    this.slug.set(value);
    this.slugCheck.set(null);
    clearTimeout(this.slugTimer);
    if (value.replace(/-/g, '').length < 3) return;
    this.checkingSlug.set(true);
    this.slugTimer = setTimeout(() => void this.checkSlug(value), 400);
  }

  private async checkSlug(value: string) {
    const { data } = await this.api.get<SlugCheck>('/api/churches/slug-check', { slug: value });
    if (this.slug() !== value) return; // the address changed while we were checking
    this.checkingSlug.set(false);
    this.slugCheck.set(data);
  }

  async submit() {
    this.error.set(null);
    this.busy.set(true);
    const { data, error } = await this.api.post<SignupResponse>('/api/churches/signup', {
      church_name: this.churchName.trim(),
      slug: toSlug(this.slug()),
      full_name: this.fullName.trim(),
      phone: this.phone.trim(),
      email: this.email.trim(),
      password: this.password,
    });
    if (error) {
      this.busy.set(false);
      this.error.set(error.message);
      return;
    }
    if (data!.session) {
      // Email confirmation is switched off (local development): go straight to setup.
      this.sessions.set(data!.session);
      await this.auth.refreshProfile();
      await this.router.navigateByUrl('/setup');
      return;
    }
    this.busy.set(false);
    this.sentTo.set(this.email.trim());
  }
}

/** "Grace Chapel, Lekki" -> "grace-chapel-lekki". Same rule as the API's NormalizeSlug. */
function toSlug(value: string, trimEnd = true) {
  let slug = value.toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-+/, '');
  if (trimEnd) slug = slug.replace(/-+$/, '');
  return slug.slice(0, 40);
}
