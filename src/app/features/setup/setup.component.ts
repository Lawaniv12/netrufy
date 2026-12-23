import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { ChurchSetup, SetupUnit } from '../../core/models/models';
import { ApiService } from '../../core/services/api.service';
import { AuthService } from '../../core/services/auth.service';

type Step = 'church' | 'units' | 'heads' | 'share';

interface UnitHeadResult { assigned: boolean; full_name: string; invite_url: string | null }

/**
 * Setup for a church that has just signed up: church details, units (within the plan's limit),
 * a head for each unit, then the links to share. Admins can come back here at any time.
 */
@Component({
  selector: 'app-setup',
  standalone: true,
  imports: [FormsModule, RouterLink],
  templateUrl: './setup.component.html',
})
export class SetupComponent {
  private readonly api = inject(ApiService);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);

  readonly steps: { id: Step; label: string }[] = [
    { id: 'church', label: 'Church details' },
    { id: 'units', label: 'Units' },
    { id: 'heads', label: 'Unit heads' },
    { id: 'share', label: 'Share & finish' },
  ];
  readonly suggestions = ['Choir', 'Ushering', 'Protocol', 'Media', 'Children', 'Prayer', 'Sanctuary', 'Welfare', 'Evangelism', 'Youth'];

  readonly setup = signal<ChurchSetup | null>(null);
  readonly loadError = signal<string | null>(null);
  readonly step = signal<Step>('church');
  readonly busy = signal(false);
  readonly message = signal<{ text: string; ok: boolean } | null>(null);

  // Step 1
  churchName = '';
  slug = '';
  // Step 2
  newUnit = '';
  // Step 3: one form per unit, keyed by unit id
  readonly headForms = signal<Record<string, { full_name: string; email: string }>>({});
  readonly sentLinks = signal<Record<string, string>>({});
  readonly copied = signal<string | null>(null);
  /** The unit whose "add another head" form is open. */
  readonly addingHead = signal<string | null>(null);

  readonly units = computed(() => (this.setup()?.units ?? []).filter((u) => u.kind === 'unit'));
  readonly maxUnits = computed(() => this.setup()?.subscription.plan.max_units ?? null);
  readonly atUnitLimit = computed(() => {
    const max = this.maxUnits();
    return max !== null && this.units().length >= max;
  });
  readonly canWrite = computed(() => this.setup()?.subscription.can_write ?? true);
  readonly finished = computed(() => !!this.setup()?.church.setup_completed_at);
  readonly unitsWithoutHead = computed(() => this.units().filter((u) => !u.leaders.length && !u.pending_heads.length));
  readonly unusedSuggestions = computed(() => {
    const taken = new Set(this.units().map((u) => u.name.toLowerCase()));
    return this.suggestions.filter((s) => !taken.has(s.toLowerCase()));
  });

  constructor() {
    void this.load(true);
  }

  async load(first = false) {
    const { data, error } = await this.api.get<ChurchSetup>('/api/setup');
    if (error) { this.loadError.set(error.message); return; }
    this.setup.set(data);
    if (first) {
      this.churchName = data!.church.name;
      this.slug = data!.church.slug;
    }
    const forms = { ...this.headForms() };
    for (const unit of data!.units) forms[unit.id] ??= { full_name: '', email: '' };
    this.headForms.set(forms);
  }

  go(step: Step) {
    this.message.set(null);
    this.step.set(step);
    window.scrollTo({ top: 0 });
  }

  stepIndex(step: Step) {
    return this.steps.findIndex((s) => s.id === step);
  }

  // ---- Step 1 ----
  async saveChurch() {
    const body: { name: string; slug?: string } = { name: this.churchName.trim() };
    if (!this.finished()) body.slug = this.slug.trim();
    if (await this.run(() => this.api.patch<{ name: string; slug: string }>('/api/setup/church', body))) {
      await this.auth.refreshProfile();
      this.go('units');
    }
  }

  // ---- Step 2 ----
  async addUnit(name = this.newUnit) {
    if (!name.trim()) return;
    if (await this.run(() => this.api.post('/api/admin/groups', { name: name.trim(), kind: 'unit' }))) {
      this.newUnit = '';
      await this.load();
      await this.auth.refreshProfile(); // usage counts in the plan banner and admin page
    }
  }

  async removeUnit(unit: SetupUnit) {
    if (!confirm(`Remove ${unit.name}?`)) return;
    if (await this.run(() => this.api.delete(`/api/admin/groups/${unit.id}`))) {
      await this.load();
      await this.auth.refreshProfile();
    }
  }

  // ---- Step 3 ----
  headForm(unitId: string) {
    return this.headForms()[unitId] ?? { full_name: '', email: '' };
  }

  async inviteHead(unit: SetupUnit) {
    const form = this.headForm(unit.id);
    const result = await this.run(() => this.api.post<UnitHeadResult>('/api/setup/unit-heads', {
      unit_id: unit.id, full_name: form.full_name.trim(), email: form.email.trim(),
    }));
    if (!result) return;
    this.headForms.update((f) => ({ ...f, [unit.id]: { full_name: '', email: '' } }));
    this.addingHead.set(null);
    if (result.invite_url) this.sentLinks.update((l) => ({ ...l, [unit.id]: result.invite_url! }));
    this.message.set({
      ok: true,
      text: result.assigned
        ? `${result.full_name} is now head of ${unit.name}.`
        : `Invitation emailed to ${result.full_name}. They become head of ${unit.name} when they accept.`,
    });
    await this.load();
  }

  async cancelInvite(unit: SetupUnit, inviteId: string) {
    if (await this.run(() => this.api.delete(`/api/setup/unit-heads/${inviteId}`))) {
      this.sentLinks.update((l) => {
        const { [unit.id]: _removed, ...rest } = l;
        return rest;
      });
      await this.load();
    }
  }

  // ---- Step 4 ----
  async copy(text: string) {
    try {
      await navigator.clipboard.writeText(text);
      this.copied.set(text);
      setTimeout(() => this.copied.set(null), 2000);
    } catch {
      prompt('Copy this link:', text);
    }
  }

  async finish() {
    if (await this.run(() => this.api.post('/api/setup/complete'))) {
      await this.auth.refreshProfile();
      await this.router.navigateByUrl('/admin');
    }
  }

  /** Runs a request, showing its error. Returns the response data, or null when it failed. */
  private async run<T>(request: () => Promise<{ data: T | null; error: { message: string } | null }>): Promise<T | null> {
    this.busy.set(true);
    this.message.set(null);
    const { data, error } = await request();
    this.busy.set(false);
    if (error) {
      this.message.set({ text: error.message, ok: false });
      return null;
    }
    return data ?? ({} as T);
  }
}
