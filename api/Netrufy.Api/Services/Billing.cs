using Microsoft.EntityFrameworkCore;
using Netrufy.Api.Data;
using ApiResults = Netrufy.Api.Endpoints.Api;

namespace Netrufy.Api.Services;

/// <summary>A plan's limits and features. Null limits mean unlimited.</summary>
public record Plan(
    string Code, string Name, int? MaxUnits, int? MaxHomeCells, int? MaxMembers,
    bool Messaging, bool References, int? SmsPerMonth, int? MonthlyPriceNaira)
{
    /// <summary>Paying yearly costs 10 months.</summary>
    public int? AnnualPriceNaira => MonthlyPriceNaira * 10;
}

/// <summary>
/// The plan catalog: every limit and price lives here, so changing a plan is a one-line edit.
/// Plan codes are stored on <see cref="Subscription.PlanCode"/>, so never rename an existing code.
/// </summary>
public static class Plans
{
    public const string Starter = "starter";
    public const string Growth = "growth";
    public const string Church = "church";
    public const string MultiBranch = "multi_branch";

    public static readonly IReadOnlyList<Plan> All =
    [
        new(Starter, "Starter", MaxUnits: 3, MaxHomeCells: 5, MaxMembers: 150, Messaging: false, References: false, SmsPerMonth: 0, MonthlyPriceNaira: 15_000),
        new(Growth, "Growth", MaxUnits: 10, MaxHomeCells: 25, MaxMembers: 750, Messaging: true, References: true, SmsPerMonth: 100, MonthlyPriceNaira: 35_000),
        new(Church, "Church", MaxUnits: 30, MaxHomeCells: null, MaxMembers: 3_000, Messaging: true, References: true, SmsPerMonth: 500, MonthlyPriceNaira: 75_000),
        // Priced per church; SMS allowance agreed case by case.
        new(MultiBranch, "Multi-branch", MaxUnits: null, MaxHomeCells: null, MaxMembers: null, Messaging: true, References: true, SmsPerMonth: null, MonthlyPriceNaira: null),
    ];

    public static Plan? Find(string? code) => All.FirstOrDefault(p => p.Code == code);

    /// <summary>New churches try the Growth plan for 14 days, without a card.</summary>
    public const string TrialPlan = Growth;
    public static readonly TimeSpan TrialLength = TimeSpan.FromDays(14);
    /// <summary>After access ends, everything keeps working this long while the church sorts out payment.</summary>
    public static readonly TimeSpan GracePeriod = TimeSpan.FromDays(7);
    /// <summary>After the grace period, the church is read-only this long, then archived (hidden, data kept).</summary>
    public static readonly TimeSpan ReadOnlyPeriod = TimeSpan.FromDays(90);
}

public static class AccessStates
{
    public const string Trial = "trial";
    public const string Active = "active";
    public const string Grace = "grace";
    public const string ReadOnly = "read_only";
    public const string Archived = "archived";
}

/// <summary>What a church may do right now, worked out from its subscription and the current time.</summary>
public record Entitlement(Plan Plan, string State, string? Status, DateTimeOffset? AccessEndsAt, DateTimeOffset? GraceEndsAt, DateTimeOffset? ArchivesAt)
{
    /// <summary>Trial, active and grace churches work normally; read-only and archived ones cannot create anything.</summary>
    public bool CanWrite => State is AccessStates.Trial or AccessStates.Active or AccessStates.Grace;

    /// <summary>Only working churches appear on public pages (directory, application form).</summary>
    public bool IsPublic => CanWrite;

    public static Entitlement Evaluate(Subscription? subscription, DateTimeOffset now)
    {
        // Every church gets a subscription when it is created; a missing one is treated as lapsed, never as free.
        if (subscription is null) return new(Plans.Find(Plans.Starter)!, AccessStates.ReadOnly, null, null, null, null);

        var plan = Plans.Find(subscription.PlanCode) ?? Plans.Find(Plans.Starter)!;
        var working = subscription.Status == SubscriptionStatuses.Trialing ? AccessStates.Trial : AccessStates.Active;
        if (subscription.AccessEndsAt is not { } end) return new(plan, working, subscription.Status, null, null, null);

        var graceEnds = end + Plans.GracePeriod;
        var archives = graceEnds + Plans.ReadOnlyPeriod;
        var state = now < end ? working
            : now < graceEnds ? AccessStates.Grace
            : now < archives ? AccessStates.ReadOnly
            : AccessStates.Archived;
        return new(plan, state, subscription.Status, end, graceEnds, archives);
    }
}

public enum PlanFeature { Messaging, References }

/// <summary>
/// Enforces plans on the server. Each Require/Check method returns null when the action is allowed,
/// or the error result to send back. Endpoints call these before changing data.
/// </summary>
public class Billing(AppDbContext db)
{
    private const string ReadOnlyMessage =
        "Your church's Netrufy subscription has ended, so Netrufy is read-only. An administrator can renew the plan to make changes again.";

    public async Task<Entitlement> ForAsync(Guid communityId)
    {
        var subscription = await db.Subscriptions.AsNoTracking().SingleOrDefaultAsync(s => s.CommunityId == communityId);
        return Entitlement.Evaluate(subscription, DateTimeOffset.UtcNow);
    }

    /// <summary>Churches whose pages may be shown to the public.</summary>
    public async Task<HashSet<Guid>> PublicCommunityIdsAsync()
    {
        var now = DateTimeOffset.UtcNow;
        var subscriptions = await db.Subscriptions.AsNoTracking().ToListAsync();
        return subscriptions.Where(s => Entitlement.Evaluate(s, now).IsPublic).Select(s => s.CommunityId).ToHashSet();
    }

