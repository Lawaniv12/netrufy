using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Netrufy.Api.Data;
using Netrufy.Api.Services;

namespace Netrufy.Api;

/// <summary>
/// Creates the first community, its first Unit, and an admin account (replaces supabase/seed/seed_first_admin.sql).
/// Usage:
///   dotnet run -- seed-admin --email you@example.com --password "..." --name "Your Name" --phone 08012345678
///                --community "Winners Chapel" --slug winners-chapel --unit Choir
/// </summary>
public static class SeedAdminCommand
{
    public static async Task<int> RunAsync(IServiceProvider services, string[] args)
    {
        string? Arg(string name)
        {
            var index = Array.IndexOf(args, $"--{name}");
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
        }

        var email = Arg("email")?.Trim().ToLowerInvariant();
        var password = Arg("password");
        var name = Arg("name");
        var phone = Tokens.NormalizeNgPhone(Arg("phone"));
        var communityName = Arg("community");
        var slug = Arg("slug");
        var unitName = Arg("unit") ?? "General";
        if (email is null || password is null || name is null || phone.Length < 10 || communityName is null || slug is null)
        {
            Console.Error.WriteLine("Usage: seed-admin --email <email> --password <password> --name <full name> --phone <phone> --community <name> --slug <slug> [--unit <first unit>]");
            return 1;
        }

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        await db.Database.MigrateAsync();

        var user = await users.FindByEmailAsync(email);
        if (user is null)
        {
            user = new AppUser { Id = Guid.NewGuid(), UserName = email, Email = email, EmailConfirmed = true, SignupFullName = name, SignupPhone = phone };
            var created = await users.CreateAsync(user, password);
            if (!created.Succeeded)
            {
                Console.Error.WriteLine(string.Join("; ", created.Errors.Select(e => e.Description)));
                return 1;
            }
        }
        if (await db.Profiles.AnyAsync(p => p.Id == user.Id))
        {
            Console.Error.WriteLine($"{email} already has a profile. Nothing to do.");
            return 0;
        }

        var userId = user.Id;
        await db.InTransactionAsync(async () =>
        {
            var community = await db.Communities.SingleOrDefaultAsync(c => c.Slug == slug);
            if (community is null)
            {
                community = new Community { Name = communityName, Slug = slug, SetupCompletedAt = DateTimeOffset.UtcNow };
                db.Communities.Add(community);
                db.Subscriptions.Add(Billing.NewTrial(community.Id));
            }
            var unit = await db.Units.SingleOrDefaultAsync(u => u.CommunityId == community.Id && u.Name == unitName);
            if (unit is null)
            {
                unit = new Unit { CommunityId = community.Id, Name = unitName, Kind = UnitKinds.Unit };
                db.Units.Add(unit);
            }
            db.Profiles.Add(new Profile { Id = userId, CommunityId = community.Id, Role = Roles.CommunityAdmin, FullName = name, Phone = phone });
            db.Memberships.Add(new Membership
            {
                ProfileId = userId, UnitId = unit.Id, CommunityId = community.Id, UnitRole = UnitRoles.Leader,
                Status = MembershipStatuses.Verified, VerifiedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
            return (true, true);
        });
        Console.WriteLine($"Created {communityName} with unit {unitName}; {email} is its community admin.");
        return 0;
    }
}
