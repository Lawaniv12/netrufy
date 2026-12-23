using Microsoft.EntityFrameworkCore;
using Netrufy.Api.Data;
using Netrufy.Api.Services;

namespace Netrufy.Api;

/// <summary>
/// Shows or changes a church's plan, until the owner console exists.
/// Usage:
///   dotnet run -- set-plan --list
///   dotnet run -- set-plan --church winners-chapel --plan growth --status active --days 30
///   dotnet run -- set-plan --church winners-chapel --status comped            (free, never ends)
///   dotnet run -- set-plan --church test-church --days -10                    (pretend access ended 10 days ago)
/// --days sets when access ends, counted from now; negative values are for testing grace and read-only.
/// </summary>
public static class SetPlanCommand
{
    public static async Task<int> RunAsync(IServiceProvider services, string[] args)
    {
        string? Arg(string name)
        {
            var index = Array.IndexOf(args, $"--{name}");
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
        }

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync();

        if (args.Contains("--list"))
        {
            await PrintAsync(db);
            return 0;
        }

        var slug = Arg("church");
        var planCode = Arg("plan");
        var status = Arg("status");
        var daysText = Arg("days");
        if (slug is null || (planCode is null && status is null && daysText is null))
        {
            Console.Error.WriteLine("Usage: set-plan --list | set-plan --church <slug> [--plan starter|growth|church|multi_branch] [--status trialing|active|cancelled|comped] [--days <n>]");
            return 1;
        }
        if (planCode is not null && Plans.Find(planCode) is null)
        {
            Console.Error.WriteLine($"Unknown plan '{planCode}'. Plans: {string.Join(", ", Plans.All.Select(p => p.Code))}");
            return 1;
        }
        if (status is not null && !SubscriptionStatuses.All.Contains(status))
        {
            Console.Error.WriteLine($"Unknown status '{status}'. Statuses: {string.Join(", ", SubscriptionStatuses.All)}");
            return 1;
        }
        int? days = null;
        if (daysText is not null)
        {
            if (!int.TryParse(daysText, out var parsed))
            {
                Console.Error.WriteLine("--days must be a whole number, e.g. 30 or -10.");
                return 1;
            }
            days = parsed;
        }

        var community = await db.Communities.SingleOrDefaultAsync(c => c.Slug == slug);
        if (community is null)
        {
            Console.Error.WriteLine($"No church with the web name '{slug}'. Run set-plan --list to see them.");
            return 1;
        }

        var subscription = await db.Subscriptions.SingleOrDefaultAsync(s => s.CommunityId == community.Id);
        if (subscription is null)
        {
            subscription = Billing.NewTrial(community.Id);
            db.Subscriptions.Add(subscription);
        }
        if (planCode is not null) subscription.PlanCode = planCode;
        if (status is not null)
        {
            subscription.Status = status;
            if (status == SubscriptionStatuses.Comped && days is null) subscription.AccessEndsAt = null;
        }
        if (days is { } d) subscription.AccessEndsAt = DateTimeOffset.UtcNow.AddDays(d);
        subscription.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();

        await PrintAsync(db);
        return 0;
    }

    private static async Task PrintAsync(AppDbContext db)
    {
        var now = DateTimeOffset.UtcNow;
        var rows = await (
            from c in db.Communities
            join s in db.Subscriptions on c.Id equals s.CommunityId into subs
            from s in subs.DefaultIfEmpty()
            orderby c.Name
            select new { c.Name, c.Slug, Subscription = s }).ToListAsync();

        Console.WriteLine($"{"Church",-28}{"Web name",-22}{"Plan",-14}{"Status",-11}{"State",-11}Access ends");
        foreach (var row in rows)
        {
            var entitlement = Entitlement.Evaluate(row.Subscription, now);
            var ends = row.Subscription?.AccessEndsAt?.ToString("yyyy-MM-dd HH:mm") ?? (row.Subscription is null ? "(no subscription)" : "never");
            Console.WriteLine($"{row.Name,-28}{row.Slug,-22}{entitlement.Plan.Name,-14}{row.Subscription?.Status ?? "-",-11}{entitlement.State,-11}{ends}");
        }
    }
}
