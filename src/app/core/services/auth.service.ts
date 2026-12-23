import { Injectable, computed, effect, inject, signal, untracked } from '@angular/core';
import { MyChurch, MyProfile, SubscriptionSummary } from '../models/models';
import { ApiError, ApiService } from './api.service';
import { SessionStore, StoredSession } from './session.store';

interface MeResponse {
  user: { id: string; email: string; full_name: string | null; phone: string | null };
  profile: MyProfile | null;
  can_access_unit_admin: boolean;
  subscription: SubscriptionSummary | null;
  community: MyChurch | null;
}

/**
 * Who is signed in, and their community profile. This is for the UI only:
 * the API checks access on every request, so hiding a screen here is a convenience, not a gate.
 */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly api = inject(ApiService);
  private readonly sessions = inject(SessionStore);

  private readonly _profile = signal<MyProfile | null>(null);
  private readonly _canAccessUnitAdmin = signal(false);
  private readonly _subscription = signal<SubscriptionSummary | null>(null);
  private readonly _church = signal<MyChurch | null>(null);
  private readonly _signupDetails = signal<{ full_name: string | null; phone: string | null } | null>(null);
  private loadedForUser: string | null = null;
  private readonly initialization: Promise<void>;

  readonly session = this.sessions.session;
  readonly profile = this._profile.asReadonly();
  readonly canAccessUnitAdmin = this._canAccessUnitAdmin.asReadonly();
  /** The church's plan and payment state. The API enforces it; the UI uses it for banners and limits. */
  readonly subscription = this._subscription.asReadonly();
  readonly hasMessaging = computed(() => this._subscription()?.plan.messaging ?? false);
  /** The signed-in person's church: name, web address, and whether its admin has finished setup. */
  readonly church = this._church.asReadonly();
  readonly isChurchAdmin = computed(() => this._profile()?.role === 'community_admin');
  /** A church admin who signed up but hasn't finished the setup steps yet. */
  readonly needsSetup = computed(() => this.isChurchAdmin() && this._church()?.setup_completed === false);
  /** Name and phone typed at sign-up; used to prefill invite redemption. */
  readonly signupDetails = this._signupDetails.asReadonly();
  readonly isAuthed = computed(() => this.sessions.session() !== null);

  constructor() {
    this.initialization = this.refreshProfile();
    // Another tab signed in, out, or as someone else.
    effect(() => {
      const userId = this.sessions.session()?.user.id ?? null;
      untracked(() => {
        if (userId !== this.loadedForUser) void this.refreshProfile();
      });
    });
  }

  waitForInitialization() {
    return this.initialization;
  }

  async refreshProfile() {
    const session = this.sessions.session();
    this.loadedForUser = session?.user.id ?? null;
    if (!session) {
      this.clearProfile();
      return;
    }
    const { data, error } = await this.api.get<MeResponse>('/api/auth/me');
    if (error) {
      if (error.status === 401) {
        this.sessions.set(null);
        this.clearProfile();
      }
      return;
    }
    this._profile.set(data!.profile);
    this._canAccessUnitAdmin.set(data!.can_access_unit_admin);
    this._subscription.set(data!.subscription);
    this._church.set(data!.community);
    this._signupDetails.set({ full_name: data!.user.full_name, phone: data!.user.phone });
  }

  async signInWithPassword(email: string, password: string): Promise<{ error: ApiError | null }> {
    const { data, error } = await this.api.post<StoredSession>('/api/auth/login', { email, password });
    return this.startSession(data, error);
  }

  async sendPasswordReset(email: string): Promise<{ error: ApiError | null }> {
    const { error } = await this.api.post('/api/auth/forgot-password', { email });
    return { error };
  }

  async confirmEmail(userId: string, token: string): Promise<{ error: ApiError | null }> {
    const { data, error } = await this.api.post<StoredSession>('/api/auth/confirm-email', { user_id: userId, token });
    return this.startSession(data, error);
  }

  async resetPassword(userId: string, token: string, password: string): Promise<{ error: ApiError | null }> {
    const { data, error } = await this.api.post<StoredSession>('/api/auth/reset-password', { user_id: userId, token, password });
    return this.startSession(data, error);
  }

  /** Creates an account. When email confirmation is on, no session is returned until the link is opened. */
  async createAccountWithPassword(email: string, password: string, next: string, details: { full_name: string; phone: string }) {
    const { data, error } = await this.api.post<{ session: StoredSession | null; confirmation_required: boolean }>(
      '/api/auth/register', { email, password, next, ...details });
    if (error) return { confirmationRequired: false, error };
    if (data!.session) await this.startSession(data!.session, null);
    return { confirmationRequired: data!.confirmation_required, error: null };
  }

  async signOut() {
    const refreshToken = this.sessions.session()?.refresh_token;
    this.sessions.set(null);
    this.clearProfile();
    if (refreshToken) await this.api.post('/api/auth/logout', { refresh_token: refreshToken });
  }

  private async startSession(session: StoredSession | null, error: ApiError | null) {
    if (error || !session) return { error: error ?? { message: 'Could not sign in.', status: 0 } };
    this.sessions.set(session);
    await this.refreshProfile();
    return { error: null };
  }

  private clearProfile() {
    this._profile.set(null);
    this._canAccessUnitAdmin.set(false);
    this._subscription.set(null);
    this._church.set(null);
    this._signupDetails.set(null);
  }

  /** Where to land after signing in: the requested page, else setup for a new church's admin, else the directory. */
  homeAfterSignIn(requested?: string | null) {
    if (requested?.startsWith('/') && !requested.startsWith('//')) return requested;
    return this.needsSetup() ? '/setup' : '/directory';
  }
}
