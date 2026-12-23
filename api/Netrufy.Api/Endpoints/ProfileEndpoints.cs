using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Netrufy.Api.Auth;
using Netrufy.Api.Data;
using Netrufy.Api.Services;

namespace Netrufy.Api.Endpoints;

/// <summary>Self-service profile editing (old policies profiles_self_update and links_owner_write).</summary>
public static class ProfileEndpoints
{
    public record ProfileUpdate(
        string? FullName, string? Headline, string? Bio, List<string>? Skills, List<string>? Services,
        string? Location, bool OpenToWork, bool PublicListing, Dictionary<string, string>? Visibility);

    public record LinkRequest(string? Kind, string? Url);

    public static void MapProfileEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/profile").RequireAuthorization();

        // Role, community and phone are deliberately not editable here.
        group.MapPut("/", async (ProfileUpdate body, ClaimsPrincipal user, AppDbContext db, AccessRules access, FileUrls urls) =>
        {
            var me = await access.ProfileAsync(user.UserId());
            if (me is null) return Api.NoProfile();

            var fullName = Tokens.Clip(body.FullName, 120);
            if (fullName.Length < 2) return Api.Error("Enter your full name.");
            var visibility = new Dictionary<string, string>(me.Visibility);
            foreach (var (field, level) in body.Visibility ?? [])
            {
                if (!VisibilityLevels.Fields.Contains(field) || !VisibilityLevels.All.Contains(level))
                    return Api.Error($"Invalid visibility setting for {field}.");
                visibility[field] = level;
            }

            me.FullName = fullName;
            me.Headline = NullIfEmpty(Tokens.Clip(body.Headline, 200));
            me.Bio = NullIfEmpty(Tokens.Clip(body.Bio, 2000));
            me.Skills = Tokens.CleanList(body.Skills, 30);
            me.Services = Tokens.CleanList(body.Services, 30);
            me.Location = NullIfEmpty(Tokens.Clip(body.Location, 120));
            me.OpenToWork = body.OpenToWork;
            me.PublicListing = body.PublicListing;
            me.Visibility = visibility;
            me.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
            return Results.Ok(MyProfileDto.From(me, urls));
        });

        group.MapPost("/photo", async (HttpRequest request, ClaimsPrincipal user, AppDbContext db, AccessRules access,
            IFileStore files, FileUrls urls) =>
        {
            var me = await access.ProfileAsync(user.UserId());
            if (me is null) return Api.NoProfile();
            // Member photos are publicly reachable, so only members who chose a public photo may upload one.
            if (!me.PublicListing || me.VisibilityOf("photo") != VisibilityLevels.Public)
                return Api.Error("Enable public listing and set Photo visibility to Anyone before uploading. Profile photos are publicly accessible.", StatusCodes.Status403Forbidden);
            if (!request.HasFormContentType) return Api.Error("Upload a photo file.");

            var form = await request.ReadFormAsync();
            var (bytes, error) = await Images.ReadPhotoAsync(form.Files["file"]);
            if (bytes is null) return Api.Error(error!);

            var path = $"{me.Id}/profile.jpg";
            await files.SaveAsync(Buckets.MemberPhotos, path, bytes);
            me.PhotoUrl = $"{FileUrls.MemberPhotoPath(path)}?v={DateTimeOffset.UtcNow.ToUnixTimeSeconds()}";
            me.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
            return Results.Ok(new { photo_url = urls.Absolute(me.PhotoUrl) });
        }).DisableAntiforgery();

        group.MapGet("/links", async (ClaimsPrincipal user, AppDbContext db) =>
        {
            var userId = user.UserId();
            return Results.Ok(await db.ProfileLinks.Where(l => l.ProfileId == userId).OrderBy(l => l.CreatedAt)
                .Select(l => new { l.Id, l.Kind, l.Url }).ToListAsync());
        });

        group.MapPost("/links", async (LinkRequest body, ClaimsPrincipal user, AppDbContext db, AccessRules access) =>
        {
            var me = await access.ProfileAsync(user.UserId());
            if (me is null) return Api.NoProfile();
            var url = (body.Url ?? "").Trim();
            if (!ProfileLink.Kinds.Contains(body.Kind ?? "")) return Api.Error("Choose a link type.");
            if (url.Length > 500 || !Uri.TryCreate(url, UriKind.Absolute, out var parsed) || (parsed.Scheme != "http" && parsed.Scheme != "https"))
                return Api.Error("Use a valid http or https link (maximum 500 characters).");
            if (await db.ProfileLinks.CountAsync(l => l.ProfileId == me.Id) >= 20) return Api.Error("You can add up to 20 links.");

            var link = new ProfileLink { ProfileId = me.Id, CommunityId = me.CommunityId, Kind = body.Kind!, Url = url };
            db.ProfileLinks.Add(link);
            await db.SaveChangesAsync();
            return Results.Ok(new { link.Id, link.Kind, link.Url });
        });

        group.MapDelete("/links/{id:guid}", async (Guid id, ClaimsPrincipal user, AppDbContext db) =>
        {
            var userId = user.UserId();
            await db.ProfileLinks.Where(l => l.Id == id && l.ProfileId == userId).ExecuteDeleteAsync();
            return Api.Ok();
        });
    }

    private static string? NullIfEmpty(string value) => value.Length == 0 ? null : value;
}
