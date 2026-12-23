using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Netrufy.Api.Auth;
using Netrufy.Api.Data;
using Netrufy.Api.Services;

namespace Netrufy.Api.Endpoints;

/// <summary>
/// Self-service churches: a church signs up (starting a free trial), then its admin works through setup:
/// church details, units, and a head for each unit. Each church also has its own public page at /c/{slug}.
/// </summary>
public static partial class ChurchEndpoints
{
    public record SignupRequest(string? ChurchName, string? Slug, string? FullName, string? Email, string? Password, string? Phone);
    public record ChurchDetailsRequest(string? Name, string? Slug);
    public record UnitHeadRequest(Guid UnitId, string? FullName, string? Email);

    private const int UnitHeadInviteDays = 14;

    /// <summary>Web addresses that would clash with app pages, or could be mistaken for Netrufy itself.</summary>
    private static readonly HashSet<string> ReservedSlugs =
    [
        "admin", "api", "app", "apply", "assets", "auth", "billing", "c", "church", "churches", "dashboard", "directory",
        "g", "help", "hubs", "invite", "login", "logout", "messages", "netrufy", "pricing", "profile", "settings", "setup",
        "signup", "start", "static", "support", "trust", "unit-admin", "www",
    ];

    [GeneratedRegex("^[a-z0-9]+(?:-[a-z0-9]+)*$")]
    private static partial Regex SlugPattern();

