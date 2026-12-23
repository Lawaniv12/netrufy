using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Netrufy.Api.Auth;
using Netrufy.Api.Data;
using Netrufy.Api.Hubs;
using Netrufy.Api.Services;

namespace Netrufy.Api.Endpoints;

/// <summary>
/// The Trust page: Home Cell membership, member references (old manage-member-reference function),
/// testimonials about the member, and guarantor requests (old request-attestation function).
/// </summary>
public static class TrustEndpoints
{
    public record HomeCellReviewRequest(Guid ProfileId, Guid UnitId, bool Approve);
    public record ReferenceRequest(Guid RecipientId);
    public record ReferenceResponse(string? Decision, string? Relationship, int? YearsKnown, string? Statement);
    public record TestimonialReview(bool Approve);
    public record AttestationRequest(string? GuarantorName, string? GuarantorPhone);

    public static void MapTrustEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/trust").RequireAuthorization();

        group.MapGet("/", async (ClaimsPrincipal user, AppDbContext db, AccessRules access) =>
        {
            var me = await access.ProfileAsync(user.UserId());
            if (me is null) return Api.NoProfile();

            var attestations = await db.Attestations.Where(a => a.ProfileId == me.Id).OrderByDescending(a => a.CreatedAt)
                .Select(a => new
                {
                    a.Id, a.ProfileId, a.CommunityId, a.GuarantorName, a.Relationship, a.YearsKnown, a.Statement,
                    a.Status, a.VerifiedAt, a.CreatedAt,
                }).ToListAsync();
            var testimonials = await db.Testimonials.Where(t => t.ProfileId == me.Id).OrderByDescending(t => t.CreatedAt)
                .Select(t => new { t.Id, t.ProfileId, t.AuthorId, t.Body, t.ImagePath, t.Status, t.CreatedAt }).ToListAsync();
            var homeCells = await db.Units.Where(u => u.CommunityId == me.CommunityId && u.Kind == UnitKinds.HomeCell)
                .OrderBy(u => u.Name).Select(u => new { u.Id, u.Name, u.Kind }).ToListAsync();
            var memberships = await db.Memberships.Where(m => m.ProfileId == me.Id)
                .Select(m => new { m.UnitId, m.Status }).ToListAsync();

            var managed = await access.ManagedUnitIdsAsync(me);
            var homeCellRequests = await (
                from m in db.Memberships
                join u in db.Units on m.UnitId equals u.Id
                join p in db.Profiles on m.ProfileId equals p.Id
                where u.Kind == UnitKinds.HomeCell && m.Status == MembershipStatuses.Pending && managed.Contains(m.UnitId)
                select new { m.ProfileId, m.UnitId, home_cell_name = u.Name, p.FullName, m.Status }).ToListAsync();

            var references = await (
                from r in db.MemberReferences
                join requester in db.Profiles on r.RequesterId equals requester.Id
                join recipient in db.Profiles on r.RecipientId equals recipient.Id
                where r.RequesterId == me.Id || r.RecipientId == me.Id
                orderby r.CreatedAt descending
                select new
                {
                    r.Id, r.CommunityId, r.RequesterId, r.RecipientId, r.Status, r.Relationship, r.YearsKnown, r.Statement,
                    r.CreatedAt, r.RespondedAt, RequesterName = requester.FullName, RecipientName = recipient.FullName,
                }).ToListAsync();

            // Members who share at least one verified Unit or Home Cell with me.
            var myGroups = await db.Memberships.Where(m => m.ProfileId == me.Id && m.Status == MembershipStatuses.Verified)
                .Select(m => m.UnitId).ToListAsync();
            var sharedRows = await (
                from m in db.Memberships
                join p in db.Profiles on m.ProfileId equals p.Id
                join u in db.Units on m.UnitId equals u.Id
                where myGroups.Contains(m.UnitId) && m.Status == MembershipStatuses.Verified
                    && p.CommunityId == me.CommunityId && p.Role == Roles.Member && p.Id != me.Id
                select new { p.Id, p.FullName, GroupName = u.Name }).ToListAsync();
            var candidates = sharedRows.GroupBy(r => new { r.Id, r.FullName }).OrderBy(g => g.Key.FullName)
                .Select(g => new { g.Key.Id, g.Key.FullName, shared_groups = g.Select(r => r.GroupName).Distinct().Order().ToList() });

            return Results.Ok(new
            {
                attestations, testimonials,
                home_cells = homeCells,
                memberships,
                home_cell_requests = homeCellRequests,
                references,
                reference_candidates = candidates,
            });
        });

