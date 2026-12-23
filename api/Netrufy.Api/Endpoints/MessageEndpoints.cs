using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Netrufy.Api.Auth;
using Netrufy.Api.Data;
using Netrufy.Api.Hubs;
using Netrufy.Api.Services;

namespace Netrufy.Api.Endpoints;

/// <summary>
/// Member-to-member chat (old RPCs request_direct_message, respond_/cancel_direct_message_request,
/// mark_direct_conversation_read, set_direct_message_block, my_direct_conversations, and the
/// direct_messages / direct_message_reports policies).
/// </summary>
public static class MessageEndpoints
{
    public record StartRequest(Guid TargetProfile);
    public record RespondRequest(bool Accept);
    public record BlockRequest(bool Block);
    public record SendRequest(string? Body);
    public record ReportRequest(string? Reason, string? Details, Guid? MessageId);

    private const int MaxPendingRequests = 10;

    public static void MapMessageEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/messages").RequireAuthorization();

        group.MapGet("/conversations", async (ClaimsPrincipal user, AppDbContext db, FileUrls urls) =>
        {
            var me = user.UserId();
            var rows = await (
                from c in db.DirectConversations
                where c.RequesterId == me || c.RecipientId == me
                join peer in db.Profiles on (c.RequesterId == me ? c.RecipientId : c.RequesterId) equals peer.Id
                select new { Conversation = c, PeerId = peer.Id, PeerName = peer.FullName, peer.PublicListing, peer.Visibility, peer.PhotoUrl })
                .AsNoTracking().ToListAsync();
            var ids = rows.Select(r => r.Conversation.Id).ToList();

            var latest = await db.DirectMessages.Where(m => ids.Contains(m.ConversationId))
                .GroupBy(m => m.ConversationId)
                .Select(g => g.OrderByDescending(m => m.CreatedAt).Select(m => new { m.ConversationId, m.Body, m.CreatedAt }).First())
                .ToListAsync();
            var unread = await db.DirectMessages
                .Where(m => ids.Contains(m.ConversationId) && m.SenderId != me
                    && !db.DirectConversationReads.Any(r => r.ConversationId == m.ConversationId && r.ProfileId == me && r.LastReadAt >= m.CreatedAt))
                .GroupBy(m => m.ConversationId).Select(g => new { ConversationId = g.Key, Count = g.Count() })
                .ToListAsync();
            var blocks = await db.DirectMessageBlocks.Where(b => b.BlockerId == me || b.BlockedId == me).ToListAsync();

            var result = rows.Select(row =>
            {
                var c = row.Conversation;
                var blockedByMe = blocks.Any(b => b.CommunityId == c.CommunityId && b.BlockerId == me && b.BlockedId == row.PeerId);
                var blockedByThem = blocks.Any(b => b.CommunityId == c.CommunityId && b.BlockerId == row.PeerId && b.BlockedId == me);
                var blocked = blockedByMe || blockedByThem;
                var last = latest.FirstOrDefault(l => l.ConversationId == c.Id);
                var photoIsPublic = row.PublicListing && row.Visibility.GetValueOrDefault("photo") == VisibilityLevels.Public;
                return new
                {
                    c.Id, c.CommunityId, c.RequesterId, c.RecipientId, c.Status,
                    counterpart_id = row.PeerId,
                    counterpart_name = row.PeerName,
                    counterpart_photo_url = photoIsPublic ? urls.Absolute(row.PhotoUrl) : null,
                    last_message = blocked ? null : last?.Body,
                    last_message_at = blocked ? null : last?.CreatedAt,
                    unread_count = blocked ? 0 : unread.FirstOrDefault(u => u.ConversationId == c.Id)?.Count ?? 0,
                    blocked_by_me = blockedByMe,
                    blocked_by_them = blockedByThem,
                    SortKey = blocked ? (DateTimeOffset?)null : last?.CreatedAt ?? c.CreatedAt,
                };
            })
            // Most recent activity first; blocked conversations last.
            .OrderBy(r => r.SortKey is null).ThenByDescending(r => r.SortKey)
            .Select(r => new
            {
                r.Id, r.CommunityId, r.RequesterId, r.RecipientId, r.Status, r.counterpart_id, r.counterpart_name,
                r.counterpart_photo_url, r.last_message, r.last_message_at, r.unread_count, r.blocked_by_me, r.blocked_by_them,
            });
            return Results.Ok(result);
        });

