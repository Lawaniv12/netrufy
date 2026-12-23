import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { IconComponent } from '../../shared/icon/icon.component';
import { SiteFooterComponent } from '../../shared/site-footer/site-footer.component';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { ApiService } from '../../core/services/api.service';
import { AuthService } from '../../core/services/auth.service';
import { ProfileLink, PublicChurch, PublicDirectoryProfile } from '../../core/models/models';

type ExploreView = 'people' | 'services' | 'skills';

/**
 * The directory. The API decides what each viewer may see: fellow members of the viewer's church get the fields
 * those members share with the church; everyone else gets a limited card (first name + last initial, photo,
 * occupation, church) with no way to make contact. No client-side filtering of sensitive fields happens here.
 */
@Component({
  selector: 'app-directory',
  standalone: true,
  imports: [FormsModule, RouterLink, IconComponent, SiteFooterComponent],
  styleUrl: './directory.component.scss',
  templateUrl: './directory.component.html',
})
export class DirectoryComponent {
  private readonly api = inject(ApiService);
  private readonly auth = inject(AuthService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  readonly demoMode = false;
  /** Set on a church's own page (/c/:slug): the directory then shows only that church. */
  readonly churchSlug = this.route.snapshot.paramMap.get('slug');
  readonly church = signal<PublicChurch | null>(null);

  readonly people = signal<PublicDirectoryProfile[]>([]);
  readonly loading = signal(true);
  readonly error = signal<string | null>(null);
  readonly search = signal('');
  readonly activeView = signal<ExploreView>('people');
  readonly selectedService = signal('');
  readonly selectedProfile = signal<PublicDirectoryProfile | null>(null);
  readonly selectedLinks = signal<ProfileLink[]>([]);
  readonly detailsLoading = signal(false);
  readonly contactPhone = signal<string | null>(null);
  readonly contactMessage = signal<string | null>(null);
  readonly messageRequestBusy = signal(false);
  readonly messageRequestMessage = signal<string | null>(null);

  constructor() {
    this.search.set(this.route.snapshot.queryParamMap.get('q') ?? '');
    this.load();
  }

  async load() {
    this.loading.set(true);
    this.error.set(null);
    if (this.churchSlug && !this.church()) {
      const { data: church, error: churchError } = await this.api.get<PublicChurch>(`/api/churches/${encodeURIComponent(this.churchSlug)}`);
      if (churchError) {
        this.loading.set(false);
        this.error.set(churchError.status === 404 ? "We couldn't find that church. Check the link and try again." : churchError.message);
        return;
      }
      this.church.set(church);
    }
    const { data, error } = await this.api.get<PublicDirectoryProfile[]>('/api/directory', { church: this.churchSlug });
    this.loading.set(false);
    if (error) { this.error.set(error.message); return; }
    this.people.set(data ?? []);
  }

  get filtered() {
    const q = this.search().trim().toLowerCase();
    return this.people().filter((p) => {
      if (this.activeView() === 'services' && !p.services?.length) return false;
      if (this.activeView() === 'skills' && !p.skills?.length) return false;
      if (this.selectedService() && !(p.services ?? []).includes(this.selectedService())) return false;
      const haystack = [p.full_name, p.headline, p.bio, p.location, ...(p.services ?? []), ...(p.skills ?? [])]
        .filter(Boolean).join(' ').toLowerCase();
      return !q || haystack.includes(q);
    });
  }

  get serviceOffers() {
    const counts = new Map<string, number>();
    for (const person of this.people()) {
      for (const raw of person.services ?? []) {
        const service = this.tidy(raw);
        if (!service || /^etc\.?$/i.test(service)) continue;
        counts.set(service, (counts.get(service) ?? 0) + 1);
      }
    }
    return [...counts.entries()]
      .map(([name, count]) => ({ name, count }))
      .sort((a, b) => b.count - a.count || a.name.localeCompare(b.name))
      .slice(0, 8);
  }

  get sectionTitle() {
    if (this.activeView() === 'services') return 'Services people are offering';
    if (this.activeView() === 'skills') return 'People by skill';
    return 'People';
  }

  explore(view: ExploreView) {
    this.activeView.set(view);
    this.selectedService.set('');
  }

  exploreService(service: string) {
    this.activeView.set('services');
    this.selectedService.set(service);
    this.search.set('');
  }

  async openProfile(profile: PublicDirectoryProfile) {
    this.selectedProfile.set(profile);
    this.selectedLinks.set([]);
    this.contactPhone.set(null);
    this.contactMessage.set(null);
    this.messageRequestMessage.set(null);
    if (profile.limited) return; // links and contact are only for fellow members of the same church
    this.detailsLoading.set(true);
    const { data, error } = await this.api.get<ProfileLink[]>(`/api/directory/${profile.id}/links`);
    this.detailsLoading.set(false);
    if (error) {
      this.contactMessage.set('Some profile details could not be loaded.');
      return;
    }
    this.selectedLinks.set((data ?? []) as ProfileLink[]);
  }

  closeProfile() {
    this.selectedProfile.set(null);
    this.selectedLinks.set([]);
    this.contactMessage.set(null);
  }

  async revealProfileContact(profileId: string) {
    if (!this.isAuthed) return;
    this.contactMessage.set(null);
    const { data, error } = await this.api.post<{ phone: string | null }>(`/api/directory/${profileId}/contact`);
    if (error || !data?.phone) {
      this.contactMessage.set('This member has not shared their phone number.');
      return;
    }
    this.contactPhone.set(data.phone);
  }

  async requestMessage(profileId: string) {
    this.messageRequestMessage.set(null);
    this.messageRequestBusy.set(true);
    const { data, error } = await this.api.post<{ id: string }>('/api/messages/conversations', { target_profile: profileId });
    this.messageRequestBusy.set(false);
    if (error || !data) {
      this.messageRequestMessage.set(error?.message ?? 'Could not send the chat request.');
      return;
    }
    await this.router.navigate(['/messages'], { queryParams: { conversation: data.id } });
  }

  get isAuthed() {
    return this.auth.isAuthed();
  }
  /** Only fellow members of the same church may reveal contact details. */
  canContact(profile: PublicDirectoryProfile) {
    return this.isAuthed && !profile.limited && this.auth.profile()?.community_id === profile.community_id;
  }
  canStartChat(profile: PublicDirectoryProfile) {
    return this.canContact(profile) && this.auth.hasMessaging()
      && this.auth.profile()?.role === 'member' && this.auth.profile()?.id !== profile.id;
  }
  profileLinkLabel(kind: ProfileLink['kind']) {
    return ({ portfolio: 'Portfolio', linkedin: 'LinkedIn', github: 'GitHub', website: 'Website', other: 'Other link' })[kind];
  }

  waLink(phone: string, name: string) {
    const message = encodeURIComponent(`Hi ${name}, I found your profile on Netrufy and would like to connect.`);
    return `https://wa.me/${phone}?text=${message}`;
  }

  avatarTone(name: string) {
    const tones = [
      'bg-[#edf2fb] text-[#284b8c]',
      'bg-emerald-100 text-emerald-900',
      'bg-amber-100 text-amber-900',
      'bg-rose-100 text-rose-900',
      'bg-cyan-100 text-cyan-900',
    ];
    const index = name.split('').reduce((sum, char) => sum + char.charCodeAt(0), 0) % tones.length;
    return tones[index];
  }

  initials(name: string) {
    return name.split(/\s+/).filter(Boolean).slice(0, 2).map((part) => part[0]).join('').toUpperCase();
  }

  /** A stable tone (0-5) per person, so each card keeps the same colour between visits. */
  tone(id: string) {
    let hash = 0;
    for (const char of id) hash = (hash * 31 + char.charCodeAt(0)) >>> 0;
    return hash % 6;
  }

  /** Display-only tidy-up of member-typed tags: "rental of musical gadgets" -> "Rental of musical gadgets". */
  offerList(services: string[]) {
    return services.map((service) => this.tidy(service)).filter((service) => service && !/^etc\.?$/i.test(service));
  }

  tidy(text: string) {
    const trimmed = text.trim().replace(/\s+/g, ' ');
    return trimmed.charAt(0).toUpperCase() + trimmed.slice(1);
  }

  /** Skills as one quiet line: "Writer · Pianist · Singer". */
  skillLine(skills: string[]) {
    return skills.map((skill) => this.tidy(skill)).filter((skill) => skill && skill.toLowerCase() !== 'etc.').join(' · ');
  }

}