        group.MapPost("/home-cells/{unitId:guid}/request", async (Guid unitId, ClaimsPrincipal user, AppDbContext db, AccessRules access, Billing billing) =>
        {
            var me = await access.ProfileAsync(user.UserId());
            if (me is null) return Api.NoProfile();
            if (await billing.RequireWritableAsync(me.CommunityId) is { } planDenied) return planDenied;
            if (!await db.Units.AnyAsync(u => u.Id == unitId && u.CommunityId == me.CommunityId && u.Kind == UnitKinds.HomeCell))
                return Api.Error("Choose a Home Cell in your community.");

            var existing = await db.Memberships.SingleOrDefaultAsync(m => m.ProfileId == me.Id && m.UnitId == unitId);
            if (existing is null)
                db.Memberships.Add(new Membership { ProfileId = me.Id, UnitId = unitId, CommunityId = me.CommunityId, Status = MembershipStatuses.Pending });
            else if (existing.Status == MembershipStatuses.Rejected)
                existing.SetStatus(MembershipStatuses.Pending, me.Id);
            else
                return Api.Error("You already have a request or membership for this Home Cell.", StatusCodes.Status409Conflict);
            await db.SaveChangesAsync();
            return Api.Ok();
        });

        group.MapPost("/home-cells/review", async (HomeCellReviewRequest body, ClaimsPrincipal user, AppDbContext db, AccessRules access, Billing billing) =>
        {
            var me = await access.ProfileAsync(user.UserId());
            if (me is null) return Api.NoProfile();
            if (await billing.RequireWritableAsync(me.CommunityId) is { } planDenied) return planDenied;
            var membership = await db.Memberships.SingleOrDefaultAsync(m => m.ProfileId == body.ProfileId
                && m.UnitId == body.UnitId && m.Status == MembershipStatuses.Pending);
            if (membership is null) return Api.Error("This request is no longer pending.", StatusCodes.Status404NotFound);
            var allowed = (Roles.IsAdmin(me.Role) && membership.CommunityId == me.CommunityId)
                || (body.ProfileId != me.Id && await access.CanManageUnitAsync(me, body.UnitId));
            if (!allowed) return Api.Error("You cannot review this request.", StatusCodes.Status403Forbidden);

            membership.SetStatus(body.Approve ? MembershipStatuses.Verified : MembershipStatuses.Rejected, me.Id);
            await db.SaveChangesAsync();
            return Api.Ok();
        });