        group.MapPost("/conversations", async (StartRequest body, ClaimsPrincipal user, AppDbContext db, AccessRules access, Notifier notifier, Billing billing) =>
        {
            var actor = user.UserId();
            if (actor == body.TargetProfile) return Api.Error("You cannot message yourself.");
            var me = await db.Profiles.SingleOrDefaultAsync(p => p.Id == actor && p.Role == Roles.Member);
            var target = await db.Profiles.SingleOrDefaultAsync(p => p.Id == body.TargetProfile
                && (p.Role == Roles.Member || p.Role == Roles.CommunityAdmin));
            if (me is null || target is null || me.CommunityId != target.CommunityId)
                return Api.Error("Chat requests are only available to eligible people in the same organization.");
            if (await billing.RequireFeatureAsync(me.CommunityId, PlanFeature.Messaging) is { } planDenied) return planDenied;
            if (!target.PublicListing) return Api.Error("This member is not accepting new chats.");
            if (target.Role == Roles.Member && !await access.SharesVerifiedGroupAsync(actor, target.Id))
                return Api.Error("You both need verified membership in a shared Unit or Home Cell before starting a chat.");
            if (await access.PairIsBlockedAsync(actor, target.Id, me.CommunityId))
                return Api.Error("A chat request cannot be sent because one of you has blocked the other.");

            var existing = await FindPairAsync(db, me.CommunityId, actor, target.Id);
            if (existing is not null)
            {
                if (existing.Status is ConversationStatuses.Declined or ConversationStatuses.Cancelled)
                {
                    if (existing.Status == ConversationStatuses.Declined && existing.RecipientId != actor)
                        return Api.Error("This member declined the request. They must start a new request if they want to reconnect.");
                    if (await PendingCountAsync(db, actor) >= MaxPendingRequests)
                        return Api.Error($"You have reached the limit of {MaxPendingRequests} outstanding message requests.");
                    existing.RequesterId = actor;
                    existing.RecipientId = target.Id;
                    existing.Status = ConversationStatuses.Pending;
                    existing.CreatedAt = existing.UpdatedAt = DateTimeOffset.UtcNow;
                    await db.SaveChangesAsync();
                    await notifier.ToUsersAsync([actor, target.Id], NotificationEvents.ConversationsChanged, new { conversation_id = existing.Id });
                }
                return Results.Ok(new { id = existing.Id });
            }

            if (await PendingCountAsync(db, actor) >= MaxPendingRequests)
                return Api.Error($"You have reached the limit of {MaxPendingRequests} outstanding message requests.");

            var conversation = new DirectConversation { CommunityId = me.CommunityId, RequesterId = actor, RecipientId = target.Id };
            db.DirectConversations.Add(conversation);
            try
            {
                await db.SaveChangesAsync();
            }
            catch (DbUpdateException error) when (Api.IsUniqueViolation(error))
            {
                // The other member started a conversation at the same moment; use theirs.
                db.ChangeTracker.Clear();
                var raced = await FindPairAsync(db, me.CommunityId, actor, target.Id);
                return raced is null ? Api.Error("Could not start this conversation. Try again.") : Results.Ok(new { id = raced.Id });
            }
            await notifier.ToUsersAsync([actor, target.Id], NotificationEvents.ConversationsChanged, new { conversation_id = conversation.Id });
            return Results.Ok(new { id = conversation.Id });
        });

        group.MapPost("/conversations/{id:guid}/cancel", async (Guid id, ClaimsPrincipal user, AppDbContext db, Notifier notifier) =>
        {
            var me = user.UserId();
            var conversation = await db.DirectConversations.SingleOrDefaultAsync(c => c.Id == id && c.RequesterId == me && c.Status == ConversationStatuses.Pending);
            if (conversation is null) return Api.Error("This message request can no longer be cancelled.");
            conversation.Status = ConversationStatuses.Cancelled;
            conversation.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
            await notifier.ToUsersAsync([conversation.RequesterId, conversation.RecipientId], NotificationEvents.ConversationsChanged, new { conversation_id = id });
            return Api.Ok();
        });