    public static void MapChurchEndpoints(this IEndpointRouteBuilder app)
    {
        // ---- Public ----

        app.MapGet("/api/churches/slug-check", async (string? slug, AppDbContext db) =>
        {
            var normalized = NormalizeSlug(slug);
            if (SlugProblem(normalized) is { } problem) return Results.Ok(new { slug = normalized, available = false, reason = problem });
            var taken = await db.Communities.AnyAsync(c => c.Slug == normalized);
            return Results.Ok(new { slug = normalized, available = !taken, reason = taken ? "That web address is already taken." : null });
        }).RequireRateLimiting("public");

        // Creates the admin's account, the church, its free trial and the admin's profile together.
        app.MapPost("/api/churches/signup", async (SignupRequest body, AppDbContext db, UserManager<AppUser> users,
            TokenService tokens, IEmailSender email, IOptions<AppSettings> settings) =>
        {
            var churchName = Tokens.Clip(body.ChurchName, 200);
            var slug = NormalizeSlug(body.Slug);
            var fullName = Tokens.Clip(body.FullName, 120);
            var address = (body.Email ?? "").Trim().ToLowerInvariant();
            var phone = Tokens.NormalizeNgPhone(body.Phone);
            if (phone.Length > 15) phone = phone[..15];

            if (churchName.Length < 3) return Api.Error("Enter your church's name.");
            if (SlugProblem(slug) is { } slugProblem) return Api.Error(slugProblem);
            if (fullName.Length < 2) return Api.Error("Enter your full name.");
            if (!Api.IsEmail(address)) return Api.Error("Enter a valid email address.");
            if (phone.Length < 10) return Api.Error("Enter a valid phone number.");
            if ((body.Password ?? "").Length is < 8 or > 128) return Api.Error("Choose a password with at least 8 characters.");

            if (await users.FindByEmailAsync(address) is not null)
                return Api.Error("An account already exists for this email. Sign in, or use a different email for your church's admin account.",
                    StatusCodes.Status409Conflict);
            if (await db.Communities.AnyAsync(c => c.Slug == slug))
                return Api.Error("That web address is already taken. Try another.", StatusCodes.Status409Conflict);
            if (await db.Profiles.AnyAsync(p => p.Phone == phone))
                return Api.Error("This phone number is already registered on Netrufy. Use a different number.", StatusCodes.Status409Conflict);

            var requireConfirmation = settings.Value.RequireConfirmedEmail;
            var user = new AppUser
            {
                Id = Guid.NewGuid(),
                UserName = address,
                Email = address,
                EmailConfirmed = !requireConfirmation,
                SignupFullName = fullName,
                SignupPhone = phone,
            };

            var failure = await db.InTransactionAsync<IResult?>(async () =>
            {
                var created = await users.CreateAsync(user, body.Password!);
                if (!created.Succeeded) return (Api.Error(created.Errors.First().Description), false);

                var community = new Community { Name = churchName, Slug = slug };
                db.Communities.Add(community);
                db.Subscriptions.Add(Billing.NewTrial(community.Id));
                db.Profiles.Add(new Profile { Id = user.Id, CommunityId = community.Id, Role = Roles.CommunityAdmin, FullName = fullName, Phone = phone });
                db.Audit(community.Id, user.Id.ToString(), "church.signed_up", "communities", community.Id);
                try
                {
                    await db.SaveChangesAsync();
                }
                catch (DbUpdateException error) when (Api.IsUniqueViolation(error))
                {
                    // Someone took the same address or phone number a moment ago.
                    return (Api.Error("That web address or phone number was just taken. Try again.", StatusCodes.Status409Conflict), false);
                }
                return (null, true);
            });
            if (failure is not null) return failure;

            if (!requireConfirmation)
                return Results.Ok(new { session = await tokens.IssueAsync(user), confirmation_required = false, slug });

            var token = AuthEndpoints.Encode(await users.GenerateEmailConfirmationTokenAsync(user));
            var link = AuthEndpoints.CallbackLink(settings.Value, "confirm", user.Id, token, "/setup");
            await email.SendAsync(address, $"Confirm your email to set up {churchName} on Netrufy",
                $"Welcome to Netrufy, {fullName}.\n\n{churchName} is on a free {(int)Plans.TrialLength.TotalDays}-day trial. " +
                $"Confirm your email address to start setting it up:\n{link}\n\nIf you did not sign up, ignore this email.");
            return Results.Ok(new { session = (AuthSession?)null, confirmation_required = true, slug });
        }).RequireRateLimiting("auth");

        // Church finder for the general application form: churches in good standing with at least one unit,
        // matched by name (?q=). Without q, the first few alphabetically, so a small network still shows something.
        app.MapGet("/api/churches", async (string? q, AppDbContext db, Billing billing) =>
        {
            var publicChurches = await billing.PublicCommunityIdsAsync();
            var term = (q ?? "").Trim();
            if (term.Length > 80) term = term[..80];
            var query = db.Communities.AsNoTracking().Where(c => publicChurches.Contains(c.Id));
            if (term.Length > 0) query = query.Where(c => c.Name.Contains(term) || c.Slug.Contains(term));
            var churches = await query
                .Select(c => new
                {
                    c.Id, c.Name, c.Slug,
                    unit_count = db.Units.Count(u => u.CommunityId == c.Id && u.Kind == UnitKinds.Unit),
                })
                .Where(c => c.unit_count > 0)
                .OrderBy(c => c.Name)
                .Take(12)
                .ToListAsync();
            return Results.Ok(churches);
        }).RequireRateLimiting("public");

        // A church's public page: its name, and the units open to applications while the church is in good standing.
        app.MapGet("/api/churches/{slug}", async (string slug, AppDbContext db, Billing billing) =>
        {
            var church = await db.Communities.AsNoTracking().SingleOrDefaultAsync(c => c.Slug == NormalizeSlug(slug));
            if (church is null) return Api.Error("We couldn't find that church.", StatusCodes.Status404NotFound);
            var open = (await billing.ForAsync(church.Id)).IsPublic;
            return Results.Ok(new
            {
                church.Id, church.Name, church.Slug,
                accepting_applications = open,
                units = open
                    ? await db.Units.Where(u => u.CommunityId == church.Id && u.Kind == UnitKinds.Unit).OrderBy(u => u.Name)
                        .Select(u => new { u.Id, u.Name }).ToListAsync()
                    : [],
            });
        }).RequireRateLimiting("public");

        // ---- Setup, for the church's admin ----

        var setup = app.MapGroup("/api/setup").RequireAuthorization();

        setup.MapGet("", async (ClaimsPrincipal user, AppDbContext db, AccessRules access, Billing billing, IOptions<AppSettings> settings) =>
        {
            if (await AdminAsync(user, access) is not { } me) return Forbidden();
            var church = await db.Communities.AsNoTracking().SingleAsync(c => c.Id == me.CommunityId);
            var units = await db.Units.Where(u => u.CommunityId == church.Id).OrderBy(u => u.Name)
                .Select(u => new { u.Id, u.Name, u.Kind }).ToListAsync();
            var unitIds = units.Select(u => u.Id).ToList();

            var leaders = await (
                from m in db.Memberships
                join p in db.Profiles on m.ProfileId equals p.Id
                where unitIds.Contains(m.UnitId) && m.UnitRole == UnitRoles.Leader && m.Status == MembershipStatuses.Verified
                orderby p.FullName
                select new { m.UnitId, ProfileId = p.Id, p.FullName }).ToListAsync();
            var now = DateTimeOffset.UtcNow;
            var pending = await db.Invites
                .Where(i => i.CommunityId == church.Id && i.UnitRole == UnitRoles.Leader && i.UsedAt == null && i.ExpiresAt > now)
                .OrderBy(i => i.CreatedAt)
                .Select(i => new { i.Id, i.UnitId, i.InviteeName, i.InviteeEmail, i.ExpiresAt }).ToListAsync();
            var memberCount = await db.Memberships.Where(m => unitIds.Contains(m.UnitId) && m.Status == MembershipStatuses.Verified)
                .GroupBy(m => m.UnitId).Select(g => new { UnitId = g.Key, Count = g.Count() }).ToListAsync();

            var baseUrl = settings.Value.BaseUrl.TrimEnd('/');
            return Results.Ok(new
            {
                church = new { church.Id, church.Name, church.Slug, setup_completed_at = church.SetupCompletedAt },
                public_url = $"{baseUrl}/c/{church.Slug}",
                apply_url = $"{baseUrl}/c/{church.Slug}/apply",
                subscription = await billing.SummaryAsync(church.Id),
                units = units.Select(u => new
                {
                    u.Id, u.Name, u.Kind,
                    member_count = memberCount.FirstOrDefault(c => c.UnitId == u.Id)?.Count ?? 0,
                    leaders = leaders.Where(l => l.UnitId == u.Id).Select(l => new { profile_id = l.ProfileId, full_name = l.FullName }),
                    pending_heads = pending.Where(i => i.UnitId == u.Id).Select(i => new
                    {
                        invite_id = i.Id, full_name = i.InviteeName, email = i.InviteeEmail, expires_at = i.ExpiresAt,
                    }),
                }),
            });
        });

        setup.MapPatch("/church", async (ChurchDetailsRequest body, ClaimsPrincipal user, AppDbContext db, AccessRules access, Billing billing) =>
        {
            if (await AdminAsync(user, access) is not { } me) return Forbidden();
            if (await billing.RequireWritableAsync(me.CommunityId) is { } denied) return denied;
            var church = await db.Communities.SingleAsync(c => c.Id == me.CommunityId);

            var name = Tokens.Clip(body.Name, 200);
            if (name.Length < 3) return Api.Error("Enter your church's name.");
            church.Name = name;

            if (body.Slug is not null && NormalizeSlug(body.Slug) is var slug && slug != church.Slug)
            {
                // Links get shared once the church goes live, so the address is fixed after setup.
                if (church.SetupCompletedAt is not null)
                    return Api.Error("Your web address can't be changed after setup. Contact support if you need to change it.");
                if (SlugProblem(slug) is { } problem) return Api.Error(problem);
                if (await db.Communities.AnyAsync(c => c.Slug == slug))
                    return Api.Error("That web address is already taken. Try another.", StatusCodes.Status409Conflict);
                church.Slug = slug;
            }
            db.Audit(church.Id, me.Id.ToString(), "church.updated", "communities", church.Id);
            try
            {
                await db.SaveChangesAsync();
            }
            catch (DbUpdateException error) when (Api.IsUniqueViolation(error))
            {
                return Api.Error("That web address is already taken. Try another.", StatusCodes.Status409Conflict);
            }
            return Results.Ok(new { church.Name, church.Slug });
        });

        // Names the head of a unit. Someone already in this church becomes leader straight away;
        // anyone else is emailed an invite and becomes leader when they accept it.
        setup.MapPost("/unit-heads", async (UnitHeadRequest body, ClaimsPrincipal user, AppDbContext db, AccessRules access,
            Billing billing, UserManager<AppUser> users, IEmailSender email, IOptions<AppSettings> settings) =>
        {
            if (await AdminAsync(user, access) is not { } me) return Forbidden();
            if (await billing.RequireWritableAsync(me.CommunityId) is { } denied) return denied;
            var unit = await db.Units.SingleOrDefaultAsync(u => u.Id == body.UnitId && u.CommunityId == me.CommunityId);
            if (unit is null) return Api.Error("Choose a unit in your church.");
            var fullName = Tokens.Clip(body.FullName, 120);
            var address = (body.Email ?? "").Trim().ToLowerInvariant();
            if (fullName.Length < 2) return Api.Error("Enter the unit head's full name.");
            if (!Api.IsEmail(address)) return Api.Error("Enter the unit head's email address.");

            var existing = await users.FindByEmailAsync(address);
            var existingProfile = existing is null ? null : await db.Profiles.SingleOrDefaultAsync(p => p.Id == existing.Id);
            if (existingProfile is not null && existingProfile.CommunityId != me.CommunityId)
                return Api.Error("This person already belongs to another church on Netrufy. Use a different email.", StatusCodes.Status409Conflict);

            if (existingProfile is not null)
            {
                var membership = await db.Memberships.SingleOrDefaultAsync(m => m.ProfileId == existingProfile.Id && m.UnitId == unit.Id);
                if (membership is null)
                {
                    membership = new Membership { ProfileId = existingProfile.Id, UnitId = unit.Id, CommunityId = me.CommunityId };
                    db.Memberships.Add(membership);
                }
                membership.UnitRole = UnitRoles.Leader;
                membership.SetStatus(MembershipStatuses.Verified, me.Id);
                db.Audit(me.CommunityId, me.Id.ToString(), "unit_head.assigned", "units", unit.Id);
                await db.SaveChangesAsync();
                return Results.Ok(new { assigned = true, full_name = existingProfile.FullName, invite_url = (string?)null });
            }

            if (await billing.CheckMemberLimitAsync(me.CommunityId) is { } full) return full;

            // Naming someone again replaces their earlier, unused invite for this unit.
            await db.Invites.Where(i => i.CommunityId == me.CommunityId && i.UnitId == unit.Id && i.UnitRole == UnitRoles.Leader
                    && i.UsedAt == null && i.InviteeEmail == address)
                .ExecuteDeleteAsync();

            var token = Tokens.NewToken();
            var invite = new Invite
            {
                CommunityId = me.CommunityId,
                UnitId = unit.Id,
                Role = Roles.Member,
                UnitRole = UnitRoles.Leader,
                TokenHash = Tokens.Sha256(token),
                ExpiresAt = DateTimeOffset.UtcNow.AddDays(UnitHeadInviteDays),
                CreatedBy = me.Id,
                InviteeEmail = address,
                InviteeName = fullName,
            };
            db.Invites.Add(invite);
            db.Audit(me.CommunityId, me.Id.ToString(), "unit_head.invited", "invites", invite.Id);
            await db.SaveChangesAsync();

            var churchName = await db.Communities.Where(c => c.Id == me.CommunityId).Select(c => c.Name).SingleAsync();
            var inviteUrl = ApplicationEndpoints.InviteUrl(settings.Value, token);
            await email.SendAsync(address, $"You've been named head of {unit.Name} at {churchName}",
                $"Hello {fullName},\n\n{me.FullName} has named you head of {unit.Name} at {churchName} on Netrufy, " +
                $"the church's member directory.\n\nAccept the invitation and create your account here " +
                $"(the link expires in {UnitHeadInviteDays} days):\n{inviteUrl}\n\n" +
                "As unit head you'll review people who apply to join your unit.\n\nIf you weren't expecting this, you can ignore this email.");
            return Results.Ok(new { assigned = false, full_name = fullName, invite_url = inviteUrl });
        });

        setup.MapDelete("/unit-heads/{inviteId:guid}", async (Guid inviteId, ClaimsPrincipal user, AppDbContext db, AccessRules access) =>
        {
            if (await AdminAsync(user, access) is not { } me) return Forbidden();
            var deleted = await db.Invites.Where(i => i.Id == inviteId && i.CommunityId == me.CommunityId
                    && i.UnitRole == UnitRoles.Leader && i.UsedAt == null)
                .ExecuteDeleteAsync();
            return deleted == 0 ? Api.Error("That invitation was not found or has already been accepted.", StatusCodes.Status404NotFound) : Api.Ok();
        });

        setup.MapPost("/complete", async (ClaimsPrincipal user, AppDbContext db, AccessRules access) =>
        {
            if (await AdminAsync(user, access) is not { } me) return Forbidden();
            var church = await db.Communities.SingleAsync(c => c.Id == me.CommunityId);
            if (!await db.Units.AnyAsync(u => u.CommunityId == church.Id && u.Kind == UnitKinds.Unit))
                return Api.Error("Add at least one unit before you finish setup.");
            church.SetupCompletedAt ??= DateTimeOffset.UtcNow;
            db.Audit(church.Id, me.Id.ToString(), "church.setup_completed", "communities", church.Id);
            await db.SaveChangesAsync();
            return Results.Ok(new { setup_completed_at = church.SetupCompletedAt });
        });
    }

    /// <summary>"Grace Chapel, Lekki!" -> "grace-chapel-lekki".</summary>
    public static string NormalizeSlug(string? value)
    {
        var slug = Regex.Replace((value ?? "").Trim().ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        return slug.Length > 40 ? slug[..40].TrimEnd('-') : slug;
    }

    private static string? SlugProblem(string slug) =>
        slug.Length < 3 ? "Choose a web address with at least 3 letters or numbers."
        : !SlugPattern().IsMatch(slug) ? "Use only letters, numbers and dashes in your web address."
        : ReservedSlugs.Contains(slug) ? "That web address is reserved. Try another."
        : null;

    private static async Task<Profile?> AdminAsync(ClaimsPrincipal user, AccessRules access)
    {
        var me = await access.ProfileAsync(user.UserId());
        return me is not null && me.Role == Roles.CommunityAdmin ? me : null;
    }

    private static IResult Forbidden() => Api.Error("Only your church's administrator can do this.", StatusCodes.Status403Forbidden);
}
