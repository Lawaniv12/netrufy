using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Netrufy.Api.Auth;
using Netrufy.Api.Data;
using Netrufy.Api.Services;

namespace Netrufy.Api.Endpoints;

public static class AuthEndpoints
{
    public record RegisterRequest(string? Email, string? Password, string? FullName, string? Phone, string? Next);
    public record LoginRequest(string? Email, string? Password);
    public record TokenRequest(string? RefreshToken);
    public record EmailLinkRequest(Guid UserId, string? Token);
    public record ForgotPasswordRequest(string? Email);
    public record ResetPasswordRequest(Guid UserId, string? Token, string? Password);

    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/auth").RequireRateLimiting("auth");

        group.MapPost("/register", async (RegisterRequest body, UserManager<AppUser> users, TokenService tokens,
            IEmailSender email, IOptions<AppSettings> settings) =>
        {
            var address = (body.Email ?? "").Trim().ToLowerInvariant();
            if (!Api.IsEmail(address)) return Api.Error("Enter a valid email address.");
            if ((body.Password ?? "").Length is < 8 or > 128) return Api.Error("Choose a password with at least 8 characters.");
            if (await users.FindByEmailAsync(address) is not null)
                return Api.Error("An account already exists for this email. Sign in to continue with your invite.", StatusCodes.Status409Conflict);

            var requireConfirmation = settings.Value.RequireConfirmedEmail;
            var user = new AppUser
            {
                Id = Guid.NewGuid(),
                UserName = address,
                Email = address,
                EmailConfirmed = !requireConfirmation,
                SignupFullName = Tokens.Clip(body.FullName, 120),
                SignupPhone = Tokens.Clip(body.Phone, 20),
            };
            var created = await users.CreateAsync(user, body.Password!);
            if (!created.Succeeded) return Api.Error(created.Errors.First().Description);

            if (!requireConfirmation) return Results.Ok(new { session = await tokens.IssueAsync(user), confirmation_required = false });

            var token = Encode(await users.GenerateEmailConfirmationTokenAsync(user));
            var link = CallbackLink(settings.Value, "confirm", user.Id, token, Api.SafeNext(body.Next));
            await email.SendAsync(address, "Confirm your Netrufy account",
                $"Welcome to Netrufy.\n\nConfirm your email address to finish creating your account:\n{link}\n\nIf you did not sign up, ignore this email.");
            return Results.Ok(new { session = (AuthSession?)null, confirmation_required = true });
        });

        group.MapPost("/confirm-email", async (EmailLinkRequest body, UserManager<AppUser> users, TokenService tokens) =>
        {
            var user = await users.FindByIdAsync(body.UserId.ToString());
            if (user is null || Decode(body.Token) is not { } token)
                return Api.Error("This link is invalid or has expired. Request a new one and try again.");
            // Always verify the token: it is what proves the caller owns this inbox, even for confirmed accounts.
            var result = await users.ConfirmEmailAsync(user, token);
            if (!result.Succeeded) return Api.Error("This link is invalid or has expired. Request a new one and try again.");
            // Rotating the stamp makes the link single-use, like the old Supabase magic links.
            await users.UpdateSecurityStampAsync(user);
            return Results.Ok(await tokens.IssueAsync(user));
        });

        group.MapPost("/login", async (LoginRequest body, UserManager<AppUser> users, TokenService tokens, IOptions<AppSettings> settings) =>
        {
            const string invalid = "Invalid login credentials";
            var user = await users.FindByEmailAsync((body.Email ?? "").Trim().ToLowerInvariant());
            if (user is null) return Api.Error(invalid);
            if (await users.IsLockedOutAsync(user))
                return Api.Error("Too many failed attempts. Try again in a few minutes or reset your password.", StatusCodes.Status429TooManyRequests);
            if (!await users.CheckPasswordAsync(user, body.Password ?? ""))
            {
                await users.AccessFailedAsync(user);
                return Api.Error(invalid);
            }
            if (settings.Value.RequireConfirmedEmail && !user.EmailConfirmed)
                return Api.Error("Email not confirmed. Open the confirmation link we emailed you, or reset your password to confirm it.", StatusCodes.Status403Forbidden);
            await users.ResetAccessFailedCountAsync(user);
            return Results.Ok(await tokens.IssueAsync(user));
        });

        group.MapPost("/refresh", async (TokenRequest body, TokenService tokens) =>
            string.IsNullOrEmpty(body.RefreshToken) || await tokens.RefreshAsync(body.RefreshToken) is not { } session
                ? Api.Error("Your session has expired. Sign in again.", StatusCodes.Status401Unauthorized)
                : Results.Ok(session));