    public async Task<IResult?> RequireWritableAsync(Guid communityId) =>
        (await ForAsync(communityId)).CanWrite ? null : ApiResults.Error(ReadOnlyMessage, StatusCodes.Status402PaymentRequired);

    public async Task<IResult?> RequireFeatureAsync(Guid communityId, PlanFeature feature)
    {
        var entitlement = await ForAsync(communityId);
        if (!entitlement.CanWrite) return ApiResults.Error(ReadOnlyMessage, StatusCodes.Status402PaymentRequired);
        var (included, name) = feature switch
        {
            PlanFeature.Messaging => (entitlement.Plan.Messaging, "Member messaging"),
            _ => (entitlement.Plan.References, "References and guarantor checks"),
        };
        return included ? null : ApiResults.Error(
            $"{name} is not included in the {entitlement.Plan.Name} plan. An administrator can upgrade the plan to use it.",
            StatusCodes.Status403Forbidden);
    }

    /// <summary>Whether one more Unit (or Home Cell) fits the plan.</summary>
    public async Task<IResult?> CheckGroupLimitAsync(Guid communityId, string kind)
    {
        var entitlement = await ForAsync(communityId);
        if (!entitlement.CanWrite) return ApiResults.Error(ReadOnlyMessage, StatusCodes.Status402PaymentRequired);
        var homeCell = kind == UnitKinds.HomeCell;
        var limit = homeCell ? entitlement.Plan.MaxHomeCells : entitlement.Plan.MaxUnits;
        if (limit is null) return null;
        var used = await db.Units.CountAsync(u => u.CommunityId == communityId && u.Kind == kind);
        if (used < limit) return null;
        var noun = homeCell ? (limit == 1 ? "Home Cell" : "Home Cells") : (limit == 1 ? "Unit" : "Units");
        return ApiResults.Error(
            $"Your {entitlement.Plan.Name} plan allows {limit} {noun}, and all {limit} are in use. Upgrade the plan to add more.",
            StatusCodes.Status403Forbidden);
    }

    /// <summary>Whether one more member fits the plan.</summary>
    public async Task<IResult?> CheckMemberLimitAsync(Guid communityId)
    {
        var entitlement = await ForAsync(communityId);
        if (!entitlement.CanWrite) return ApiResults.Error(ReadOnlyMessage, StatusCodes.Status402PaymentRequired);
        if (entitlement.Plan.MaxMembers is not { } limit) return null;
        if (await db.Profiles.CountAsync(p => p.CommunityId == communityId) < limit) return null;
        return ApiResults.Error(
            $"This church has reached its {entitlement.Plan.Name} plan limit of {limit:N0} members. An administrator needs to upgrade the plan before more members can join.",
            StatusCodes.Status403Forbidden);
    }

    /// <summary>Whether the church may send one more SMS this month. Call <see cref="RecordSms"/> once it is sent.</summary>
    public async Task<IResult?> CheckSmsAsync(Guid communityId)
    {
        if (await RequireFeatureAsync(communityId, PlanFeature.References) is { } denied) return denied;
        var entitlement = await ForAsync(communityId);
        if (entitlement.Plan.SmsPerMonth is not { } allowance) return null;
        if (await SmsThisMonthAsync(communityId) < allowance) return null;
        return ApiResults.Error(
            $"Your church has used all {allowance} SMS messages included in its {entitlement.Plan.Name} plan this month. The allowance resets on the 1st.",
            StatusCodes.Status429TooManyRequests);
    }

    /// <summary>Adds an SMS to the church's monthly count. The caller saves changes.</summary>
    public void RecordSms(Guid communityId, string purpose) =>
        db.SmsLogs.Add(new SmsLog { CommunityId = communityId, Purpose = purpose });

    private Task<int> SmsThisMonthAsync(Guid communityId)
    {
        var now = DateTimeOffset.UtcNow;
        var monthStart = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero);
        return db.SmsLogs.CountAsync(s => s.CommunityId == communityId && s.SentAt >= monthStart);
    }

    /// <summary>The church's plan, state and usage, as the app shows it.</summary>
    public async Task<object> SummaryAsync(Guid communityId)
    {
        var entitlement = await ForAsync(communityId);
        var now = DateTimeOffset.UtcNow;
        var groups = await db.Units.Where(u => u.CommunityId == communityId)
            .GroupBy(u => u.Kind).Select(g => new { Kind = g.Key, Count = g.Count() }).ToListAsync();
        return new
        {
            plan = entitlement.Plan,
            entitlement.Status,
            entitlement.State,
            entitlement.CanWrite,
            entitlement.AccessEndsAt,
            entitlement.GraceEndsAt,
            entitlement.ArchivesAt,
            days_left = entitlement.AccessEndsAt is { } end && end > now ? (int)Math.Ceiling((end - now).TotalDays) : (int?)null,
            usage = new
            {
                units = groups.FirstOrDefault(g => g.Kind == UnitKinds.Unit)?.Count ?? 0,
                home_cells = groups.FirstOrDefault(g => g.Kind == UnitKinds.HomeCell)?.Count ?? 0,
                members = await db.Profiles.CountAsync(p => p.CommunityId == communityId),
                sms_this_month = await SmsThisMonthAsync(communityId),
            },
        };
    }

    /// <summary>A new church's 14-day Growth trial.</summary>
    public static Subscription NewTrial(Guid communityId) => new()
    {
        CommunityId = communityId,
        PlanCode = Plans.TrialPlan,
        Status = SubscriptionStatuses.Trialing,
        AccessEndsAt = DateTimeOffset.UtcNow.Add(Plans.TrialLength),
    };
}
