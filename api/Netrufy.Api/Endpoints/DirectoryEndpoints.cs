using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Netrufy.Api.Auth;
using Netrufy.Api.Data;
using Netrufy.Api.Services;

namespace Netrufy.Api.Endpoints;

/// <summary>
/// The directory, member links, the logged contact reveal, and the Units offered on the application form.
///
/// Two audiences:
///  - Members of a church see their fellow members with every field each member lets the church see.
///  - Everyone else (the public, and members of other churches) sees a limited card: first name and last
///    initial, photo, occupation and church, and only for members who opted into public listing. Nothing else,
///    and no way to make contact, even if a member marked more fields "public".
/// Churches that are read-only or archived (unpaid) are left out of everything public.
/// </summary>
public static class DirectoryEndpoints
{
    public static void MapDirectoryEndpoints(this IEndpointRouteBuilder app)
    {
        // ?church={slug} limits the directory to one church (its page at /c/{slug}).
        app.MapGet("/api/directory", async (string? church, ClaimsPrincipal user, AppDbContext db, AccessRules access, Billing billing,
            FileUrls urls) =>
        {
            var viewer = await access.ProfileAsync(user.UserId());
            var publicChurches = await billing.PublicCommunityIdsAsync();
            var myChurch = viewer?.CommunityId;
            var onlyChurch = await ChurchIdAsync(db, church);
            if (church is not null && onlyChurch is null) return Results.Ok(Array.Empty<object>());

            var rows = await (
                from p in db.Profiles
                join c in db.Communities on p.CommunityId equals c.Id
                where (p.Role == Roles.Member || p.Role == Roles.CommunityAdmin)
                    && (onlyChurch == null || p.CommunityId == onlyChurch)
                    && ((myChurch != null && p.CommunityId == myChurch) || (p.PublicListing && publicChurches.Contains(p.CommunityId)))
                orderby p.FullName
                select new { Profile = p, CommunityName = c.Name }).AsNoTracking().ToListAsync();

            // A fellow member sees a profile when its "listed" setting allows them to.
            rows = rows.Where(r => r.Profile.CommunityId != myChurch || AccessRules.CanSee(r.Profile.VisibilityOf("listed"), r.Profile.Id, viewer))
                .ToList();
            var ownIds = rows.Where(r => r.Profile.CommunityId == myChurch).Select(r => r.Profile.Id).ToList();

            var groups = await (
                from m in db.Memberships
                join u in db.Units on m.UnitId equals u.Id
                where ownIds.Contains(m.ProfileId) && m.Status == MembershipStatuses.Verified
                select new { m.ProfileId, u.Name, u.Kind }).ToListAsync();

            var references = await (
                from r in db.MemberReferences
                join endorser in db.Profiles on r.RecipientId equals endorser.Id
                where ownIds.Contains(r.RequesterId) && r.Status == ReferenceStatuses.Accepted
                orderby r.RespondedAt descending
                select new
                {
                    r.RequesterId, MemberName = endorser.FullName, r.Relationship, r.YearsKnown, r.Statement, r.RespondedAt,
                }).ToListAsync();

            var result = rows
                .OrderBy(r => r.Profile.CommunityId == myChurch ? 0 : 1)
                .Select(row =>
                {
                    var p = row.Profile;
                    if (p.CommunityId != myChurch)
                    {
                        return (object)new
                        {
                            p.Id, p.CommunityId, community_name = row.CommunityName,
                            full_name = PublicName(p.FullName),
                            headline = p.VisibilityOf("headline") == VisibilityLevels.Public ? p.Headline : null,
                            photo_url = p.VisibilityOf("photo") == VisibilityLevels.Public ? urls.Absolute(p.PhotoUrl) : null,
                            bio = (string?)null, skills = (List<string>?)null, services = (List<string>?)null, location = (string?)null,
                            units = (List<string>?)null, home_cells = (List<string>?)null, community_references = (object?)null,
                            limited = true,
                        };
                    }

                    bool Visible(string field) => AccessRules.CanSee(p.VisibilityOf(field), p.Id, viewer);
                    List<string> GroupNames(string kind) =>
                        groups.Where(g => g.ProfileId == p.Id && g.Kind == kind).Select(g => g.Name).Order().ToList();
                    return new
                    {
                        p.Id, p.CommunityId, community_name = row.CommunityName, p.FullName,
                        headline = Visible("headline") ? p.Headline : null,
                        photo_url = Visible("photo") ? urls.Absolute(p.PhotoUrl) : null,
                        bio = Visible("bio") ? p.Bio : null,
                        skills = Visible("skills") ? p.Skills : null,
                        services = Visible("services") ? p.Services : null,
                        location = Visible("location") ? p.Location : null,
                        units = Visible("units") ? GroupNames(UnitKinds.Unit) : null,
                        home_cells = Visible("units") ? GroupNames(UnitKinds.HomeCell) : null,
                        community_references = Visible("trust")
                            ? references.Where(r => r.RequesterId == p.Id).Select(r => new
                            {
                                member_name = r.MemberName, r.Relationship, r.YearsKnown, r.Statement, r.RespondedAt,
                            }).ToList()
                            : null,
                        limited = false,
                    };
                });
            return Results.Ok(result);
        });

        // Links are only for fellow members of the same church.
        app.MapGet("/api/directory/{id:guid}/links", async (Guid id, ClaimsPrincipal user, AppDbContext db, AccessRules access) =>
        {
            var viewer = await access.ProfileAsync(user.UserId());
            var profile = await db.Profiles.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id);
            if (viewer is null || profile is null || !AccessRules.CanSeeField(profile, "links", viewer))
                return Results.Ok(Array.Empty<object>());
            return Results.Ok(await db.ProfileLinks.Where(l => l.ProfileId == id).OrderBy(l => l.CreatedAt)
                .Select(l => new { l.Id, l.ProfileId, l.Kind, l.Url }).ToListAsync());
        });

