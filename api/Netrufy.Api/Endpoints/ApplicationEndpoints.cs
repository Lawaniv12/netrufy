using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Netrufy.Api.Auth;
using Netrufy.Api.Data;
using Netrufy.Api.Hubs;
using Netrufy.Api.Services;

namespace Netrufy.Api.Endpoints;

/// <summary>
/// Public membership applications, and the unit-admin screen that reviews them
/// (old submit-membership-application and review-membership-application functions, and the
/// unit_application_queue / unit_member_roster views).
/// </summary>
public static class ApplicationEndpoints
{
    public record ReviewRequest(string? Decision, string? ReviewNote);
    public record DeactivateRequest(Guid ProfileId, Guid UnitId);

    public static void MapApplicationEndpoints(this IEndpointRouteBuilder app)
    {
        // Multipart form: the photo and the fields travel together, so there are no orphaned uploads.
        app.MapPost("/api/applications", async (HttpRequest request, AppDbContext db, IFileStore files, Notifier notifier, Billing billing) =>
        {
            if (!request.HasFormContentType) return Api.Error("Complete the application form.");
            var form = await request.ReadFormAsync();
            string Field(string name) => form[name].ToString();

            var fullName = Tokens.Clip(Field("full_name"), 120);
            var email = Tokens.Clip(Field("email"), 320).ToLowerInvariant();
            var phone = Tokens.NormalizeNgPhone(Field("phone"));
            if (phone.Length > 15) phone = phone[..15];
            if (!Api.IsEmail(email)) return Api.Error("Enter a valid email.");
            if (fullName.Length < 2 || phone.Length < 10 || !Guid.TryParse(Field("unit_id"), out var unitId))
                return Api.Error("Complete your name, phone number and Unit.");

            var unit = await db.Units.AsNoTracking().SingleOrDefaultAsync(u => u.Id == unitId);
            if (unit is null || unit.Kind != UnitKinds.Unit) return Api.Error("Choose a valid Unit.");
            if (!(await billing.ForAsync(unit.CommunityId)).IsPublic)
                return Api.Error("This church is not accepting applications right now.", StatusCodes.Status403Forbidden);

            var (photo, photoError) = await Images.ReadPhotoAsync(form.Files["photo"]);
            if (photo is null) return Api.Error(photoError == "Add a profile photo." ? "Upload a profile photo before submitting." : photoError!);

            var application = new MembershipApplication
            {
                CommunityId = unit.CommunityId,
                UnitId = unit.Id,
                FullName = fullName,
                Email = email,
                Phone = phone,
                Headline = Tokens.Clip(Field("headline"), 120),
                Bio = Tokens.Clip(Field("bio"), 1000),
                Skills = Tokens.CleanList(form["skills"]),
                Services = Tokens.CleanList(form["services"]),
                WantsPublicListing = Field("wants_public_listing") == "true",
            };
            application.PhotoPath = $"{application.Id}/photo";

            await files.SaveAsync(Buckets.Applications, application.PhotoPath, photo);
            db.MembershipApplications.Add(application);
            try
            {
                await db.SaveChangesAsync();
            }
            catch (DbUpdateException error) when (Api.IsUniqueViolation(error))
            {
                await files.DeleteAsync(Buckets.Applications, application.PhotoPath);
                return Api.Error("An application for this email and Unit is already open.", StatusCodes.Status409Conflict);
            }

            await notifier.ApplicationCreatedAsync(unit.CommunityId, unit.Id);
            return Api.Ok();
        }).RequireRateLimiting("public").DisableAntiforgery();

        var unitAdmin = app.MapGroup("/api/unit-admin").RequireAuthorization();

        unitAdmin.MapGet("/", async (ClaimsPrincipal user, AppDbContext db, AccessRules access, FileUrls urls) =>
        {
            var me = await access.ProfileAsync(user.UserId());
            if (me is null) return Api.NoProfile();
            var unitIds = await access.ManagedUnitIdsAsync(me);
            if (unitIds.Count == 0) return Api.Error("You do not manage any Unit.", StatusCodes.Status403Forbidden);

            var queue = await (
                from a in db.MembershipApplications
                join u in db.Units on a.UnitId equals u.Id
                where a.Status == ApplicationStatuses.Pending && unitIds.Contains(a.UnitId)
                orderby a.CreatedAt
                select new { a.Id, a.CommunityId, a.UnitId, UnitName = u.Name, a.FullName, a.Email, a.Phone, a.Headline, a.Bio, a.Skills, a.Services, a.CreatedAt })
                .ToListAsync();

            var roster = await (
                from m in db.Memberships
                join u in db.Units on m.UnitId equals u.Id
                join p in db.Profiles on m.ProfileId equals p.Id
                where m.Status == MembershipStatuses.Verified && u.Kind == UnitKinds.Unit && unitIds.Contains(m.UnitId)
                orderby p.FullName
                select new { m.ProfileId, m.UnitId, UnitName = u.Name, p.FullName, p.Phone, p.Headline, m.Since, m.UnitRole, m.JoinedAt })
                .ToListAsync();

            var managed = db.MembershipApplications.Where(a => unitIds.Contains(a.UnitId));
            var recent = await managed.OrderByDescending(a => a.CreatedAt).Take(20)
                .Select(a => new { a.Id, a.FullName, a.Status, a.CreatedAt, a.ReviewedAt }).ToListAsync();
            var approved = await managed.Where(a => a.Status == ApplicationStatuses.Approved)
                .OrderByDescending(a => a.ReviewedAt).Take(20)
                .Select(a => new { a.Id, a.FullName, a.Email, a.ReviewedAt }).ToListAsync();

            return Results.Ok(new
            {
                queue = queue.Select(a => new
                {
                    a.Id, a.CommunityId, a.UnitId, unit_name = a.UnitName, a.FullName, a.Email, a.Phone, a.Headline, a.Bio,
                    a.Skills, a.Services, a.CreatedAt,
                    photo_url = urls.SignedApplicationPhoto(a.Id, TimeSpan.FromMinutes(5)),
                }),
                roster,
                recent_applications = recent,
                approved_applications = approved,
            });
        });

        unitAdmin.MapPost("/applications/{id:guid}/review", async (Guid id, ReviewRequest body, ClaimsPrincipal user,
            AppDbContext db, AccessRules access, IFileStore files, IOptions<AppSettings> settings, Billing billing) =>
        {
            var decision = body.Decision is "approve" or "reject" ? body.Decision : null;
            if (decision is null) return Api.Error("Choose an application and action.");
            var (me, application, denied) = await LoadForReviewAsync(id, user, db, access);
            if (denied is not null) return denied;
            // Approving adds a member, so it must fit the plan; rejecting only needs a working subscription.
            var planDenied = decision == "approve"
                ? await billing.CheckMemberLimitAsync(application!.CommunityId)
                : await billing.RequireWritableAsync(application!.CommunityId);
            if (planDenied is not null) return planDenied;
            if (application!.Status != ApplicationStatuses.Pending)
                return Api.Error("This application has already been reviewed.", StatusCodes.Status409Conflict);

            var note = Tokens.Clip(body.ReviewNote, 500);
            application.ReviewNote = note.Length == 0 ? null : note;
            application.ReviewedBy = me!.Id;
            application.ReviewedAt = DateTimeOffset.UtcNow;

            if (decision == "reject")
            {
                application.Status = ApplicationStatuses.Rejected;
                db.Audit(application.CommunityId, me.Id.ToString(), "membership_application.rejected", "membership_applications", application.Id);
                await db.SaveChangesAsync();
                return Api.Ok();
            }

            string? photoUrl = null;
            if (application.WantsPublicListing)
            {
                var photo = await files.ReadAsync(Buckets.Applications, application.PhotoPath);
                if (photo is null) return Api.Error("Could not load the applicant photo.", StatusCodes.Status500InternalServerError);
                var photoPath = $"{application.CommunityId}/{application.Id}.jpg";
                await files.SaveAsync(Buckets.MemberPhotos, photoPath, photo);
                photoUrl = FileUrls.MemberPhotoPath(photoPath);
            }

            var token = Tokens.NewToken();
            var expiresAt = DateTimeOffset.UtcNow.AddDays(7);
            var invite = new Invite
            {
                CommunityId = application.CommunityId,
                UnitId = application.UnitId,
                Role = Roles.Member,
                TokenHash = Tokens.Sha256(token),
                ExpiresAt = expiresAt,
                CreatedBy = me.Id,
                InviteeEmail = application.Email,
                InviteeName = application.FullName,
                InviteePhone = application.Phone,
                InviteePhotoUrl = photoUrl,
                InviteePublicListing = application.WantsPublicListing,
                ApplicationId = application.Id,
            };
            db.Invites.Add(invite);
            application.Status = ApplicationStatuses.Approved;
            db.Audit(application.CommunityId, me.Id.ToString(), "membership_application.approved", "membership_applications", application.Id);
            await db.SaveChangesAsync();
            return Results.Ok(new { ok = true, invite_url = InviteUrl(settings.Value, token), expires_at = expiresAt });
        });

        unitAdmin.MapPost("/applications/{id:guid}/reissue-invite", async (Guid id, ClaimsPrincipal user, AppDbContext db,
            AccessRules access, IOptions<AppSettings> settings, Billing billing) =>
        {
            var (me, application, denied) = await LoadForReviewAsync(id, user, db, access);
            if (denied is not null) return denied;
            if (await billing.RequireWritableAsync(application!.CommunityId) is { } planDenied) return planDenied;
            if (application!.Status != ApplicationStatuses.Approved)
                return Api.Error("Only approved applications can receive a new invitation.", StatusCodes.Status409Conflict);
            var invite = await db.Invites.SingleOrDefaultAsync(i => i.ApplicationId == application.Id);
            if (invite is null) return Api.Error("No unused invitation was found for this application.", StatusCodes.Status404NotFound);
            if (invite.UsedAt is not null)
                return Api.Error("This invitation has already been used. The applicant should sign in instead.", StatusCodes.Status409Conflict);

            var token = Tokens.NewToken();
            var expiresAt = DateTimeOffset.UtcNow.AddDays(7);
            var hash = Tokens.Sha256(token);
            var rotated = await db.Invites.Where(i => i.Id == invite.Id && i.UsedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.TokenHash, hash).SetProperty(i => i.ExpiresAt, expiresAt));
            if (rotated == 0) return Api.Error("Could not reissue this invitation. Try again.", StatusCodes.Status409Conflict);

            db.Audit(application.CommunityId, me!.Id.ToString(), "membership_application.invite_reissued", "invites", invite.Id);
            await db.SaveChangesAsync();
            return Results.Ok(new { ok = true, invite_url = InviteUrl(settings.Value, token), expires_at = expiresAt });
        });

