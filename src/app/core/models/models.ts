export type Visibility = 'private' | 'community' | 'viewers' | 'public';

export interface DirectoryProfile {
  id: string;
  community_id: string;
  community_name?: string;
  full_name: string;
  photo_url?: string | null;
  headline: string | null;
  bio: string | null;
  skills: string[] | null;
  services: string[] | null;
  home_cells: string[] | null;
  location: string | null;
  open_to_work: boolean;
  units: string[] | null;
  verified_guarantors: number | null;
  testimonial_count: number | null;
}

export interface PublicDirectoryProfile {
  id: string;
  community_id: string;
  community_name: string;
  full_name: string;
  photo_url: string | null;
  headline: string | null;
  bio: string | null;
  skills: string[] | null;
  services: string[] | null;
  location: string | null;
  units: string[] | null;
  home_cells: string[] | null;
  community_references: Array<{
    member_name: string;
    relationship: string;
    years_known: number;
    statement: string;
    responded_at: string;
  }> | null;
  /** True for people outside the viewer's church: only first name + last initial, photo, occupation and church. */
  limited: boolean;
}

export interface CommunityGroup {
  id: string;
  name: string;
  kind: 'unit' | 'home_cell';
}

export interface ProfileLink {
  id: string;
  kind: 'portfolio' | 'linkedin' | 'github' | 'website' | 'other';
  url: string;
}

export interface HomeCellMembership {
  unit_id: string;
  status: 'pending' | 'verified' | 'rejected';
  name: string;
}

export interface HomeCellMembershipRequest {
  profile_id: string;
  unit_id: string;
  home_cell_name: string;
  full_name: string;
  status: 'pending';
}

export interface ReferenceCandidate {
  id: string;
  full_name: string;
  shared_groups: string[];
}

export interface MemberReference {
  id: string;
  requester_id: string;
  recipient_id: string;
  requester_name: string;
  recipient_name: string;
  status: 'pending' | 'accepted' | 'declined' | 'cancelled';
  relationship: string | null;
  years_known: number | null;
  statement: string | null;
  created_at: string;
  responded_at: string | null;
}

export interface DirectConversation {
  id: string;
  community_id: string;
  requester_id: string;
  recipient_id: string;
  status: 'pending' | 'accepted' | 'declined';
  counterpart_id: string;
  counterpart_name: string;
  counterpart_photo_url: string | null;
  last_message: string | null;
  last_message_at: string | null;
  unread_count: number;
  blocked_by_me: boolean;
  blocked_by_them: boolean;
}

export interface DirectMessage {
  id: string;
  conversation_id: string;
  sender_id: string;
  body: string;
  created_at: string;
}

export interface DirectMessageReport {
  id: string;
  conversation_id: string;
  reporter_id: string;
  reporter_name: string;
  reported_member_name: string;
  message_body: string | null;
  reason: 'spam' | 'harassment' | 'unsafe' | 'other';
  details: string | null;
  status: 'open' | 'reviewed' | 'actioned' | 'dismissed';
  created_at: string;
}

export interface MyProfile {
  id: string;
  community_id: string;
  role: 'platform_admin' | 'community_admin' | 'member' | 'viewer';
  public_listing: boolean;
  photo_url: string | null;
  full_name: string;
  phone: string;
  headline: string | null;
  bio: string | null;
  skills: string[];
  services: string[];
  location: string | null;
  open_to_work: boolean;
  visibility: Record<string, Visibility>;
}

export interface Attestation {
  id: string;
  profile_id: string;
  community_id: string;
  guarantor_name: string;
  relationship: string | null;
  years_known: number | null;
  statement: string | null;
  status: 'pending' | 'verified' | 'revoked' | 'expired';
  verified_at: string | null;
  created_at: string;
}

export interface Testimonial {
  id: string;
  profile_id: string;
  author_id: string;
  body: string | null;
  image_path: string | null;
  status: 'pending' | 'approved' | 'rejected';
  created_at: string;
}
/** A plan from the catalog (api/Netrufy.Api/Services/Billing.cs). Null limits mean unlimited. */
export interface Plan {
  code: 'starter' | 'growth' | 'church' | 'multi_branch';
  name: string;
  max_units: number | null;
  max_home_cells: number | null;
  max_members: number | null;
  messaging: boolean;
  references: boolean;
  sms_per_month: number | null;
  monthly_price_naira: number | null;
  annual_price_naira: number | null;
}

export type AccessState = 'trial' | 'active' | 'grace' | 'read_only' | 'archived';

/** The signed-in member's church: its plan, where it stands with payment, and what it uses. */
export interface SubscriptionSummary {
  plan: Plan;
  status: 'trialing' | 'active' | 'cancelled' | 'comped' | null;
  state: AccessState;
  can_write: boolean;
  access_ends_at: string | null;
  grace_ends_at: string | null;
  archives_at: string | null;
  days_left: number | null;
  usage: { units: number; home_cells: number; members: number; sms_this_month: number };
}

/** The signed-in person's church, from /api/auth/me. */
export interface MyChurch {
  id: string;
  name: string;
  slug: string;
  setup_completed: boolean;
}

/** A church's public page, from /api/churches/{slug}. */
export interface PublicChurch {
  id: string;
  name: string;
  slug: string;
  accepting_applications: boolean;
  units: { id: string; name: string }[];
}

/** The /api/plans catalog. */
export interface PlanCatalog {
  plans: Plan[];
  trial_plan: Plan['code'];
  trial_days: number;
  grace_days: number;
}

/** What a church admin works through on /setup. */
export interface ChurchSetup {
  church: { id: string; name: string; slug: string; setup_completed_at: string | null };
  public_url: string;
  apply_url: string;
  subscription: SubscriptionSummary;
  units: SetupUnit[];
}

export interface SetupUnit {
  id: string;
  name: string;
  kind: 'unit' | 'home_cell';
  member_count: number;
  leaders: { profile_id: string; full_name: string }[];
  pending_heads: { invite_id: string; full_name: string; email: string; expires_at: string }[];
}