        // Phone numbers are only revealed to fellow members of the same church, and every reveal is logged.
        app.MapPost("/api/directory/{id:guid}/contact", async (Guid id, ClaimsPrincipal user, AppDbContext db, AccessRules access) =>
        {
            var me = await access.ProfileAsync(user.UserId());
            var target = await db.Profiles.SingleOrDefaultAsync(p => p.Id == id);
            if (me is null || target is null || !AccessRules.CanSeeField(target, "contact", me))
                return Results.Ok(new { phone = (string?)null });
            db.ContactLogs.Add(new ContactLog { CommunityId = me.CommunityId, ViewerId = me.Id, ProfileId = target.Id });
            await db.SaveChangesAsync();
            return Results.Ok(new { phone = target.Phone });
        }).RequireAuthorization();

        // Units open to applications, optionally for one church (?church={slug}).
        app.MapGet("/api/application-units", async (string? church, AppDbContext db, Billing billing) =>
        {
            var publicChurches = await billing.PublicCommunityIdsAsync();
            var onlyChurch = await ChurchIdAsync(db, church);
            if (church is not null && onlyChurch is null) return Results.Ok(Array.Empty<object>());
            return Results.Ok(await (
                from u in db.Units
                join c in db.Communities on u.CommunityId equals c.Id
                where u.Kind == UnitKinds.Unit && publicChurches.Contains(u.CommunityId)
                    && (onlyChurch == null || u.CommunityId == onlyChurch)
                orderby c.Name, u.Name
                select new { u.Id, u.CommunityId, community_name = c.Name, community_slug = c.Slug, u.Name }).ToListAsync());
        });
    }

    private static async Task<Guid?> ChurchIdAsync(AppDbContext db, string? slug)
    {
        if (string.IsNullOrWhiteSpace(slug)) return null;
        var normalized = ChurchEndpoints.NormalizeSlug(slug);
        return await db.Communities.Where(c => c.Slug == normalized).Select(c => (Guid?)c.Id).SingleOrDefaultAsync();
    }

    private static readonly HashSet<string> Titles = new(StringComparer.OrdinalIgnoreCase)
    {
        "mr", "mrs", "ms", "miss", "dr", "prof", "engr", "barr", "arc", "pastor", "pst", "rev", "revd", "deacon",
        "deaconess", "elder", "bro", "brother", "sis", "sister", "chief", "apostle", "bishop", "evang", "evangelist", "minister",
    };

    /// <summary>"Victor Lawani" -> "Victor L."; "Dr. Bassey Emmanuel" -> "Dr. Bassey E."; a single name is kept as it is.</summary>
    public static string PublicName(string fullName)
    {
        var parts = fullName.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        var prefix = new List<string>();
        while (parts.Count > 1 && Titles.Contains(parts[0].TrimEnd('.')))
        {
            prefix.Add(parts[0]);
            parts.RemoveAt(0);
        }
        if (parts.Count == 0) return string.Join(' ', prefix);
        var name = parts.Count == 1 ? parts[0] : $"{parts[0]} {char.ToUpperInvariant(parts[^1][0])}.";
        return string.Join(' ', prefix.Append(name));
    }
}
