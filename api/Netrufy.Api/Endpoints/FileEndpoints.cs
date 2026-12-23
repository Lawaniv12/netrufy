using Microsoft.EntityFrameworkCore;
using Netrufy.Api.Data;
using Netrufy.Api.Services;

namespace Netrufy.Api.Endpoints;

public static class FileEndpoints
{
    public static void MapFileEndpoints(this IEndpointRouteBuilder app)
    {
        // Member photos are public, like the old public "member-photos" bucket.
        app.MapGet("/api/files/member-photos/{**path}", async (string path, IFileStore files, HttpResponse response) =>
        {
            if (!LocalFileStore.IsSafePath(path)) return Results.NotFound();
            var bytes = await files.ReadAsync(Buckets.MemberPhotos, path);
            if (bytes is null || Images.DetectContentType(bytes) is not { } contentType) return Results.NotFound();
            response.Headers.CacheControl = "public, max-age=300";
            response.Headers.XContentTypeOptions = "nosniff";
            return Results.Bytes(bytes, contentType);
        });

        // Applicant photos are private: the link must carry an unexpired signature from the unit-admin endpoint.
        app.MapGet("/api/files/applications/{id:guid}", async (Guid id, long exp, string? sig, FileUrls urls,
            AppDbContext db, IFileStore files, HttpResponse response) =>
        {
            if (!urls.VerifyApplicationPhoto(id, exp, sig)) return Results.NotFound();
            var path = await db.MembershipApplications.Where(a => a.Id == id).Select(a => a.PhotoPath).SingleOrDefaultAsync();
            if (path is null) return Results.NotFound();
            var bytes = await files.ReadAsync(Buckets.Applications, path);
            if (bytes is null || Images.DetectContentType(bytes) is not { } contentType) return Results.NotFound();
            response.Headers.CacheControl = "private, max-age=300";
            response.Headers.XContentTypeOptions = "nosniff";
            return Results.Bytes(bytes, contentType);
        });
    }
}
