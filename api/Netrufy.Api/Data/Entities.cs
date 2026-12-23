using Microsoft.AspNetCore.Identity;

namespace Netrufy.Api.Data;

// String values match the old Postgres enums, so the Angular app and any migrated data keep working.
public static class Roles
{
    public const string PlatformAdmin = "platform_admin";
    public const string CommunityAdmin = "community_admin";
    public const string Member = "member";
    public const string Viewer = "viewer";

    public static bool IsAdmin(string? role) => role is CommunityAdmin or PlatformAdmin;
}

public static class UnitKinds
{
    public const string Unit = "unit";
    public const string HomeCell = "home_cell";
}

public static class UnitRoles
{
    public const string Member = "member";
    public const string Leader = "leader";
}

public static class MembershipStatuses
{
    public const string Pending = "pending";
    public const string Verified = "verified";
    public const string Rejected = "rejected";
}

public static class ApplicationStatuses
{
    public const string Pending = "pending";
    public const string Approved = "approved";
    public const string Rejected = "rejected";
}

public static class AttestationStatuses
{
    public const string Pending = "pending";
    public const string Verified = "verified";
    public const string Revoked = "revoked";
    public const string Expired = "expired";
}

public static class ReviewStatuses
{
    public const string Pending = "pending";
    public const string Approved = "approved";
    public const string Rejected = "rejected";
}

public static class ReferenceStatuses
{
    public const string Pending = "pending";
    public const string Accepted = "accepted";
    public const string Declined = "declined";
}

public static class ConversationStatuses
{
    public const string Pending = "pending";
    public const string Accepted = "accepted";
    public const string Declined = "declined";
    public const string Cancelled = "cancelled";
}

public static class VisibilityLevels
{
    public const string Private = "private";
    public const string Community = "community";
    public const string Viewers = "viewers";
    public const string Public = "public";

    public static readonly HashSet<string> All = [Private, Community, Viewers, Public];
    public static readonly HashSet<string> Fields =
        ["listed", "photo", "headline", "bio", "skills", "services", "location", "units", "links", "cv", "trust", "contact"];

    public static Dictionary<string, string> Defaults() => new()
    {
        ["listed"] = Community, ["headline"] = Community, ["bio"] = Community, ["skills"] = Community,
        ["services"] = Community, ["location"] = Community, ["units"] = Community, ["links"] = Community,
        ["cv"] = Private, ["trust"] = Viewers, ["contact"] = Community,
    };

    public static Dictionary<string, string> PublicListingDefaults() => new()
    {
        ["listed"] = Public, ["headline"] = Public, ["bio"] = Public, ["skills"] = Public, ["services"] = Public,
        ["location"] = Public, ["units"] = Public, ["links"] = Public, ["photo"] = Public,
        ["contact"] = Private, ["trust"] = Private, ["cv"] = Private,
    };
}

public static class SubscriptionStatuses
{
    /// <summary>Free trial; access ends at <see cref="Subscription.AccessEndsAt"/>.</summary>
    public const string Trialing = "trialing";
    /// <summary>Paid; access runs to the end of the paid period.</summary>
    public const string Active = "active";
    /// <summary>Paid but will not renew; access runs to the end of the paid period.</summary>
    public const string Cancelled = "cancelled";
    /// <summary>Free of charge, granted by the platform owner. Never expires unless an end date is set.</summary>
    public const string Comped = "comped";

    public static readonly HashSet<string> All = [Trialing, Active, Cancelled, Comped];
}

