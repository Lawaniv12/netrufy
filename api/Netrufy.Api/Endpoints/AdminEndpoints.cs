using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Netrufy.Api.Auth;
using Netrufy.Api.Data;
using Netrufy.Api.Services;

namespace Netrufy.Api.Endpoints;

/// <summary>Community administration. Every route requires a community or platform admin of the caller's community.</summary>
public static class AdminEndpoints
{
    public record GroupRequest(string? Name, string? Kind);
    public record LeaderRequest(Guid ProfileId, Guid UnitId);
    public record InviteRequest(Guid? UnitId, int? ExpiresInDays);
    public record ReportStatusRequest(string? Status);

    public static void MapAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/admin").RequireAuthorization();

        group.MapGet("/overview", async (ClaimsPrincipal user, AppDbContext db, AccessRules access) =>
        {
            if (await AdminAsync(user, access) is not { } me) return Forbidden();
            var communityId = me.CommunityId;
            var members = db.Profiles.Where(p => p.CommunityId == communityId && p.Role == Roles.Member);
            return Results.Ok(new
            {
                community_name = await db.Communities.Where(c => c.Id == communityId).Select(c => c.Name).SingleOrDefaultAsync(),
                groups = await db.Units.Where(u => u.CommunityId == communityId).OrderBy(u => u.Name)
                    .Select(u => new { u.Id, u.Name, u.Kind }).ToListAsync(),
                members = await members.OrderBy(p => p.FullName).Select(p => new { p.Id, p.FullName }).ToListAsync(),
                new_members = await members.OrderByDescending(p => p.CreatedAt).Take(10)
                    .Select(p => new { p.Id, p.FullName, p.CreatedAt }).ToListAsync(),
                applications = await db.MembershipApplications.Where(a => a.CommunityId == communityId)
                    .OrderByDescending(a => a.CreatedAt).Take(10)
                    .Select(a => new { a.Id, a.FullName, a.Status, a.CreatedAt, a.ReviewedAt }).ToListAsync(),
                invites = await db.Invites.Where(i => i.CommunityId == communityId)
                    .OrderByDescending(i => i.CreatedAt).Take(10)
                    .Select(i => new { i.Id, i.InviteeName, i.CreatedAt }).ToListAsync(),
            });
        });

        group.MapPost("/groups", async (GroupRequest body, ClaimsPrincipal user, AppDbContext db, AccessRules access, Billing billing) =>
        {
            if (await AdminAsync(user, access) is not { } me) return Forbidden();
            var name = Tokens.Clip(body.Name, 120);
            if (name.Length == 0) return Api.Error("Enter a group name.");
            if (body.Kind is not (UnitKinds.Unit or UnitKinds.HomeCell)) return Api.Error("Choose Unit or Home Cell.");
            if (await billing.CheckGroupLimitAsync(me.CommunityId, body.Kind) is { } denied) return denied;
            db.Units.Add(new Unit { CommunityId = me.CommunityId, Name = name, Kind = body.Kind });
            try
            {
                await db.SaveChangesAsync();
            }
            catch (DbUpdateException error) when (Api.IsUniqueViolation(error))
            {
                return Api.Error("A group with this name already exists.", StatusCodes.Status409Conflict);
            }
            return Api.Ok();
        });

        // Removes a group added by mistake. Only allowed while nobody belongs to it or has applied to it.
        group.MapDelete("/groups/{id:guid}", async (Guid id, ClaimsPrincipal user, AppDbContext db, AccessRules access, Billing billing) =>
        {
            if (await AdminAsync(user, access) is not { } me) return Forbidden();
            if (await billing.RequireWritableAsync(me.CommunityId) is { } denied) return denied;
            var unit = await db.Units.SingleOrDefaultAsync(u => u.Id == id && u.CommunityId == me.CommunityId);
            if (unit is null) return Api.Error("Group not found.", StatusCodes.Status404NotFound);
            const string inUse = "This group already has members or applications, so it can't be deleted.";
            if (await db.Memberships.AnyAsync(m => m.UnitId == id) || await db.MembershipApplications.AnyAsync(a => a.UnitId == id)
                || await db.Invites.AnyAsync(i => i.UnitId == id && i.UsedAt != null))
                return Api.Error(inUse, StatusCodes.Status409Conflict);

            return await db.InTransactionAsync<IResult>(async () =>
            {
                // Unused invitations to the group go with it.
                await db.Invites.Where(i => i.UnitId == id && i.UsedAt == null).ExecuteDeleteAsync();
                db.Units.Remove(await db.Units.SingleAsync(u => u.Id == id));
                db.Audit(me.CommunityId, me.Id.ToString(), "group.deleted", "units", id);
                try
                {
                    await db.SaveChangesAsync();
                }
                catch (DbUpdateException)
                {
                    return (Api.Error(inUse, StatusCodes.Status409Conflict), false); // something else still points at it
                }
                return (Api.Ok(), true);
            });
        });

