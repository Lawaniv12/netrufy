using Microsoft.EntityFrameworkCore;
using Netrufy.Api.Data;
using Netrufy.Api.Services;

namespace Netrufy.Api.Endpoints;

/// <summary>
/// The public, account-free guarantor page (old guarantor-status, guarantor-send-otp and guarantor-submit functions).
/// The link token and the SMS code are the only credentials.
/// </summary>
public static class GuarantorEndpoints
{
    public record TokenRequest(string? Token);
    public record SubmitRequest(string? Token, string? Code, string? Relationship, int? YearsKnown, string? Statement);

    private static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan OtpLifetime = TimeSpan.FromMinutes(10);
    private const int MaxSends = 5;
    private const int MaxAttempts = 5;

    public static void MapGuarantorEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/guarantor").RequireRateLimiting("public");

        group.MapPost("/status", async (TokenRequest body, AppDbContext db) =>
        {
            if ((body.Token ?? "").Length < 20) return Api.Error("invalid");
            var attestation = await FindPendingAsync(db, body.Token!);
            if (attestation is null) return Api.Error("invalid", StatusCodes.Status404NotFound);
            var memberName = await db.Profiles.Where(p => p.Id == attestation.ProfileId).Select(p => p.FullName).SingleOrDefaultAsync();
            return Results.Ok(new { member_name = memberName ?? "this member", guarantor_name = attestation.GuarantorName });
        });

        group.MapPost("/send-otp", async (TokenRequest body, AppDbContext db, ISmsSender sms, ILoggerFactory logs, Billing billing) =>
        {
            if (string.IsNullOrEmpty(body.Token)) return Api.Error("invalid");
            var attestation = await FindPendingAsync(db, body.Token);
            if (attestation is null) return Api.Error("invalid", StatusCodes.Status404NotFound);
            // The guarantor page shows its own messages for these codes; "limit" covers the church's SMS allowance too.
            if (await billing.CheckSmsAsync(attestation.CommunityId) is not null) return Api.Error("limit", StatusCodes.Status429TooManyRequests);
            if (attestation.OtpSendCount >= MaxSends) return Api.Error("limit", StatusCodes.Status429TooManyRequests);
            if (attestation.OtpSentAt is { } sent && DateTimeOffset.UtcNow - sent < Cooldown) return Api.Error("wait", StatusCodes.Status429TooManyRequests);

            var code = Tokens.NewOtp();
            attestation.OtpHash = Tokens.Sha256(code);
            attestation.OtpSentAt = DateTimeOffset.UtcNow;
            attestation.OtpExpiresAt = DateTimeOffset.UtcNow.Add(OtpLifetime);
            attestation.OtpAttempts = 0;
            attestation.OtpSendCount += 1;
            await db.SaveChangesAsync();
            try
            {
                await sms.SendAsync(attestation.GuarantorPhone, $"Your verification code is {code}. It expires in 10 minutes.");
            }
            catch (Exception error)
            {
                logs.CreateLogger("Guarantor").LogError(error, "Could not send guarantor code");
                return Api.Error("invalid", StatusCodes.Status502BadGateway);
            }
            billing.RecordSms(attestation.CommunityId, "guarantor_code");
            await db.SaveChangesAsync();
            return Api.Ok();
        });

        group.MapPost("/submit", async (SubmitRequest body, AppDbContext db) =>
        {
            var code = body.Code ?? "";
            var relationship = Tokens.Clip(body.Relationship, 80);
            var statement = Tokens.Clip(body.Statement, 600);
            if (code.Length != 6 || !code.All(char.IsAsciiDigit)) return Api.Error("code");
            if (relationship.Length < 2 || body.YearsKnown is not (>= 0 and <= 80) || statement.Length < 20) return Api.Error("form");

            var attestation = await FindPendingAsync(db, body.Token ?? "");
            if (attestation?.OtpHash is null || attestation.OtpExpiresAt is null) return Api.Error("code");
            if (attestation.OtpAttempts >= MaxAttempts || attestation.OtpExpiresAt < DateTimeOffset.UtcNow) return Api.Error("code");

            if (!Tokens.SafeEqual(Tokens.Sha256(code), attestation.OtpHash))
            {
                attestation.OtpAttempts += 1;
                await db.SaveChangesAsync();
                return Api.Error("code");
            }

            // Only succeeds while still pending, so a double submit cannot verify twice.
            var verified = await db.Attestations
                .Where(a => a.Id == attestation.Id && a.Status == AttestationStatuses.Pending)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(a => a.Status, AttestationStatuses.Verified)
                    .SetProperty(a => a.VerifiedAt, DateTimeOffset.UtcNow)
                    .SetProperty(a => a.Relationship, relationship)
                    .SetProperty(a => a.YearsKnown, body.YearsKnown)
                    .SetProperty(a => a.Statement, statement)
                    .SetProperty(a => a.TokenHash, (string?)null)
                    .SetProperty(a => a.OtpHash, (string?)null));
            if (verified > 0)
            {
                db.Audit(attestation.CommunityId, $"guarantor:{attestation.Id}", "attestation.verified", "attestations", attestation.Id);
                await db.SaveChangesAsync();
            }
            return Api.Ok();
        });
    }

    private static Task<Attestation?> FindPendingAsync(AppDbContext db, string token)
    {
        var hash = Tokens.Sha256(token);
        var now = DateTimeOffset.UtcNow;
        return db.Attestations.SingleOrDefaultAsync(a => a.TokenHash == hash && a.Status == AttestationStatuses.Pending && a.TokenExpiresAt > now);
    }
}
