using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Netrufy.Api.Auth;
using Netrufy.Api.Data;

namespace Netrufy.Api.Hubs;

/// <summary>
/// Replaces Supabase Realtime. Clients only listen; the server pushes small "something changed"
/// events and the client reloads through the normal, access-checked endpoints.
/// </summary>
[Authorize]
public class NotificationsHub : Hub;

public class SubjectUserIdProvider : IUserIdProvider
{
    public string? GetUserId(HubConnectionContext connection)
    {
        var id = connection.User.UserId();
        return id == Guid.Empty ? null : id.ToString();
    }
}

public static class NotificationEvents
{
    public const string ConversationsChanged = "conversations_changed";
    public const string MessageCreated = "message_created";
    public const string ReferenceReceived = "reference_received";
    public const string ApplicationCreated = "application_created";
}

public class Notifier(IHubContext<NotificationsHub> hub, AppDbContext db, ILogger<Notifier> logger)
{
    public async Task ToUsersAsync(IEnumerable<Guid> userIds, string eventName, object payload)
    {
        var ids = userIds.Distinct().Select(id => id.ToString()).ToList();
        if (ids.Count == 0) return;
        try
        {
            await hub.Clients.Users(ids).SendAsync(eventName, payload);
        }
        catch (Exception error)
        {
            // A missed live update only delays a refresh, so it must never fail the request.
            logger.LogWarning(error, "Could not push {Event}", eventName);
        }
    }

    /// <summary>Tells the unit's verified leaders and the community's admins that an application arrived.</summary>
    public async Task ApplicationCreatedAsync(Guid communityId, Guid unitId)
    {
        var leaders = await db.Memberships
            .Where(m => m.UnitId == unitId && m.UnitRole == UnitRoles.Leader && m.Status == MembershipStatuses.Verified)
            .Select(m => m.ProfileId).ToListAsync();
        var admins = await db.Profiles
            .Where(p => p.CommunityId == communityId && (p.Role == Roles.CommunityAdmin || p.Role == Roles.PlatformAdmin))
            .Select(p => p.Id).ToListAsync();
        await ToUsersAsync(leaders.Concat(admins), NotificationEvents.ApplicationCreated, new { unit_id = unitId });
    }
}