/// <summary>
/// One per church (community): which plan it is on and until when it has access.
/// The access state (trial, grace, read-only …) is worked out from these dates; see Services/Billing.cs.
/// </summary>
public class Subscription
{
    public Guid CommunityId { get; set; }
    public string PlanCode { get; set; } = "";
    public string Status { get; set; } = SubscriptionStatuses.Trialing;
    /// <summary>End of the trial or of the paid period. Null means no end (comped).</summary>
    public DateTimeOffset? AccessEndsAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>One row per SMS sent, so each church's monthly SMS allowance can be enforced.</summary>
public class SmsLog
{
    public long Id { get; set; }
    public Guid CommunityId { get; set; }
    public string Purpose { get; set; } = "";
    public DateTimeOffset SentAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>Login account. Community data lives on <see cref="Profile"/>, which shares this Id.</summary>
public class AppUser : IdentityUser<Guid>
{
    /// <summary>Name and phone typed at sign-up, used when the invite is redeemed.</summary>
    public string? SignupFullName { get; set; }
    public string? SignupPhone { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class RefreshToken
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public string TokenHash { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? RevokedAt { get; set; }
}

public class Community
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Type { get; set; } = "church";
    public string Slug { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>When the admin finished the setup steps after signing up. Null while setup is still in progress.</summary>
    public DateTimeOffset? SetupCompletedAt { get; set; }
}

public class Unit
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CommunityId { get; set; }
    public string Name { get; set; } = "";
    public string Kind { get; set; } = UnitKinds.Unit;
}

public class Profile
{
    /// <summary>Same value as <see cref="AppUser.Id"/>.</summary>
    public Guid Id { get; set; }
    public Guid CommunityId { get; set; }
    public string Role { get; set; } = Roles.Member;
    public string FullName { get; set; } = "";
    /// <summary>E.164 digits without '+', e.g. 2348012345678.</summary>
    public string Phone { get; set; } = "";
    public string? Headline { get; set; }
    public string? Bio { get; set; }
    public List<string> Skills { get; set; } = [];
    public List<string> Services { get; set; } = [];
    public string? Location { get; set; }
    public bool OpenToWork { get; set; }
    public Dictionary<string, string> Visibility { get; set; } = VisibilityLevels.Defaults();
    public bool PublicListing { get; set; }
    public string? PhotoUrl { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public string VisibilityOf(string field) =>
        Visibility.TryGetValue(field, out var level) && !string.IsNullOrEmpty(level) ? level : VisibilityLevels.Community;
}

public class Membership
{
    public Guid ProfileId { get; set; }
    public Guid UnitId { get; set; }
    public Guid CommunityId { get; set; }
    public string UnitRole { get; set; } = UnitRoles.Member;
    public DateOnly? Since { get; set; }
    public string Status { get; set; } = MembershipStatuses.Pending;
    public Guid? VerifiedBy { get; set; }
    public DateTimeOffset? VerifiedAt { get; set; }
    public DateTimeOffset? JoinedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Mirrors the old stamp_membership_verification trigger.</summary>
    public void SetStatus(string status, Guid actor)
    {
        if (status == MembershipStatuses.Verified && Status != MembershipStatuses.Verified)
        {
            VerifiedBy = actor;
            VerifiedAt = DateTimeOffset.UtcNow;
        }
        else if (status != MembershipStatuses.Verified)
        {
            VerifiedBy = null;
            VerifiedAt = null;
        }
        Status = status;
    }
}

public class ProfileLink
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProfileId { get; set; }
    public Guid CommunityId { get; set; }
    public string Kind { get; set; } = "other";
    public string Url { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public static readonly HashSet<string> Kinds = ["portfolio", "linkedin", "github", "website", "other"];
}

public class Document
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProfileId { get; set; }
    public Guid CommunityId { get; set; }
    public string Kind { get; set; } = "other";
    public string StoragePath { get; set; } = "";
    public string FileName { get; set; } = "";
    public int? SizeBytes { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>Guarantors have no account. They act through a single-use link plus a phone OTP.</summary>
public class Attestation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProfileId { get; set; }
    public Guid CommunityId { get; set; }
    public string GuarantorName { get; set; } = "";
    public string GuarantorPhone { get; set; } = "";
    public Guid? GuarantorUserId { get; set; }
    public string? Relationship { get; set; }
    public int? YearsKnown { get; set; }
    public string? Statement { get; set; }
    public string Status { get; set; } = AttestationStatuses.Pending;
    public string? TokenHash { get; set; }
    public DateTimeOffset TokenExpiresAt { get; set; }
    public string? OtpHash { get; set; }
    public DateTimeOffset? OtpSentAt { get; set; }
    public DateTimeOffset? OtpExpiresAt { get; set; }
    public int OtpAttempts { get; set; }
    public int OtpSendCount { get; set; }
    public DateTimeOffset? VerifiedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class Testimonial
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProfileId { get; set; }
    public Guid CommunityId { get; set; }
    public Guid AuthorId { get; set; }
    public string? Body { get; set; }
    public string? ImagePath { get; set; }
    public string Status { get; set; } = ReviewStatuses.Pending;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class Invite
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CommunityId { get; set; }
    public Guid? UnitId { get; set; }
    public string Role { get; set; } = Roles.Member;
    /// <summary>Leader for a unit-head invite: redeeming it makes the person a verified leader of <see cref="UnitId"/>.</summary>
    public string UnitRole { get; set; } = UnitRoles.Member;
    public string TokenHash { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? UsedAt { get; set; }
    public Guid? UsedBy { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string? InviteeEmail { get; set; }
    public string? InviteeName { get; set; }
    public string? InviteePhone { get; set; }
    public string? InviteePhotoUrl { get; set; }
    public bool InviteePublicListing { get; set; }
    public Guid? ApplicationId { get; set; }
}

public class ContactLog
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CommunityId { get; set; }
    public Guid ViewerId { get; set; }
    public Guid ProfileId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class AuditLog
{
    public long Id { get; set; }
    public Guid? CommunityId { get; set; }
    public string? Actor { get; set; }
    public string Action { get; set; } = "";
    public string? Entity { get; set; }
    public Guid? EntityId { get; set; }
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
}

public class MembershipApplication
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CommunityId { get; set; }
    public Guid UnitId { get; set; }
    public string FullName { get; set; } = "";
    public string Email { get; set; } = "";
    public string Phone { get; set; } = "";
    public string? Headline { get; set; }
    public string? Bio { get; set; }
    public List<string> Skills { get; set; } = [];
    public List<string> Services { get; set; } = [];
    public bool WantsPublicListing { get; set; }
    public string PhotoPath { get; set; } = "";
    public string Status { get; set; } = ApplicationStatuses.Pending;
    public string? ReviewNote { get; set; }
    public Guid? ReviewedBy { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class MemberReference
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CommunityId { get; set; }
    public Guid RequesterId { get; set; }
    public Guid RecipientId { get; set; }
    public string Status { get; set; } = ReferenceStatuses.Pending;
    public string? Relationship { get; set; }
    public int? YearsKnown { get; set; }
    public string? Statement { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? RespondedAt { get; set; }
}

public class DirectConversation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CommunityId { get; set; }
    public Guid RequesterId { get; set; }
    public Guid RecipientId { get; set; }
    public string Status { get; set; } = ConversationStatuses.Pending;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public bool Involves(Guid profileId) => RequesterId == profileId || RecipientId == profileId;
    public Guid Other(Guid profileId) => RequesterId == profileId ? RecipientId : RequesterId;
}

public class DirectMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ConversationId { get; set; }
    public Guid SenderId { get; set; }
    public string Body { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class DirectConversationRead
{
    public Guid ConversationId { get; set; }
    public Guid ProfileId { get; set; }
    public DateTimeOffset LastReadAt { get; set; } = DateTimeOffset.UtcNow;
}

public class DirectMessageBlock
{
    public Guid CommunityId { get; set; }
    public Guid BlockerId { get; set; }
    public Guid BlockedId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class DirectMessageReport
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ConversationId { get; set; }
    public Guid ReporterId { get; set; }
    public Guid? MessageId { get; set; }
    public string Reason { get; set; } = "other";
    public string? Details { get; set; }
    public string Status { get; set; } = "open";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public static readonly HashSet<string> Reasons = ["spam", "harassment", "unsafe", "other"];
    public static readonly HashSet<string> Statuses = ["open", "reviewed", "actioned", "dismissed"];
}
