import { CommonModule } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { ApiService } from '../../core/services/api.service';
import { compressProfileImage } from '../../core/utils/image-compression';
import { IconComponent } from '../../shared/icon/icon.component';

interface ApplicationUnit {
  id: string;
  community_id: string;
  community_name: string;
  community_slug: string;
  name: string;
}

interface ChurchMatch {
  id: string;
  name: string;
  slug: string;
  unit_count: number;
}

@Component({
  selector: 'app-apply',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterLink, IconComponent],
  templateUrl: './apply.component.html',
  styleUrl: './apply.component.scss',
})
export class ApplyComponent {
  private readonly api = inject(ApiService);
  /** Set on a church's own form (/c/:slug/apply): only that church's units are offered. */
  readonly churchSlug = inject(ActivatedRoute).snapshot.paramMap.get('slug');
  readonly units = signal<ApplicationUnit[]>([]);
  readonly churchName = computed(() => (this.churchSlug ? this.units()[0]?.community_name ?? null : null));
  /** General form (/apply): applicants find their church first, then apply on its own form. */
  readonly churchQuery = signal('');
  readonly churchResults = signal<ChurchMatch[]>([]);
  readonly searching = signal(false);
  private searchTimer: ReturnType<typeof setTimeout> | null = null;
  private searchSeq = 0;
  readonly loading = signal(true);
  readonly unitId = signal('');
  readonly fullName = signal('');
  readonly email = signal('');
  readonly phone = signal('');
  readonly headline = signal('');
  readonly bio = signal('');
  readonly skills = signal('');
  readonly services = signal('');
  readonly publicListing = signal(false);
  readonly photo = signal<File | null>(null);
  readonly photoPreview = signal<string | null>(null);
  readonly busy = signal(false);
  readonly error = signal<string | null>(null);
  readonly submitted = signal(false);

  constructor() {
    if (this.churchSlug) void this.loadUnits();
    else void this.searchChurches();
  }

  onChurchQuery(value: string) {
    this.churchQuery.set(value);
    if (this.searchTimer) clearTimeout(this.searchTimer);
    this.searchTimer = setTimeout(() => void this.searchChurches(), 250);
  }

  async searchChurches() {
    const seq = ++this.searchSeq;
    this.searching.set(true);
    const { data, error } = await this.api.get<ChurchMatch[]>('/api/churches', { q: this.churchQuery().trim() || null });
    if (seq !== this.searchSeq) return; // a newer search has started
    this.searching.set(false);
    this.loading.set(false);
    if (error) { this.error.set('Could not search churches. Please try again.'); return; }
    this.error.set(null);
    this.churchResults.set(data ?? []);
  }

  async loadUnits() {
    const { data, error } = await this.api.get<ApplicationUnit[]>('/api/application-units', { church: this.churchSlug });
    this.loading.set(false);
    if (error) { this.error.set('Could not load available Units. Please try again later.'); return; }
    this.units.set(data ?? []);
  }

  async selectPhoto(event: Event) {
    this.error.set(null);
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    if (!file) return;
    if (!['image/jpeg', 'image/png', 'image/webp'].includes(file.type)) {
      this.error.set('Choose a JPEG, PNG, or WebP photo.');
      input.value = '';
      return;
    }
    try {
      const compressed = await compressProfileImage(file);
      if (compressed.size > 102_400) {
        this.error.set('This photo could not be reduced below 100 KB. Choose a smaller image.');
        input.value = '';
        return;
      }
      const priorPreview = this.photoPreview();
      if (priorPreview) URL.revokeObjectURL(priorPreview);
      this.photo.set(compressed);
      this.photoPreview.set(URL.createObjectURL(compressed));
    } catch {
      this.error.set('Could not process that image. Please choose another photo.');
      input.value = '';
    }
  }

  async submit() {
    this.error.set(null);
    if (!this.unitId() || !this.fullName().trim() || !this.email().trim() || !this.phone().trim() || !this.photo()) {
      this.error.set('Complete your contact details, choose a unit, and add a profile photo.');
      return;
    }
    this.busy.set(true);
    // Photo and details travel in one request, so a failed submission leaves no orphaned upload.
    const form = new FormData();
    form.append('unit_id', this.unitId());
    form.append('full_name', this.fullName().trim());
    form.append('email', this.email().trim());
    form.append('phone', this.phone().trim());
    form.append('headline', this.headline().trim());
    form.append('bio', this.bio().trim());
    for (const skill of this.skills().split(',').map((item) => item.trim()).filter(Boolean)) form.append('skills', skill);
    for (const service of this.services().split(',').map((item) => item.trim()).filter(Boolean)) form.append('services', service);
    form.append('wants_public_listing', String(this.publicListing()));
    form.append('photo', this.photo()!, 'photo.jpg');
    const { error } = await this.api.post('/api/applications', form);
    this.busy.set(false);
    if (error) { this.error.set(error.message); return; }
    this.submitted.set(true);
  }
}
