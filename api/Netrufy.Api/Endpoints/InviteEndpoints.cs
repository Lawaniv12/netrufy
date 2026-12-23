using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Netrufy.Api.Auth;
using Netrufy.Api.Data;
using Netrufy.Api.Services;

namespace Netrufy.Api.Endpoints;

/// <summary>Ports of the validate-invite and redeem-invite edge functions.</summary>
public static class InviteEndpoints
{
    public record TokenRequest(string? Token);
    public record RedeemRequest(string? Token, string? FullName, string? Phone);

    public static void MapInviteEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/invites/validate", async (TokenRequest body, AppDbContext db) =>
        {
            var token = body.Token ?? "";
            if (token.Length < 20) return Results.Ok(new { valid = false });
            var hash = Tokens.Sha256(token);
            var invite = await db.Invites.AsNoTracking().SingleOrDefaultAsync(i => i.TokenHash == hash);
            if (invite is null || invite.UsedAt is not null || invite.ExpiresAt <= DateTimeOffset.UtcNow)
                return Results.Ok(new { valid = false });

            var communityName = await db.Communities.Where(c => c.Id == invite.CommunityId).Select(c => c.Name).SingleOrDefaultAsync();
            var group = invite.UnitId is null ? null
                : await db.Units.Where(u => u.Id == invite.UnitId).Select(u => new { u.Name, u.Kind }).SingleOrDefaultAsync();
            var since = DateTimeOffset.UtcNow.AddDays(-7);

            int memberCount, newMemberCount;
            List<DateTimeOffset?> recent;
            if (invite.UnitId is { } unitId)
            {
                var verified = db.Memberships.Where(m => m.UnitId == unitId && m.Status == MembershipStatuses.Verified);
                memberCount = await verified.CountAsync();
                newMemberCount = await verified.CountAsync(m => m.JoinedAt >= since);
                recent = await verified.Where(m => m.JoinedAt >= since).OrderByDescending(m => m.JoinedAt)
                    .Select(m => m.JoinedAt).Take(3).ToListAsync();
            }
            else
            {
                var members = db.Profiles.Where(p => p.CommunityId == invite.CommunityId && p.Role == Roles.Member);
                memberCount = await members.CountAsync();
                newMemberCount = await members.CountAsync(p => p.CreatedAt >= since);
                recent = await members.Where(p => p.CreatedAt >= since).OrderByDescending(p => p.CreatedAt)
                    .Select(p => (DateTimeOffset?)p.CreatedAt).Take(3).ToListAsync();
            }

            return Results.Ok(new
            {
                valid = true,
                community_name = communityName,
                group_name = group?.Name,
                group_kind = group?.Kind,
                unit_role = invite.UnitRole,
                member_count = memberCount,
                new_member_count = newMemberCount,
                recent_joins = recent.Select(at => new { at }),
                invitee_email = invite.InviteeEmail,
                invitee_name = invite.InviteeName,
                invitee_phone = invite.InviteePhone,
            });
        }).RequireRateLimiting("public");

        // Creates the caller's profile from the invite and marks the invite used. Safe to call twice.
        app.MapPost("/api/invites/redeem", async (RedeemRequest body, ClaimsPrincipal principal, AppDbContext db,
            UserManager<AppUser> users, Billing billing) =>
        {
            var user = await users.FindByIdAsync(principal.UserId().ToString());
            if (user is null) return Api.Error("Please sign in first.", StatusCodes.Status401Unauthorized);
            var token = body.Token ?? "";
            if (token.Length < 20) return Api.Error("Missing invitation token.");
            if (await db.Profiles.AnyAsync(p => p.Id == user.Id)) return Api.Ok();

            var hash = Tokens.Sha256(token);
            var invite = await db.Invites.SingleOrDefaultAsync(i => i.TokenHash == hash);
            if (invite is null) return Api.Error("This invite link is invalid.", StatusCodes.Status404NotFound);
            if (invite.UsedAt is not null) return Api.Error("This invite has already been used.", StatusCodes.Status409Conflict);
            if (invite.ExpiresAt < DateTimeOffset.UtcNow) return Api.Error("This invite has expired.", StatusCodes.Status410Gone);
            if (invite.InviteeEmail is not null && !string.Equals(invite.InviteeEmail, user.Email, StringComparison.OrdinalIgnoreCase))
                return Api.Error("Sign in with the email address that was approved for this invitation.", StatusCodes.Status403Forbidden);
            if (await billing.CheckMemberLimitAsync(invite.CommunityId) is { } planDenied) return planDenied;

            var fullName = Tokens.Clip(invite.InviteeName ?? FirstNonEmpty(body.FullName, user.SignupFullName), 120);
            var phone = Tokens.NormalizeNgPhone(invite.InviteePhone ?? FirstNonEmpty(body.Phone, user.SignupPhone));
            if (phone.Length > 15) phone = phone[..15];
            if (fullName.Length < 2 || phone.Length < 10) return Api.Error("Missing profile details.");

            const string duplicatePhone = "This phone number is already registered. Sign in with the existing account or ask your administrator to update the number on your invitation.";
            if (await db.Profiles.AnyAsync(p => p.Phone == phone)) return Api.Error(duplicatePhone, StatusCodes.Status409Conflict);

            var publicListing = invite.InviteePublicListing;
            return await db.InTransactionAsync<IResult>(async () =>
            {
                // Claim the invite first, so two simultaneous redemptions cannot both succeed.
                var claimed = await db.Invites.Where(i => i.Id == invite.Id && i.UsedAt == null)
                    .ExecuteUpdateAsync(s => s.SetProperty(i => i.UsedAt, DateTimeOffset.UtcNow).SetProperty(i => i.UsedBy, (Guid?)null));
                if (claimed == 0) return (Api.Error("This invite has already been used.", StatusCodes.Status409Conflict), false);

                db.Profiles.Add(new Profile
                {
                    Id = user.Id,
                    CommunityId = invite.CommunityId,
                    Role = invite.Role,
                    FullName = fullName,
                    Phone = phone,
                    PublicListing = publicListing,
                    PhotoUrl = publicListing ? invite.InviteePhotoUrl : null,
                    Visibility = publicListing ? VisibilityLevels.PublicListingDefaults() : VisibilityLevels.Defaults(),
                });
                if (invite.UnitId is { } unitId)
                {
                    var kind = await db.Units.Where(u => u.Id == unitId).Select(u => u.Kind).SingleOrDefaultAsync();
                    // Unit heads were named by the church admin, so they start verified even for a home cell.
                    var leader = invite.UnitRole == UnitRoles.Leader;
                    var verified = leader || kind != UnitKinds.HomeCell;
                    db.Memberships.Add(new Membership
                    {
                        ProfileId = user.Id,
                        UnitId = unitId,
                        CommunityId = invite.CommunityId,
                        UnitRole = leader ? UnitRoles.Leader : UnitRoles.Member,
                        VerifiedBy = leader ? invite.CreatedBy : null,
                        Status = verified ? MembershipStatuses.Verified : MembershipStatuses.Pending,
                        VerifiedAt = verified ? DateTimeOffset.UtcNow : null,
                    });
                }
                db.Audit(invite.CommunityId, user.Id.ToString(), "invite.redeemed", "invites", invite.Id);
                try
                {
                    await db.SaveChangesAsync();
                }
                catch (DbUpdateException error) when (Api.IsUniqueViolation(error))
                {
                    return (Api.Error(duplicatePhone, StatusCodes.Status409Conflict), false);
                }
                // UsedBy references the profile, so it can only be set once the profile exists.
                await db.Invites.Where(i => i.Id == invite.Id).ExecuteUpdateAsync(s => s.SetProperty(i => i.UsedBy, user.Id));
                return (Api.Ok(), true);
            });
        }).RequireAuthorization();
    }

    private static string FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? "";
}
