import { Component, computed, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { AuthService } from '../../core/services/auth.service';
import { ApiService } from '../../core/services/api.service';
import { CommunityGroup, DirectMessageReport } from '../../core/models/models';
import { DashboardShellComponent, DashboardNavItem } from '../../shared/dashboard-shell/dashboard-shell.component';
import { StatCardComponent, StatCardTone } from '../../shared/stat-card/stat-card.component';
import { ActivityFeedComponent, ActivityItem } from '../../shared/activity-feed/activity-feed.component';
import { ModerationQueueItem } from '../../shared/moderation-queue/moderation-queue.component';
import { IconComponent, IconName } from '../../shared/icon/icon.component';
import { EmptyStateComponent } from '../../shared/empty-state/empty-state.component';

type AdminTab = 'invites' | 'groups' | 'reports';

/**
 * Community group setup: Units represent departments; Home Cells are a separate
 * membership checkpoint with designated leaders.
 */
@Component({
  selector: 'app-admin',
  standalone: true,
  imports: [CommonModule, FormsModule, DashboardShellComponent, StatCardComponent, ActivityFeedComponent, EmptyStateComponent, IconComponent, RouterLink],
  templateUrl: './admin.component.html',
  styleUrl: './admin.component.scss',
})
export class AdminComponent {
  readonly auth = inject(AuthService);
  private readonly api = inject(ApiService);
  readonly activeTab = signal<AdminTab>('invites');
  readonly groups = signal<CommunityGroup[]>([]);
  readonly communityName = signal('Community');
  readonly members = signal<{ id: string; full_name: string }[]>([]);
  readonly messageReports = signal<DirectMessageReport[]>([]);
  readonly dashboardStats = signal<Array<{ label: string; value: string; description: string; delta: string; icon: string; tone: StatCardTone }>>([]);
  readonly recentActivity = signal<ActivityItem[]>([]);
  readonly moderationItems = signal<ModerationQueueItem[]>([]);
  readonly navItems: DashboardNavItem[] = [
    { label: 'Overview', route: '/admin', fragment: 'overview' },
    { label: 'Plan', route: '/admin', fragment: 'plan' },
    { label: 'Membership', route: '/admin', fragment: 'membership', badge: 'Live' },
    { label: 'Groups', route: '/admin', fragment: 'groups' },
    { label: 'Moderation', route: '/admin', fragment: 'moderation' },
  ];
  readonly groupName = signal('');
  readonly groupKind = signal<'unit' | 'home_cell'>('unit');
  readonly leaderGroupId = signal('');
  readonly leaderProfileId = signal('');
  readonly unitLeaderGroupId = signal('');
  readonly unitLeaderProfileId = signal('');
  readonly inviteGroupId = signal('');
  readonly inviteUrl = signal('');
  readonly inviteExpiresAt = signal('');
  readonly creatingInvite = signal(false);
  readonly error = signal<string | null>(null);
  readonly saved = signal<string | null>(null);

  /** The church's plan and usage; refreshed after changes that use up the plan's limits. */
  readonly subscription = this.auth.subscription;
  readonly stateLabels: Record<string, string> = {
    trial: 'Free trial', active: 'Active', grace: 'Payment needed', read_only: 'Read-only', archived: 'Archived',
  };
  readonly usageRows = computed(() => {
    const sub = this.subscription();
    if (!sub) return [];
    return [
      { label: 'Units', used: sub.usage.units, limit: sub.plan.max_units },
      { label: 'Home Cells', used: sub.usage.home_cells, limit: sub.plan.max_home_cells },
      { label: 'Members', used: sub.usage.members, limit: sub.plan.max_members },
      { label: 'SMS this month', used: sub.usage.sms_this_month, limit: sub.plan.sms_per_month },
    ];
  });
  /** Set when the chosen group type is full, so the form can explain before the API refuses. */
  readonly groupLimitMessage = computed(() => {
    const sub = this.subscription();
    if (!sub) return null;
    if (!sub.can_write) return 'Netrufy is read-only until the plan is renewed.';
    const homeCell = this.groupKind() === 'home_cell';
    const limit = homeCell ? sub.plan.max_home_cells : sub.plan.max_units;
    const used = homeCell ? sub.usage.home_cells : sub.usage.units;
    if (limit === null || used < limit) return null;
    return `Your ${sub.plan.name} plan allows ${limit} ${homeCell ? 'Home Cells' : 'Units'}, and all ${limit} are in use. Upgrade the plan to add more.`;
  });

  readonly unitGroups = computed(() => this.groups().filter((group) => group.kind === 'unit'));
  readonly homeCellGroups = computed(() => this.groups().filter((group) => group.kind === 'home_cell'));

  reportCount(status: DirectMessageReport['status']) {
    return this.messageReports().filter((report) => report.status === status).length;
  }

  usageIcon(label: string): IconName {
    if (label === 'Units') return 'layers';
    if (label === 'Home Cells') return 'home';
    if (label === 'Members') return 'users';
    return 'message';
  }

  usagePercent(used: number, limit: number | null) {
    return limit ? Math.min(100, Math.round((used / limit) * 100)) : 0;
  }

  constructor() {
    this.load();
    void this.loadMessageReports();
  }

  getUserInitials(name: string | null | undefined): string {
    const safeName = (name ?? 'Admin').trim();
    if (!safeName) return 'A';
    return safeName.split(/\s+/).slice(0, 2).map((part) => part[0] ?? '').join('').toUpperCase();
  }

  async load() {
    const { data, error } = await this.api.get<{
      community_name: string | null;
      groups: CommunityGroup[];
      members: { id: string; full_name: string }[];
      new_members: { id: string; full_name: string; created_at: string }[];
      applications: { id: string; full_name: string; status: string; created_at: string; reviewed_at: string | null }[];
      invites: { id: string; invitee_name: string | null; created_at: string }[];
    }>('/api/admin/overview');
    if (error || !data) { this.error.set(error?.message ?? 'Could not load the admin overview.'); return; }
    const { new_members: newMembers, applications, invites } = data;
    const resolvedGroups = data.groups;
    const resolvedMembers = data.members;
    this.groups.set(resolvedGroups);
    this.members.set(resolvedMembers);
    this.communityName.set(data.community_name ?? 'Community');

    this.dashboardStats.set([
      { label: 'Members', value: String(resolvedMembers.length), description: 'Active members', delta: '', icon: 'M', tone: 'green' },
      { label: 'Units', value: String(resolvedGroups.filter((group) => group.kind === 'unit').length), description: 'Registered Units', delta: '', icon: 'U', tone: 'blue' },
      { label: 'Home cells', value: String(resolvedGroups.filter((group) => group.kind === 'home_cell').length), description: 'Registered Home Cells', delta: '', icon: 'H', tone: 'amber' },
      { label: 'Open reports', value: String(this.messageReports().filter((report) => report.status === 'open').length), description: 'Awaiting review', delta: '', icon: 'R', tone: 'slate' },
    ]);

    const activity: ActivityItem[] = [
      ...(newMembers ?? []).map((member) => ({
        id: `member-${member.id}`,
        title: 'Member joined',
        detail: `${member.full_name} joined the organization.`,
        at: member.created_at,
        tone: 'green' as const,
      })),
      ...(applications ?? []).map((application) => ({
        id: `application-${application.id}`,
        title: application.status === 'pending' ? 'Application received' : `Application ${application.status}`,
        detail: `${application.full_name} ${application.status === 'pending' ? 'submitted an application.' : `had an application ${application.status}.`}`,
        at: application.status === 'pending' ? application.created_at : application.reviewed_at ?? application.created_at,
        tone: 'amber' as const,
      })),
      ...(invites ?? []).map((invite) => ({
        id: `invite-${invite.id}`,
        title: 'Invitation issued',
        detail: invite.invitee_name ? `An invitation was sent to ${invite.invitee_name}.` : 'A member invitation was created.',
        at: invite.created_at,
        tone: 'blue' as const,
      })),
    ];
    this.recentActivity.set(activity.sort((first, second) => Date.parse(second.at) - Date.parse(first.at)).slice(0, 5));
  }

  async loadMessageReports() {
    const { data, error } = await this.api.get<DirectMessageReport[]>('/api/admin/message-reports');
    if (error) { this.error.set(error.message); return; }
    const reports = data ?? [];
    this.messageReports.set(reports);
    this.dashboardStats.update((stats) => stats.map((stat) => {
      if (stat.label === 'Open reports') return { ...stat, value: String(reports.filter((report) => report.status === 'open').length) };
      return stat;
    }));
    this.moderationItems.set(reports.slice(0, 4).map((report) => ({
      id: report.id,
      title: report.reason,
      detail: `${report.reporter_name} reported ${report.reported_member_name}`,
      status: report.status,
      severity: report.status === 'open' ? 'high' : report.status === 'reviewed' ? 'medium' : 'low',
      updatedAt: new Date(report.created_at).toLocaleDateString(),
    })));
  }

  async updateMessageReport(report: DirectMessageReport, status: DirectMessageReport['status']) {
    this.error.set(null);
    const { error } = await this.api.patch(`/api/admin/message-reports/${report.id}`, { status });
    if (error) { this.error.set(error.message); return; }
    await this.loadMessageReports();
  }

  async createGroup() {
    const name = this.groupName().trim();
    if (!name) return;
    this.error.set(null);
    this.saved.set(null);
    const { error } = await this.api.post('/api/admin/groups', { name, kind: this.groupKind() });
    if (error) { this.error.set(error.message); return; }
    this.groupName.set('');
    this.saved.set('Group created.');
    await Promise.all([this.load(), this.auth.refreshProfile()]);
  }

  async assignHomeCellLeader() {
    if (await this.assignLeader(this.leaderProfileId(), this.leaderGroupId())) this.saved.set('Home Cell leader assigned.');
  }

  async assignUnitLeader() {
    if (await this.assignLeader(this.unitLeaderProfileId(), this.unitLeaderGroupId())) this.saved.set('Unit leader assigned.');
  }

  private async assignLeader(profileId: string, unitId: string) {
    if (!profileId || !unitId) return false;
    this.error.set(null);
    this.saved.set(null);
    const { error } = await this.api.post('/api/admin/leaders', { profile_id: profileId, unit_id: unitId });
    if (error) { this.error.set(error.message); return false; }
    await this.load();
    return true;
  }

  async createInvite() {
    this.error.set(null);
    this.saved.set(null);
    this.creatingInvite.set(true);
    const { data, error } = await this.api.post<{ invite_url: string; expires_at: string }>('/api/admin/invites', {
      unit_id: this.inviteGroupId() || null,
      expires_in_days: 7,
    });
    this.creatingInvite.set(false);
    if (error || !data) { this.error.set(error?.message ?? 'Could not create an invitation.'); return; }
    this.inviteUrl.set(data.invite_url);
    this.inviteExpiresAt.set(data.expires_at);
  }

  async copyInvite() {
    try {
      await navigator.clipboard.writeText(this.inviteUrl());
      this.saved.set('Invitation link copied.');
    } catch {
      this.error.set('Could not copy automatically. Select and copy the invitation link.');
    }
  }
}
