using Microsoft.EntityFrameworkCore;
using Netrufy.Api.Data;

namespace Netrufy.Api.Services;

/// <summary>
/// C# versions of the Postgres helper functions the RLS policies relied on
/// (my_community_id, is_admin, can_manage_unit, can_see, shares_verified_group, direct_pair_is_blocked).
/// Every endpoint must check access through these, because the database no longer does.
/// </summary>
public class AccessRules(AppDbContext db)
{
    public Task<Profile?> ProfileAsync(Guid userId) =>
        userId == Guid.Empty ? Task.FromResult<Profile?>(null) : db.Profiles.SingleOrDefaultAsync(p => p.Id == userId);

    /// <summary>Unit ids the member may manage: every group for admins, otherwise the ones they lead.</summary>
    public async Task<List<Guid>> ManagedUnitIdsAsync(Profile me)
    {
        if (Roles.IsAdmin(me.Role))
            return await db.Units.Where(u => u.CommunityId == me.CommunityId).Select(u => u.Id).ToListAsync();
        return await db.Memberships
            .Where(m => m.ProfileId == me.Id && m.CommunityId == me.CommunityId
                && m.UnitRole == UnitRoles.Leader && m.Status == MembershipStatuses.Verified)
            .Select(m => m.UnitId).ToListAsync();
    }

    public async Task<bool> CanManageUnitAsync(Profile me, Guid unitId)
    {
        var unit = await db.Units.Where(u => u.Id == unitId).Select(u => new { u.CommunityId }).SingleOrDefaultAsync();
        if (unit is null || unit.CommunityId != me.CommunityId) return false;
        if (Roles.IsAdmin(me.Role)) return true;
        return await db.Memberships.AnyAsync(m => m.UnitId == unitId && m.ProfileId == me.Id
            && m.UnitRole == UnitRoles.Leader && m.Status == MembershipStatuses.Verified);
    }

    public async Task<bool> CanAccessUnitAdminAsync(Profile me) =>
        Roles.IsAdmin(me.Role) || await db.Memberships.AnyAsync(m => m.ProfileId == me.Id
            && m.UnitRole == UnitRoles.Leader && m.Status == MembershipStatuses.Verified);

    public Task<bool> SharesVerifiedGroupAsync(Guid first, Guid second) =>
        db.Memberships.AnyAsync(mine => mine.ProfileId == first && mine.Status == MembershipStatuses.Verified
            && db.Memberships.Any(theirs => theirs.ProfileId == second && theirs.Status == MembershipStatuses.Verified
                && theirs.UnitId == mine.UnitId && theirs.CommunityId == mine.CommunityId));

    public Task<bool> PairIsBlockedAsync(Guid first, Guid second, Guid communityId) =>
        db.DirectMessageBlocks.AnyAsync(b => b.CommunityId == communityId
            && ((b.BlockerId == first && b.BlockedId == second) || (b.BlockerId == second && b.BlockedId == first)));

    /// <summary>Whether <paramref name="viewer"/> may see a field set to <paramref name="level"/> on <paramref name="ownerId"/>'s profile.</summary>
    public static bool CanSee(string? level, Guid ownerId, Profile? viewer)
    {
        if (viewer is not null && viewer.Id == ownerId) return true;
        var effective = string.IsNullOrEmpty(level) ? VisibilityLevels.Community : level;
        return effective switch
        {
            VisibilityLevels.Public => true,
            VisibilityLevels.Viewers => viewer is not null,
            VisibilityLevels.Community => viewer?.Role is Roles.Member or Roles.CommunityAdmin or Roles.PlatformAdmin,
            _ => false,
        };
    }

    /// <summary>Same community, the profile is listed for the viewer, and the field itself is visible to them.</summary>
    public static bool CanSeeField(Profile target, string field, Profile viewer) =>
        target.CommunityId == viewer.CommunityId
        && CanSee(target.VisibilityOf("listed"), target.Id, viewer)
        && CanSee(target.VisibilityOf(field), target.Id, viewer);

    /// <summary>Platform admins review every report; community admins review their own community's.</summary>
    public async Task<bool> CanReviewReportsForAsync(Profile me, Guid conversationId)
    {
        if (me.Role == Roles.PlatformAdmin) return true;
        if (me.Role != Roles.CommunityAdmin) return false;
        return await db.DirectConversations.AnyAsync(c => c.Id == conversationId && c.CommunityId == me.CommunityId);
    }
}
