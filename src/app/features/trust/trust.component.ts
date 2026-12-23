import { CommonModule } from '@angular/common';
import { Component, inject, OnDestroy, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ApiService } from '../../core/services/api.service';
import { AuthService } from '../../core/services/auth.service';
import { RealtimeService } from '../../core/services/realtime.service';
import { IconComponent } from '../../shared/icon/icon.component';
import { DashboardShellComponent } from '../../shared/dashboard-shell/dashboard-shell.component';
import {
  Attestation,
  CommunityGroup,
  HomeCellMembership,
  HomeCellMembershipRequest,
  MemberReference,
  ReferenceCandidate,
  Testimonial,
} from '../../core/models/models';

interface TrustOverview {
  attestations: Attestation[];
  testimonials: Testimonial[];
  home_cells: CommunityGroup[];
  memberships: Array<{ unit_id: string; status: HomeCellMembership['status'] }>;
  home_cell_requests: HomeCellMembershipRequest[];
  references: MemberReference[];
  reference_candidates: ReferenceCandidate[];
}

@Component({
  selector: 'app-trust',
  standalone: true,
  imports: [CommonModule, FormsModule, DashboardShellComponent, IconComponent],
  templateUrl: './trust.component.html',
  styleUrl: './trust.component.scss',
})
export class TrustComponent implements OnDestroy {
  private readonly api = inject(ApiService);
  private readonly auth = inject(AuthService);
  private readonly realtime = inject(RealtimeService);
  private readonly unsubscribers: Array<() => void> = [];

  readonly attestations = signal<Attestation[]>([]);
  readonly testimonials = signal<Testimonial[]>([]);
  readonly homeCells = signal<CommunityGroup[]>([]);
  readonly homeCellMemberships = signal<HomeCellMembership[]>([]);
  readonly homeCellRequests = signal<HomeCellMembershipRequest[]>([]);
  readonly memberReferences = signal<MemberReference[]>([]);
  readonly referenceCandidates = signal<ReferenceCandidate[]>([]);
  readonly referenceCandidatesLoading = signal(true);
  readonly referenceCandidatesError = signal<string | null>(null);
  readonly selectedHomeCellId = signal('');
  readonly selectedReferenceMemberId = signal('');
  readonly responseReferenceId = signal<string | null>(null);
  readonly referenceRelationship = signal('');
  readonly referenceYearsKnown = signal<number | null>(null);
  readonly referenceStatement = signal('');
  readonly loading = signal(true);
  readonly sendingReference = signal(false);
  readonly referenceStatus = signal<string | null>(null);
  readonly referenceError = signal<string | null>(null);
  readonly newReferenceNotice = signal(false);
  readonly membershipMessage = signal<string | null>(null);
  readonly membershipError = signal<string | null>(null);

  constructor() {
    void this.load();
    this.unsubscribers.push(
      this.realtime.on('reference_received', () => {
        this.newReferenceNotice.set(true);
        void this.load();
      }),
      this.realtime.on('reconnected', () => void this.load()),
    );
  }

  ngOnDestroy() {
    for (const unsubscribe of this.unsubscribers) unsubscribe();
  }

  async load() {
    this.loading.set(true);
    this.referenceCandidatesLoading.set(true);
    this.referenceCandidatesError.set(null);
    const { data, error } = await this.api.get<TrustOverview>('/api/trust');
    this.loading.set(false);
    this.referenceCandidatesLoading.set(false);
    if (error || !data) {
      this.referenceCandidatesError.set(error?.message ?? 'Could not load your trust details.');
      return;
    }
    this.attestations.set(data.attestations);
    this.testimonials.set(data.testimonials);
    const statusByUnit = new Map(data.memberships.map((membership) => [membership.unit_id, membership.status]));
    this.homeCells.set(data.home_cells);
    this.homeCellMemberships.set(data.home_cells.flatMap((group) => {
      const status = statusByUnit.get(group.id);
      return status ? [{ unit_id: group.id, status, name: group.name }] : [];
    }));
    this.homeCellRequests.set(data.home_cell_requests);
    this.memberReferences.set(data.references);
    this.referenceCandidates.set(data.reference_candidates);
  }

