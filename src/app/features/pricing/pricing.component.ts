import { Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Plan, PlanCatalog } from '../../core/models/models';
import { ApiService } from '../../core/services/api.service';

type Billing = 'monthly' | 'annual';

/** Public pricing. Plans, limits and prices come from the API's catalog, so they are defined in one place. */
@Component({
  selector: 'app-pricing',
  standalone: true,
  imports: [RouterLink],
  templateUrl: './pricing.component.html',
})
export class PricingComponent {
  private readonly api = inject(ApiService);

  readonly catalog = signal<PlanCatalog | null>(null);
  readonly error = signal<string | null>(null);
  readonly billing = signal<Billing>('monthly');
  readonly trialPlanName = computed(() => this.catalog()?.plans.find((p) => p.code === this.catalog()?.trial_plan)?.name ?? '');

  constructor() {
    void this.load();
  }

  async load() {
    const { data, error } = await this.api.get<PlanCatalog>('/api/plans');
    if (error) { this.error.set(error.message); return; }
    this.catalog.set(data);
  }

  price(plan: Plan) {
    const amount = this.billing() === 'annual' ? plan.annual_price_naira : plan.monthly_price_naira;
    return amount === null ? null : `₦${amount.toLocaleString('en-NG')}`;
  }

  features(plan: Plan) {
    const limit = (n: number | null, noun: string) => (n === null ? `Unlimited ${noun}` : `Up to ${n.toLocaleString('en-NG')} ${noun}`);
    return [
      limit(plan.max_units, 'units'),
      limit(plan.max_home_cells, 'homecells'),
      limit(plan.max_members, 'members'),
      plan.messaging ? 'Private member messaging' : null,
      plan.references ? 'Member references' : null,
      plan.sms_per_month === null ? 'SMS as needed' : plan.sms_per_month > 0 ? `${plan.sms_per_month} guarantor SMS a month` : null,
      'Public church page and application form',
    ].filter((f): f is string => f !== null);
  }

  isPopular(plan: Plan) {
    return plan.code === this.catalog()?.trial_plan;
  }
}