        // Makes a member a verified leader of a Unit or Home Cell (only admins may assign leaders).
        group.MapPost("/leaders", async (LeaderRequest body, ClaimsPrincipal user, AppDbContext db, AccessRules access, Billing billing) =>
        {
            if (await AdminAsync(user, access) is not { } me) return Forbidden();
            if (await billing.RequireWritableAsync(me.CommunityId) is { } denied) return denied;
            var inCommunity = await db.Units.AnyAsync(u => u.Id == body.UnitId && u.CommunityId == me.CommunityId)
                && await db.Profiles.AnyAsync(p => p.Id == body.ProfileId && p.CommunityId == me.CommunityId);
            if (!inCommunity) return Api.Error("Choose a member and group in your community.");

            var membership = await db.Memberships.SingleOrDefaultAsync(m => m.ProfileId == body.ProfileId && m.UnitId == body.UnitId);
            if (membership is null)
            {
                membership = new Membership { ProfileId = body.ProfileId, UnitId = body.UnitId, CommunityId = me.CommunityId };
                db.Memberships.Add(membership);
            }
            membership.UnitRole = UnitRoles.Leader;
            membership.SetStatus(MembershipStatuses.Verified, me.Id);
            await db.SaveChangesAsync();
            return Api.Ok();
        });

        group.MapPost("/invites", async (InviteRequest body, ClaimsPrincipal user, AppDbContext db, AccessRules access,
            IOptions<AppSettings> settings, Billing billing) =>
        {
            if (await AdminAsync(user, access) is not { } me)
                return Api.Error("Only community administrators can create invites.", StatusCodes.Status403Forbidden);
            if (await billing.CheckMemberLimitAsync(me.CommunityId) is { } denied) return denied;
            if (body.UnitId is { } unitId && !await db.Units.AnyAsync(u => u.Id == unitId && u.CommunityId == me.CommunityId))
                return Api.Error("Choose a group in your community.");

            var days = Math.Clamp(body.ExpiresInDays ?? 7, 1, 30);
            var token = Tokens.NewToken();
            var invite = new Invite
            {
                CommunityId = me.CommunityId,
                UnitId = body.UnitId,
                Role = Roles.Member,
                TokenHash = Tokens.Sha256(token),
                ExpiresAt = DateTimeOffset.UtcNow.AddDays(days),
                CreatedBy = me.Id,
            };
            db.Invites.Add(invite);
            db.Audit(me.CommunityId, me.Id.ToString(), "invite.created", "invites", invite.Id);
            await db.SaveChangesAsync();
            return Results.Ok(new { invite_url = ApplicationEndpoints.InviteUrl(settings.Value, token), expires_at = invite.ExpiresAt });
        });

        group.MapGet("/message-reports", async (ClaimsPrincipal user, AppDbContext db, AccessRules access) =>
        {
            if (await AdminAsync(user, access) is not { } me) return Forbidden();
            var allCommunities = me.Role == Roles.PlatformAdmin;
            var reports = await (
                from r in db.DirectMessageReports
                join c in db.DirectConversations on r.ConversationId equals c.Id
                join requester in db.Profiles on c.RequesterId equals requester.Id
                join recipient in db.Profiles on c.RecipientId equals recipient.Id
                join reporter in db.Profiles on r.ReporterId equals reporter.Id
                join m in db.DirectMessages on r.MessageId equals (Guid?)m.Id into messages
                from m in messages.DefaultIfEmpty()
                where allCommunities || c.CommunityId == me.CommunityId
                orderby r.CreatedAt descending
                select new
                {
                    r.Id, r.ConversationId, r.ReporterId,
                    ReporterName = reporter.FullName,
                    ReportedMemberName = r.ReporterId == c.RequesterId ? recipient.FullName : requester.FullName,
                    MessageBody = m == null ? null : m.Body,
                    r.Reason, r.Details, r.Status, r.CreatedAt,
                }).ToListAsync();
            return Results.Ok(reports);
        });

        group.MapPatch("/message-reports/{id:guid}", async (Guid id, ReportStatusRequest body, ClaimsPrincipal user,
            AppDbContext db, AccessRules access) =>
        {
            if (await AdminAsync(user, access) is not { } me) return Forbidden();
            if (!DirectMessageReport.Statuses.Contains(body.Status ?? "")) return Api.Error("Choose a valid status.");
            var report = await db.DirectMessageReports.SingleOrDefaultAsync(r => r.Id == id);
            if (report is null || !await access.CanReviewReportsForAsync(me, report.ConversationId))
                return Api.Error("Report not found.", StatusCodes.Status404NotFound);
            report.Status = body.Status!;
            await db.SaveChangesAsync();
            return Api.Ok();
        });
    }

    private static async Task<Profile?> AdminAsync(ClaimsPrincipal user, AccessRules access)
    {
        var me = await access.ProfileAsync(user.UserId());
        return me is not null && Roles.IsAdmin(me.Role) ? me : null;
    }

    private static IResult Forbidden() => Api.Error("Administrator access is required.", StatusCodes.Status403Forbidden);
}