        group.MapPost("/references", async (ReferenceRequest body, ClaimsPrincipal user, AppDbContext db, AccessRules access,
            IEmailSender email, Notifier notifier, Billing billing) =>
        {
            var me = await access.ProfileAsync(user.UserId());
            if (me is null || me.Role != Roles.Member) return Api.Error("An active community member account is required.", StatusCodes.Status403Forbidden);
            if (await billing.RequireFeatureAsync(me.CommunityId, PlanFeature.References) is { } planDenied) return planDenied;
            if (body.RecipientId == Guid.Empty || body.RecipientId == me.Id) return Api.Error("Choose another member.");
            var recipient = await db.Profiles.SingleOrDefaultAsync(p => p.Id == body.RecipientId
                && p.CommunityId == me.CommunityId && p.Role == Roles.Member);
            if (recipient is null) return Api.Error("That member is not available in your community.", StatusCodes.Status404NotFound);
            if (!await db.Memberships.AnyAsync(m => m.ProfileId == me.Id && m.CommunityId == me.CommunityId && m.Status == MembershipStatuses.Verified))
                return Api.Error("You need an active verified Unit or Homecell membership to request a reference.", StatusCodes.Status403Forbidden);
            if (!await access.SharesVerifiedGroupAsync(me.Id, recipient.Id))
                return Api.Error("You can request a reference only from an active member who shares a verified Unit or Homecell with you.", StatusCodes.Status403Forbidden);

            var reference = new MemberReference { CommunityId = me.CommunityId, RequesterId = me.Id, RecipientId = recipient.Id };
            db.MemberReferences.Add(reference);
            db.Audit(me.CommunityId, me.Id.ToString(), "member_reference.requested", "member_references", reference.Id);
            try
            {
                await db.SaveChangesAsync();
            }
            catch (DbUpdateException error) when (Api.IsUniqueViolation(error))
            {
                return Api.Error("A reference request is already waiting for this member.", StatusCodes.Status409Conflict);
            }

            await notifier.ToUsersAsync([recipient.Id], NotificationEvents.ReferenceReceived, new { reference_id = reference.Id });
            var address = await db.Users.Where(u => u.Id == recipient.Id).Select(u => u.Email).SingleOrDefaultAsync();
            var emailSent = address is not null && await email.SendAsync(address, "A community member requested a reference",
                $"{me.FullName} requested a member reference in Netrufy. Sign in to Netrufy and open Trust to respond.");
            return Results.Ok(new { ok = true, email_sent = emailSent });
        });

        group.MapPost("/references/{id:guid}/respond", async (Guid id, ReferenceResponse body, ClaimsPrincipal user,
            AppDbContext db, AccessRules access, IEmailSender email, Billing billing) =>
        {
            var me = await access.ProfileAsync(user.UserId());
            if (me is null || me.Role != Roles.Member) return Api.Error("An active community member account is required.", StatusCodes.Status403Forbidden);
            if (await billing.RequireFeatureAsync(me.CommunityId, PlanFeature.References) is { } planDenied) return planDenied;
            var decision = body.Decision switch { "accept" => ReferenceStatuses.Accepted, "decline" => ReferenceStatuses.Declined, _ => null };
            if (decision is null) return Api.Error("Choose a request and response.");
            var reference = await db.MemberReferences.SingleOrDefaultAsync(r => r.Id == id && r.RecipientId == me.Id && r.Status == ReferenceStatuses.Pending);
            if (reference is null) return Api.Error("This reference request is no longer available.", StatusCodes.Status404NotFound);
            if (!await access.SharesVerifiedGroupAsync(me.Id, reference.RequesterId))
                return Api.Error("You must still share an active verified group to respond to this request.", StatusCodes.Status403Forbidden);

            var relationship = Tokens.Clip(body.Relationship, 80);
            var statement = Tokens.Clip(body.Statement, 600);
            var accepted = decision == ReferenceStatuses.Accepted;
            if (accepted && (relationship.Length < 2 || statement.Length < 20 || body.YearsKnown is not (>= 0 and <= 80)))
                return Api.Error("For an accepted reference, provide your relationship, years known, and a statement of at least 20 characters.");

            reference.Status = decision;
            reference.Relationship = accepted ? relationship : null;
            reference.Statement = accepted ? statement : null;
            reference.YearsKnown = accepted ? body.YearsKnown : null;
            reference.RespondedAt = DateTimeOffset.UtcNow;
            db.Audit(me.CommunityId, me.Id.ToString(), $"member_reference.{decision}", "member_references", reference.Id);
            await db.SaveChangesAsync();

            var address = await db.Users.Where(u => u.Id == reference.RequesterId).Select(u => u.Email).SingleOrDefaultAsync();
            var emailSent = address is not null && await email.SendAsync(address, "Your community reference request was answered",
                $"{me.FullName} {decision} your reference request in Netrufy. Sign in to Netrufy and open Trust to view the response.");
            return Results.Ok(new { ok = true, email_sent = emailSent });
        });