        group.MapPost("/conversations/{id:guid}/respond", async (Guid id, RespondRequest body, ClaimsPrincipal user,
            AppDbContext db, AccessRules access, Notifier notifier, Billing billing) =>
        {
            var me = user.UserId();
            var conversation = await db.DirectConversations.SingleOrDefaultAsync(c => c.Id == id && c.RecipientId == me && c.Status == ConversationStatuses.Pending);
            if (conversation is null) return Api.Error("This message request is no longer available.");
            if (body.Accept)
            {
                if (await billing.RequireFeatureAsync(conversation.CommunityId, PlanFeature.Messaging) is { } planDenied) return planDenied;
                var roles = await db.Profiles.Where(p => p.Id == conversation.RequesterId || p.Id == conversation.RecipientId)
                    .Select(p => p.Role).ToListAsync();
                var bothMembers = roles.Count == 2 && roles.All(r => r == Roles.Member);
                if (bothMembers && !await access.SharesVerifiedGroupAsync(conversation.RequesterId, conversation.RecipientId))
                    return Api.Error("You no longer share a verified Unit or Home Cell.");
                if (await access.PairIsBlockedAsync(conversation.RequesterId, conversation.RecipientId, conversation.CommunityId))
                    return Api.Error("This message request cannot be accepted while either member has blocked the other.");
            }
            conversation.Status = body.Accept ? ConversationStatuses.Accepted : ConversationStatuses.Declined;
            conversation.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
            await notifier.ToUsersAsync([conversation.RequesterId, conversation.RecipientId], NotificationEvents.ConversationsChanged, new { conversation_id = id });
            return Api.Ok();
        });

        group.MapPost("/conversations/{id:guid}/read", async (Guid id, ClaimsPrincipal user, AppDbContext db) =>
        {
            var me = user.UserId();
            if (!await db.DirectConversations.AnyAsync(c => c.Id == id && (c.RequesterId == me || c.RecipientId == me)))
                return Api.Error("Conversation not found.", StatusCodes.Status404NotFound);
            var read = await db.DirectConversationReads.SingleOrDefaultAsync(r => r.ConversationId == id && r.ProfileId == me);
            if (read is null) db.DirectConversationReads.Add(new DirectConversationRead { ConversationId = id, ProfileId = me });
            else read.LastReadAt = DateTimeOffset.UtcNow;
            try
            {
                await db.SaveChangesAsync();
            }
            catch (DbUpdateException error) when (Api.IsUniqueViolation(error))
            {
                // Another tab marked it read at the same moment; nothing more to do.
            }
            return Api.Ok();
        });

        group.MapPost("/conversations/{id:guid}/block", async (Guid id, BlockRequest body, ClaimsPrincipal user, AppDbContext db, Notifier notifier) =>
        {
            var me = user.UserId();
            var conversation = await db.DirectConversations.SingleOrDefaultAsync(c => c.Id == id && (c.RequesterId == me || c.RecipientId == me));
            if (conversation is null) return Api.Error("Conversation not found.", StatusCodes.Status404NotFound);
            var other = conversation.Other(me);
            var existing = await db.DirectMessageBlocks.SingleOrDefaultAsync(b => b.CommunityId == conversation.CommunityId && b.BlockerId == me && b.BlockedId == other);
            if (body.Block && existing is null)
                db.DirectMessageBlocks.Add(new DirectMessageBlock { CommunityId = conversation.CommunityId, BlockerId = me, BlockedId = other });
            else if (!body.Block && existing is not null)
                db.DirectMessageBlocks.Remove(existing);
            conversation.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
            await notifier.ToUsersAsync([me, other], NotificationEvents.ConversationsChanged, new { conversation_id = id });
            return Api.Ok();
        });

