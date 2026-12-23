import { Component, inject, OnDestroy, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { Subscription } from 'rxjs';
import { ApiService } from '../../core/services/api.service';
import { AuthService } from '../../core/services/auth.service';
import { DashboardNavItem, DashboardShellComponent } from '../../shared/dashboard-shell/dashboard-shell.component';
import { MyProfile, ProfileLink, Visibility } from '../../core/models/models';
import { compressProfileImage } from '../../core/utils/image-compression';

const FIELDS: Array<{ key: string; label: string }> = [
  { key: 'listed', label: 'Show my profile to signed-in members' },
  { key: 'photo', label: 'Profile photo' },
  { key: 'headline', label: 'Headline' },
  { key: 'bio', label: 'Bio' },
  { key: 'skills', label: 'Skills' },
  { key: 'services', label: 'Services offered' },
  { key: 'location', label: 'Location' },
  { key: 'units', label: 'Units / groups' },
  { key: 'links', label: 'Portfolio links' },
  { key: 'cv', label: 'CV / résumé' },
  { key: 'trust', label: 'Guarantors & testimonials' },
  { key: 'contact', label: 'Contact (phone)' },
];

type ProfileTab = 'details' | 'privacy' | 'links';

/**
 * Self-service profile editor. Server-enforced limits this UI respects:
 * role/community_id/phone are not editable (no such inputs are rendered),
 * and `visibility` levels are 'private' | 'community' | 'viewers' only.
 */
@Component({
  selector: 'app-profile',
  standalone: true,
  imports: [FormsModule, DashboardShellComponent],
  templateUrl: './profile.component.html',
})
export class ProfileComponent implements OnDestroy {
  private readonly api = inject(ApiService);
  private readonly auth = inject(AuthService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly fragmentSubscription: Subscription;

  readonly fields = FIELDS;
  readonly activeTab = signal<ProfileTab>('details');
  readonly navItems: DashboardNavItem[] = [
    { label: 'Details', route: '/profile', fragment: 'details' },
    { label: 'Privacy', route: '/profile', fragment: 'privacy' },
    { label: 'Links', route: '/profile', fragment: 'links' },
  ];
  readonly profile = signal<MyProfile | null>(this.auth.profile());
  readonly saving = signal(false);
  readonly savedAt = signal<Date | null>(null);
  readonly error = signal<string | null>(null);
  readonly skillsText = signal('');
  readonly servicesText = signal('');
  readonly links = signal<ProfileLink[]>([]);
  readonly linkKind = signal<ProfileLink['kind']>('portfolio');
  readonly linkUrl = signal('');
  readonly linksBusy = signal(false);
  readonly linksError = signal<string | null>(null);
  readonly photoBusy = signal(false);
  readonly photoError = signal<string | null>(null);

  constructor() {
    this.fragmentSubscription = this.route.fragment.subscribe((fragment) => {
      this.activeTab.set(fragment === 'privacy' || fragment === 'links' ? fragment : 'details');
    });
    const p = this.auth.profile();
    if (p) {
      this.skillsText.set((p.skills ?? []).join(', '));
      this.servicesText.set((p.services ?? []).join(', '));
      void this.loadLinks(p.id);
    }
  }

  ngOnDestroy() {
    this.fragmentSubscription.unsubscribe();
  }

  setActiveTab(tab: ProfileTab) {
    this.activeTab.set(tab);
    void this.router.navigate([], { relativeTo: this.route, fragment: tab });
  }

  async loadLinks(profileId: string) {
    const { data } = await this.api.get<ProfileLink[]>('/api/profile/links');
    this.links.set(data ?? []);
  }

  async addLink() {
    const p = this.profile();
    const url = this.linkUrl().trim();
    if (!p) return;
    let parsed: URL;
    try { parsed = new URL(url); } catch { this.linksError.set('Enter a complete link starting with https://'); return; }
    if (!['http:', 'https:'].includes(parsed.protocol) || url.length > 500) {
      this.linksError.set('Use a valid http or https link (maximum 500 characters).');
      return;
    }
    this.linksBusy.set(true);
    this.linksError.set(null);
    const { error } = await this.api.post('/api/profile/links', { kind: this.linkKind(), url });
    this.linksBusy.set(false);
    if (error) { this.linksError.set(error.message); return; }
    this.linkUrl.set('');
    await this.loadLinks(p.id);
  }

  async removeLink(linkId: string) {
    const p = this.profile();
    if (!p) return;
    const { error } = await this.api.delete(`/api/profile/links/${linkId}`);
    if (error) { this.linksError.set(error.message); return; }
    await this.loadLinks(p.id);
  }

  linkLabel(kind: ProfileLink['kind']) {
    return ({ portfolio: 'Portfolio', linkedin: 'LinkedIn', github: 'GitHub', website: 'Website', other: 'Other' })[kind];
  }

  async uploadProfilePhoto(event: Event) {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    const p = this.profile();
    if (!file || !p) return;
    this.photoError.set(null);
    if (!p.public_listing || this.visibilityFor('photo') !== 'public') {
      this.photoError.set('Enable public listing and set Photo visibility to Anyone before uploading. Profile photos are publicly accessible.');
      input.value = '';
      return;
    }

    this.photoBusy.set(true);
    try {
      const compressed = await compressProfileImage(file);
      const form = new FormData();
      form.append('file', compressed, 'profile.jpg');
      // The server checks the *saved* privacy settings, so save public listing + photo visibility first.
      const { data, error } = await this.api.post<{ photo_url: string }>('/api/profile/photo', form);
      if (error || !data) throw new Error(error?.message ?? 'Could not upload this profile photo.');
      this.profile.set({ ...p, photo_url: data.photo_url });
      await this.auth.refreshProfile();
    } catch (error) {
      this.photoError.set(error instanceof Error ? error.message : 'Could not upload this profile photo.');
    } finally {
      this.photoBusy.set(false);
      input.value = '';
    }
  }

  visibilityFor(key: string): Visibility {
    return this.profile()?.visibility?.[key] ?? 'community';
  }

  setVisibility(key: string, level: Visibility) {
    const p = this.profile();
    if (!p) return;
    this.profile.set({ ...p, visibility: { ...p.visibility, [key]: level } });
  }

  async save() {
    const p = this.profile();
    if (!p) return;
    this.saving.set(true);
    this.error.set(null);

    const skills = this.skillsText().split(',').map((s) => s.trim()).filter(Boolean);
    const services = this.servicesText().split(',').map((s) => s.trim()).filter(Boolean);

    // The API only accepts these fields; role, community and phone cannot be changed from here.
    const { error } = await this.api.put('/api/profile', {
      full_name: p.full_name,
      headline: p.headline,
      bio: p.bio,
      skills,
      services,
      location: p.location,
      open_to_work: p.open_to_work,
      public_listing: p.public_listing,
      visibility: p.visibility,
    });

    this.saving.set(false);
    if (error) { this.error.set(error.message); return; }
    this.savedAt.set(new Date());
    await this.auth.refreshProfile();
  }
}