  get incomingReferences() {
    const profileId = this.auth.profile()?.id;
    return this.memberReferences().filter((reference) => reference.recipient_id === profileId);
  }

  get outgoingReferences() {
    const profileId = this.auth.profile()?.id;
    return this.memberReferences().filter((reference) => reference.requester_id === profileId);
  }

  /** Accepted references other members wrote for you. */
  get referencesAboutMe() {
    return this.outgoingReferences.filter((reference) => reference.status === 'accepted');
  }

  get verifiedHomeCells() {
    return this.homeCellMemberships().filter((membership) => membership.status === 'verified').length;
  }

  get approvedTestimonials() {
    return this.testimonials().filter((testimonial) => testimonial.status === 'approved').length;
  }

  initials(name: string | null | undefined) {
    const parts = (name ?? '').trim().split(/\s+/).filter(Boolean);
    return parts.slice(0, 2).map((part) => part[0]).join('').toUpperCase() || '?';
  }

  tone(id: string) {
    let hash = 0;
    for (const char of id ?? '') hash = (hash * 31 + char.charCodeAt(0)) | 0;
    return Math.abs(hash) % 4;
  }

  canRequestHomeCell(id: string) {
    const status = this.homeCellMemberships().find((membership) => membership.unit_id === id)?.status;
    return !status || status === 'rejected';
  }

  async requestHomeCellMembership() {
    const homeCellId = this.selectedHomeCellId();
    if (!this.auth.profile() || !homeCellId || !this.canRequestHomeCell(homeCellId)) return;
    this.membershipError.set(null);
    this.membershipMessage.set(null);
    const { error } = await this.api.post(`/api/trust/home-cells/${homeCellId}/request`);
    if (error) { this.membershipError.set(error.message); return; }
    this.membershipMessage.set('Homecell membership request sent.');
    await this.load();
  }

  async reviewHomeCellRequest(request: HomeCellMembershipRequest, approve: boolean) {
    const { error } = await this.api.post('/api/trust/home-cells/review', {
      profile_id: request.profile_id, unit_id: request.unit_id, approve,
    });
    if (error) { this.membershipError.set(error.message); return; }
    await this.load();
  }

  async requestMemberReference() {
    this.referenceError.set(null);
    this.referenceStatus.set(null);
    if (!this.selectedReferenceMemberId()) {
      this.referenceError.set('Choose a member to request a reference from.');
      return;
    }
    this.sendingReference.set(true);
    const { data, error } = await this.api.post<{ email_sent: boolean }>('/api/trust/references', {
      recipient_id: this.selectedReferenceMemberId(),
    });
    this.sendingReference.set(false);
    if (error) { this.referenceError.set(error.message); return; }
    this.referenceStatus.set(data?.email_sent
      ? 'Request sent. The member was also notified by email.'
      : 'Request sent. The member will see it in Trust when they next sign in.');
    this.selectedReferenceMemberId.set('');
    await this.load();
  }

  beginReferenceResponse(reference: MemberReference) {
    this.responseReferenceId.set(reference.id);
    this.referenceError.set(null);
  }

  async respondToReference(reference: MemberReference, decision: 'accept' | 'decline') {
    this.referenceError.set(null);
    const { error } = await this.api.post(`/api/trust/references/${reference.id}/respond`, {
      decision,
      relationship: this.referenceRelationship().trim(),
      years_known: this.referenceYearsKnown(),
      statement: this.referenceStatement().trim(),
    });
    if (error) { this.referenceError.set(error.message); return; }
    this.referenceStatus.set(decision === 'accept' ? 'Reference shared with the member.' : 'Request declined.');
    this.responseReferenceId.set(null);
    this.referenceRelationship.set('');
    this.referenceYearsKnown.set(null);
    this.referenceStatement.set('');
    await this.load();
  }

  dismissReferenceNotice() {
    this.newReferenceNotice.set(false);
  }

  async approveTestimonial(id: string, approve: boolean) {
    await this.api.patch(`/api/trust/testimonials/${id}`, { approve });
    await this.load();
  }
}