        group.MapGet("/conversations/{id:guid}/messages", async (Guid id, DateTimeOffset? before, int? limit, ClaimsPrincipal user,
            AppDbContext db, AccessRules access) =>
        {
            var conversation = await ReadableConversationAsync(db, access, id, user.UserId());
            if (conversation is null) return Results.Ok(Array.Empty<object>());
            var take = Math.Clamp(limit ?? 51, 1, 100);
            var query = db.DirectMessages.Where(m => m.ConversationId == id);
            if (before is { } cutoff) query = query.Where(m => m.CreatedAt < cutoff);
            return Results.Ok(await query.OrderByDescending(m => m.CreatedAt).Take(take)
                .Select(m => new { m.Id, m.ConversationId, m.SenderId, m.Body, m.CreatedAt }).ToListAsync());
        });

        group.MapPost("/conversations/{id:guid}/messages", async (Guid id, SendRequest body, ClaimsPrincipal user,
            AppDbContext db, AccessRules access, Notifier notifier, Billing billing) =>
        {
            var me = user.UserId();
            var text = (body.Body ?? "").Trim();
            if (text.Length is < 1 or > 2000) return Api.Error("Messages must be between 1 and 2000 characters.");
            var conversation = await ReadableConversationAsync(db, access, id, me);
            if (conversation is null) return Api.Error("You cannot send messages in this conversation.", StatusCodes.Status403Forbidden);
            if (await billing.RequireFeatureAsync(conversation.CommunityId, PlanFeature.Messaging) is { } planDenied) return planDenied;

            var message = new DirectMessage { ConversationId = id, SenderId = me, Body = text };
            db.DirectMessages.Add(message);
            conversation.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
            await notifier.ToUsersAsync([conversation.RequesterId, conversation.RecipientId], NotificationEvents.MessageCreated, new { conversation_id = id });
            return Results.Ok(new { message.Id, message.ConversationId, message.SenderId, message.Body, message.CreatedAt });
        });

        group.MapPost("/conversations/{id:guid}/report", async (Guid id, ReportRequest body, ClaimsPrincipal user, AppDbContext db) =>
        {
            var me = user.UserId();
            if (!DirectMessageReport.Reasons.Contains(body.Reason ?? "")) return Api.Error("Choose a reason for the report.");
            var details = Tokens.Clip(body.Details, 1000);
            if (!await db.DirectConversations.AnyAsync(c => c.Id == id && (c.RequesterId == me || c.RecipientId == me)))
                return Api.Error("Conversation not found.", StatusCodes.Status404NotFound);
            if (body.MessageId is { } messageId && !await db.DirectMessages.AnyAsync(m => m.Id == messageId && m.ConversationId == id))
                return Api.Error("That message is not part of this conversation.");
            db.DirectMessageReports.Add(new DirectMessageReport
            {
                ConversationId = id, ReporterId = me, MessageId = body.MessageId, Reason = body.Reason!,
                Details = details.Length == 0 ? null : details,
            });
            await db.SaveChangesAsync();
            return Api.Ok();
        });
    }

    private static Task<DirectConversation?> FindPairAsync(AppDbContext db, Guid communityId, Guid first, Guid second) =>
        db.DirectConversations.SingleOrDefaultAsync(c => c.CommunityId == communityId
            && ((c.RequesterId == first && c.RecipientId == second) || (c.RequesterId == second && c.RecipientId == first)));

    private static Task<int> PendingCountAsync(AppDbContext db, Guid requester) =>
        db.DirectConversations.CountAsync(c => c.RequesterId == requester && c.Status == ConversationStatuses.Pending);

    /// <summary>Messages can be read and sent only in an accepted conversation of mine that neither side has blocked.</summary>
    private static async Task<DirectConversation?> ReadableConversationAsync(AppDbContext db, AccessRules access, Guid id, Guid me)
    {
        var conversation = await db.DirectConversations.SingleOrDefaultAsync(c => c.Id == id
            && c.Status == ConversationStatuses.Accepted && (c.RequesterId == me || c.RecipientId == me));
        if (conversation is null) return null;
        return await access.PairIsBlockedAsync(conversation.RequesterId, conversation.RecipientId, conversation.CommunityId) ? null : conversation;
    }
}
