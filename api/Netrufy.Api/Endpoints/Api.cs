using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Netrufy.Api.Data;
using Netrufy.Api.Services;

namespace Netrufy.Api.Endpoints;

public static class Api
{
    /// <summary>Errors are always { "error": "..." }, which the Angular ApiService shows to the user.</summary>
    public static IResult Error(string message, int status = StatusCodes.Status400BadRequest) =>
        Results.Json(new { error = message }, statusCode: status);

    public static IResult Ok() => Results.Ok(new { ok = true });

    public static IResult NoProfile() =>
        Error("Your account is not linked to a member profile.", StatusCodes.Status403Forbidden);

    public static bool IsUniqueViolation(DbUpdateException error) =>
        error.InnerException is SqlException { Number: 2601 or 2627 };

    public static bool IsEmail(string value) =>
        value.Length <= 320 && System.Text.RegularExpressions.Regex.IsMatch(value, @"^[^\s@]+@[^\s@]+\.[^\s@]+$");

    /// <summary>Only allow in-app paths such as /invite/abc, never another site.</summary>
    public static string? SafeNext(string? next) =>
        !string.IsNullOrEmpty(next) && next.StartsWith('/') && !next.StartsWith("//") && !next.StartsWith("/\\") ? next : null;
}

public record MyProfileDto(
    Guid Id, Guid CommunityId, string Role, bool PublicListing, string? PhotoUrl, string FullName, string Phone,
    string? Headline, string? Bio, List<string> Skills, List<string> Services, string? Location, bool OpenToWork,
    Dictionary<string, string> Visibility)
{
    public static MyProfileDto From(Profile p, FileUrls urls) => new(
        p.Id, p.CommunityId, p.Role, p.PublicListing, urls.Absolute(p.PhotoUrl), p.FullName, p.Phone,
        p.Headline, p.Bio, p.Skills, p.Services, p.Location, p.OpenToWork, p.Visibility);
}
