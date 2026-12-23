import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { ApiService } from '../../../core/services/api.service';
import { AuthService } from '../../../core/services/auth.service';

interface InviteDetails {
  valid: boolean;
  community_name?: string | null;
  group_name?: string | null;
  unit_role?: 'member' | 'leader';
  member_count?: number | null;
  new_member_count?: number | null;
  recent_joins?: Array<{ at: string }>;
  invitee_email?: string | null;
  invitee_name?: string | null;
  invitee_phone?: string | null;
}

/**
 * Invitees create an email/password account, then bind their community profile
 * to the invite through the API's redemption endpoint.
 */
@Component({
  selector: 'app-redeem-invite',
  standalone: true,
  imports: [FormsModule, RouterLink],
  templateUrl: './redeem-invite.component.html',
})
export class RedeemInviteComponent {
  private readonly route = inject(ActivatedRoute);
  private readonly api = inject(ApiService);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);

  readonly token = this.route.snapshot.paramMap.get('token') ?? '';
  readonly fullName = signal('');
  readonly phone = signal('');
  readonly email = signal('');
  readonly password = signal('');
  readonly confirmPassword = signal('');
  readonly awaitingConfirmation = signal(false);
  readonly inviteValid = signal<boolean | null>(null);
  readonly communityName = signal<string | null>(null);
  readonly groupName = signal<string | null>(null);
  /** A unit-head invite: accepting it makes this person the leader of the unit. */
  readonly asHead = signal(false);
  readonly memberCount = signal<number | null>(null);
  readonly newMemberCount = signal<number | null>(null);
  readonly recentJoins = signal<Array<{ at: string }>>([]);
  readonly approvedEmail = signal<string | null>(null);
  readonly error = signal<string | null>(null);
  readonly busy = signal(false);

  constructor() {
    void this.prefillFromAccount();
    void this.validateInvite();
  }

  private async prefillFromAccount() {
    await this.auth.waitForInitialization();
    const details = this.auth.signupDetails();
    if (details?.full_name && !this.fullName()) this.fullName.set(details.full_name);
    if (details?.phone && !this.phone()) this.phone.set(details.phone);
  }

  async validateInvite() {
    const { data, error } = await this.api.post<InviteDetails>('/api/invites/validate', { token: this.token });
    if (error || !data?.valid) {
      this.inviteValid.set(false);
      return;
    }
    this.communityName.set(data.community_name ?? null);
    this.groupName.set(data.group_name ?? null);
    this.asHead.set(data.unit_role === 'leader');
    this.memberCount.set(data.member_count ?? null);
    this.newMemberCount.set(data.new_member_count ?? null);
    this.recentJoins.set(data.recent_joins ?? []);
    this.approvedEmail.set(data.invitee_email ?? null);
    if (data.invitee_email) this.email.set(data.invitee_email);
    if (data.invitee_name) this.fullName.set(data.invitee_name);
    if (data.invitee_phone) this.phone.set(data.invitee_phone);
    this.inviteValid.set(true);
  }

  get isAuthed() {
    return this.auth.isAuthed();
  }

  activityTime(value: string): string {
    const minutes = Math.max(0, Math.floor((Date.now() - Date.parse(value)) / 60_000));
    if (minutes < 1) return 'just now';
    if (minutes < 60) return `${minutes}m ago`;
    const hours = Math.floor(minutes / 60);
    if (hours < 24) return `${hours}h ago`;
    return `${Math.floor(hours / 24)}d ago`;
  }

  async createAccount() {
    this.error.set(null);
    if (this.fullName().trim().length < 2) { this.error.set('Enter your full name.'); return; }
    if (this.phone().replace(/\D/g, '').length < 10) { this.error.set('Enter a valid phone number.'); return; }
    if (this.password().length < 8) { this.error.set('Choose a password with at least 8 characters.'); return; }
    if (this.password() !== this.confirmPassword()) { this.error.set('The passwords do not match.'); return; }
    if (this.approvedEmail() && this.email().trim().toLowerCase() !== this.approvedEmail()!.toLowerCase()) {
      this.error.set('Use the email address approved by your Unit administrator.');
      return;
    }
    this.busy.set(true);
    const { confirmationRequired, error } = await this.auth.createAccountWithPassword(
      this.email().trim(), this.password(), `/invite/${this.token}`,
      { full_name: this.fullName().trim(), phone: this.phone().trim() });
    this.busy.set(false);
    if (error) { this.error.set(error.message); return; }
    if (confirmationRequired) this.awaitingConfirmation.set(true);
  }

  async redeem() {
    this.error.set(null);
    if (!this.fullName().trim()) { this.error.set('Please enter your full name.'); return; }
    if (this.phone().replace(/\D/g, '').length < 10) { this.error.set('Please enter a valid phone number.'); return; }
    this.busy.set(true);
    const { error } = await this.api.post('/api/invites/redeem', {
      token: this.token,
      full_name: this.fullName().trim(),
      phone: this.phone().trim(),
    });
    this.busy.set(false);
    if (error) { this.error.set(error.message); return; }
    await this.auth.refreshProfile();
    this.router.navigate(['/profile']);
  }
}