        group.MapPost("/logout", async (TokenRequest body, TokenService tokens) =>
        {
            if (!string.IsNullOrEmpty(body.RefreshToken)) await tokens.RevokeAsync(body.RefreshToken);
            return Api.Ok();
        });

        group.MapPost("/forgot-password", async (ForgotPasswordRequest body, UserManager<AppUser> users,
            IEmailSender email, IOptions<AppSettings> settings) =>
        {
            var user = await users.FindByEmailAsync((body.Email ?? "").Trim().ToLowerInvariant());
            // Same answer whether or not the account exists, so this cannot be used to discover accounts.
            if (user?.Email is null) return Api.Ok();
            var token = Encode(await users.GeneratePasswordResetTokenAsync(user));
            var link = CallbackLink(settings.Value, "reset", user.Id, token, null);
            await email.SendAsync(user.Email, "Reset your Netrufy password",
                $"Someone asked to reset the password for your Netrufy account.\n\nChoose a new password here (the link expires in 24 hours):\n{link}\n\nIf this wasn't you, ignore this email.");
            return Api.Ok();
        });

        group.MapPost("/reset-password", async (ResetPasswordRequest body, UserManager<AppUser> users, TokenService tokens) =>
        {
            if ((body.Password ?? "").Length is < 8 or > 128) return Api.Error("Choose a password with at least 8 characters.");
            var user = await users.FindByIdAsync(body.UserId.ToString());
            if (user is null || Decode(body.Token) is not { } token)
                return Api.Error("This link is invalid or has expired. Request a new one and try again.");
            var result = await users.ResetPasswordAsync(user, token, body.Password!);
            if (!result.Succeeded)
            {
                var invalidToken = result.Errors.Any(e => e.Code == "InvalidToken");
                return Api.Error(invalidToken ? "This link is invalid or has expired. Request a new one and try again." : result.Errors.First().Description);
            }
            // The reset link proves the person owns the inbox.
            if (!user.EmailConfirmed)
            {
                user.EmailConfirmed = true;
                await users.UpdateAsync(user);
            }
            await users.SetLockoutEndDateAsync(user, null);
            await users.ResetAccessFailedCountAsync(user);
            await tokens.RevokeAllAsync(user.Id);
            return Results.Ok(await tokens.IssueAsync(user));
        });

        app.MapGet("/api/auth/me", async (ClaimsPrincipal principal, UserManager<AppUser> users, AccessRules access, FileUrls urls,
            Billing billing, AppDbContext db) =>
        {
            var user = await users.FindByIdAsync(principal.UserId().ToString());
            if (user is null) return Api.Error("Your session has expired. Sign in again.", StatusCodes.Status401Unauthorized);
            var profile = await access.ProfileAsync(user.Id);
            var church = profile is null ? null : await db.Communities.AsNoTracking().Where(c => c.Id == profile.CommunityId)
                .Select(c => new { c.Id, c.Name, c.Slug, setup_completed = c.SetupCompletedAt != null }).SingleOrDefaultAsync();
            return Results.Ok(new
            {
                user = new { id = user.Id, email = user.Email, full_name = user.SignupFullName, phone = user.SignupPhone },
                profile = profile is null ? null : MyProfileDto.From(profile, urls),
                can_access_unit_admin = profile is not null && await access.CanAccessUnitAdminAsync(profile),
                subscription = profile is null ? null : await billing.SummaryAsync(profile.CommunityId),
                community = church,
            });
        }).RequireAuthorization();

        // The plan catalog, for pricing and upgrade screens. Public.
        app.MapGet("/api/plans", () => Results.Ok(new
        {
            plans = Plans.All,
            trial_plan = Plans.TrialPlan,
            trial_days = (int)Plans.TrialLength.TotalDays,
            grace_days = (int)Plans.GracePeriod.TotalDays,
        }));
    }

    internal static string CallbackLink(AppSettings settings, string flow, Guid userId, string token, string? next)
    {
        var url = $"{settings.BaseUrl.TrimEnd('/')}/auth/callback?flow={flow}&uid={userId}&token={Uri.EscapeDataString(token)}";
        return next is null ? url : $"{url}&next={Uri.EscapeDataString(next)}";
    }

    internal static string Encode(string token) => WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));

    private static string? Decode(string? token)
    {
        if (string.IsNullOrEmpty(token)) return null;
        try { return Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(token)); }
        catch (FormatException) { return null; }
    }
}