        // Removes a member from a Unit roster (old memberships_leader_verify / memberships_admin_write policies).
        unitAdmin.MapPost("/members/deactivate", async (DeactivateRequest body, ClaimsPrincipal user, AppDbContext db, AccessRules access) =>
        {
            var me = await access.ProfileAsync(user.UserId());
            if (me is null) return Api.NoProfile();
            var membership = await db.Memberships.SingleOrDefaultAsync(m => m.ProfileId == body.ProfileId
                && m.UnitId == body.UnitId && m.Status == MembershipStatuses.Verified);
            if (membership is null) return Api.Error("This member is no longer on the roster.", StatusCodes.Status404NotFound);
            var allowed = (Roles.IsAdmin(me.Role) && membership.CommunityId == me.CommunityId)
                || (body.ProfileId != me.Id && await access.CanManageUnitAsync(me, body.UnitId));
            if (!allowed) return Api.Error("You cannot change this membership.", StatusCodes.Status403Forbidden);

            membership.SetStatus(MembershipStatuses.Rejected, me.Id);
            await db.SaveChangesAsync();
            return Api.Ok();
        });
    }

    private static async Task<(Profile? Me, MembershipApplication? Application, IResult? Denied)> LoadForReviewAsync(
        Guid id, ClaimsPrincipal user, AppDbContext db, AccessRules access)
    {
        var me = await access.ProfileAsync(user.UserId());
        if (me is null) return (null, null, Api.NoProfile());
        var application = await db.MembershipApplications.SingleOrDefaultAsync(a => a.Id == id);
        if (application is null || application.CommunityId != me.CommunityId)
            return (me, null, Api.Error("Application not found in your community.", StatusCodes.Status404NotFound));
        if (!await access.CanManageUnitAsync(me, application.UnitId))
            return (me, null, Api.Error("You are not a leader of this Unit.", StatusCodes.Status403Forbidden));
        return (me, application, null);
    }

    public static string InviteUrl(AppSettings settings, string token) => $"{settings.BaseUrl.TrimEnd('/')}/invite/{token}";
}