        // The member moderates testimonials written about them; admins may moderate their community's.
        group.MapPatch("/testimonials/{id:guid}", async (Guid id, TestimonialReview body, ClaimsPrincipal user, AppDbContext db, AccessRules access) =>
        {
            var me = await access.ProfileAsync(user.UserId());
            if (me is null) return Api.NoProfile();
            var testimonial = await db.Testimonials.SingleOrDefaultAsync(t => t.Id == id);
            var allowed = testimonial is not null
                && (testimonial.ProfileId == me.Id || (Roles.IsAdmin(me.Role) && testimonial.CommunityId == me.CommunityId));
            if (!allowed) return Api.Error("Testimonial not found.", StatusCodes.Status404NotFound);
            testimonial!.Status = body.Approve ? ReviewStatuses.Approved : ReviewStatuses.Rejected;
            await db.SaveChangesAsync();
            return Api.Ok();
        });

        group.MapPost("/attestations", async (AttestationRequest body, ClaimsPrincipal user, AppDbContext db, AccessRules access,
            ISmsSender sms, IOptions<AppSettings> settings, ILoggerFactory logs, Billing billing) =>
        {
            var me = await access.ProfileAsync(user.UserId());
            if (me is null) return Api.Error("Profile not found.", StatusCodes.Status404NotFound);
            if (await billing.CheckSmsAsync(me.CommunityId) is { } planDenied) return planDenied;
            var guarantorName = Tokens.Clip(body.GuarantorName, 80);
            var phone = Tokens.NormalizeNgPhone(body.GuarantorPhone);
            if (guarantorName.Length < 2 || phone.Length < 10) return Api.Error("Check the name and phone number.");
            if (phone == Tokens.NormalizeNgPhone(me.Phone)) return Api.Error("You can't vouch for yourself.");
            if (!sms.IsConfigured)
                return Api.Error("SMS delivery is not configured. The administrator must add the Termii API key and sender ID.", StatusCodes.Status503ServiceUnavailable);

            if (await db.Attestations.CountAsync(a => a.ProfileId == me.Id && a.Status == AttestationStatuses.Pending) >= 5)
                return Api.Error("Too many pending requests. Wait for a reply first.", StatusCodes.Status429TooManyRequests);
            var guarantor = await db.Profiles.SingleOrDefaultAsync(p => p.CommunityId == me.CommunityId && p.Phone == phone);
            if (guarantor is null) return Api.Error("The guarantor must already have a Netrufy profile in your community.", StatusCodes.Status403Forbidden);
            if (!await db.Memberships.AnyAsync(m => m.ProfileId == guarantor.Id && m.CommunityId == me.CommunityId && m.Status == MembershipStatuses.Verified))
                return Api.Error("The guarantor must have an active verified Unit or Homecell membership.", StatusCodes.Status403Forbidden);

            var token = Tokens.NewToken();
            var attestation = new Attestation
            {
                ProfileId = me.Id,
                CommunityId = me.CommunityId,
                GuarantorName = guarantor.FullName,
                GuarantorPhone = phone,
                GuarantorUserId = guarantor.Id,
                TokenHash = Tokens.Sha256(token),
                TokenExpiresAt = DateTimeOffset.UtcNow.AddDays(7),
            };
            db.Attestations.Add(attestation);
            await db.SaveChangesAsync();
            try
            {
                await sms.SendAsync(phone, $"{me.FullName} asked you to vouch for them. Open: {settings.Value.BaseUrl.TrimEnd('/')}/g/{token}");
            }
            catch (Exception error)
            {
                db.Attestations.Remove(attestation);
                await db.SaveChangesAsync();
                logs.CreateLogger("Attestations").LogError(error, "Guarantor SMS delivery failed");
                return Api.Error("The request was not saved because the SMS could not be delivered. Check the Termii sender ID and phone number.", StatusCodes.Status502BadGateway);
            }
            billing.RecordSms(me.CommunityId, "guarantor_request");
            await db.SaveChangesAsync();
            return Api.Ok();
        });
    }
}
