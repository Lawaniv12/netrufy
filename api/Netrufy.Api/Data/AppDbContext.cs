using System.Text.Json;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Netrufy.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityUserContext<AppUser, Guid>(options), IDataProtectionKeyContext
{
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<Community> Communities => Set<Community>();
    public DbSet<Unit> Units => Set<Unit>();
    public DbSet<Profile> Profiles => Set<Profile>();
    public DbSet<Membership> Memberships => Set<Membership>();
    public DbSet<ProfileLink> ProfileLinks => Set<ProfileLink>();
    public DbSet<Document> Documents => Set<Document>();
    public DbSet<Attestation> Attestations => Set<Attestation>();
    public DbSet<Testimonial> Testimonials => Set<Testimonial>();
    public DbSet<Invite> Invites => Set<Invite>();
    public DbSet<ContactLog> ContactLogs => Set<ContactLog>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<MembershipApplication> MembershipApplications => Set<MembershipApplication>();
    public DbSet<MemberReference> MemberReferences => Set<MemberReference>();
    public DbSet<DirectConversation> DirectConversations => Set<DirectConversation>();
    public DbSet<DirectMessage> DirectMessages => Set<DirectMessage>();
    public DbSet<DirectConversationRead> DirectConversationReads => Set<DirectConversationRead>();
    public DbSet<DirectMessageBlock> DirectMessageBlocks => Set<DirectMessageBlock>();
    public DbSet<DirectMessageReport> DirectMessageReports => Set<DirectMessageReport>();
    public DbSet<Subscription> Subscriptions => Set<Subscription>();
    public DbSet<SmsLog> SmsLogs => Set<SmsLog>();

    /// <summary>
    /// Runs <paramref name="work"/> in a transaction that the SQL Server retry policy can replay as a whole.
    /// The transaction commits only when <paramref name="work"/> returns Commit = true.
    /// </summary>
    public Task<T> InTransactionAsync<T>(Func<Task<(T Result, bool Commit)>> work) =>
        Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            ChangeTracker.Clear(); // a retried attempt must not see the failed attempt's pending changes
            await using var transaction = await Database.BeginTransactionAsync();
            var (result, commit) = await work();
            if (commit) await transaction.CommitAsync();
            return result;
        });

    public void Audit(Guid? communityId, string? actor, string action, string? entity, Guid? entityId) =>
        AuditLogs.Add(new AuditLog { CommunityId = communityId, Actor = actor, Action = action, Entity = entity, EntityId = entityId });

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);

        b.Entity<AppUser>(e =>
        {
            e.Property(x => x.SignupFullName).HasMaxLength(120);
            e.Property(x => x.SignupPhone).HasMaxLength(20);
        });

        b.Entity<RefreshToken>(e =>
        {
            e.Property(x => x.TokenHash).HasMaxLength(64);
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => x.UserId);
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Subscription>(e =>
        {
            e.ToTable(t => t.HasCheckConstraint("CK_Subscriptions_Status", "[Status] IN ('trialing','active','cancelled','comped')"));
            e.HasKey(x => x.CommunityId);
            e.Property(x => x.PlanCode).HasMaxLength(32);
            e.Property(x => x.Status).HasMaxLength(20);
            e.HasOne<Community>().WithOne().HasForeignKey<Subscription>(x => x.CommunityId);
        });

        b.Entity<SmsLog>(e =>
        {
            e.Property(x => x.Purpose).HasMaxLength(40);
            e.HasIndex(x => new { x.CommunityId, x.SentAt });
            e.HasOne<Community>().WithMany().HasForeignKey(x => x.CommunityId);
        });

        b.Entity<Community>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Type).HasMaxLength(40);
            e.Property(x => x.Slug).HasMaxLength(120);
            e.HasIndex(x => x.Slug).IsUnique();
        });

        b.Entity<Unit>(e =>
        {
            e.ToTable(t => t.HasCheckConstraint("CK_Units_Kind", "[Kind] IN ('unit','home_cell')"));
            e.Property(x => x.Name).HasMaxLength(120);
            e.Property(x => x.Kind).HasMaxLength(20);
            e.HasAlternateKey(x => new { x.Id, x.CommunityId });
            e.HasIndex(x => new { x.CommunityId, x.Name }).IsUnique();
            e.HasOne<Community>().WithMany().HasForeignKey(x => x.CommunityId);
        });

        var stringDictionaryComparer = new ValueComparer<Dictionary<string, string>>(
            (a, c) => JsonText.Serialize(a) == JsonText.Serialize(c),
            v => JsonText.Serialize(v).GetHashCode(),
            v => new Dictionary<string, string>(v));

        b.Entity<Profile>(e =>
        {
            e.ToTable(t => t.HasCheckConstraint("CK_Profiles_Role", "[Role] IN ('platform_admin','community_admin','member','viewer')"));
            e.Property(x => x.Role).HasMaxLength(32);
            e.Property(x => x.FullName).HasMaxLength(120);
            e.Property(x => x.Phone).HasMaxLength(20);
            e.Property(x => x.Headline).HasMaxLength(200);
            e.Property(x => x.Location).HasMaxLength(120);
            e.Property(x => x.PhotoUrl).HasMaxLength(500);
            e.Property(x => x.Visibility)
                .HasConversion(v => JsonText.Serialize(v), s => JsonText.DeserializeDictionary(s), stringDictionaryComparer)
                .HasColumnType("nvarchar(max)");
            e.HasAlternateKey(x => new { x.Id, x.CommunityId });
            e.HasIndex(x => x.Phone).IsUnique();
            e.HasIndex(x => x.CommunityId);
            e.HasOne<AppUser>().WithOne().HasForeignKey<Profile>(x => x.Id).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Community>().WithMany().HasForeignKey(x => x.CommunityId);
        });

        b.Entity<Membership>(e =>
        {
            e.ToTable(t =>
            {
                t.HasCheckConstraint("CK_Memberships_UnitRole", "[UnitRole] IN ('member','leader')");
                t.HasCheckConstraint("CK_Memberships_Status", "[Status] IN ('pending','verified','rejected')");
            });
            e.HasKey(x => new { x.ProfileId, x.UnitId });
            e.Property(x => x.UnitRole).HasMaxLength(20);
            e.Property(x => x.Status).HasMaxLength(20);
            e.HasIndex(x => new { x.CommunityId, x.UnitId });
            e.HasIndex(x => new { x.UnitId, x.Status });
            e.HasOne<Profile>().WithMany().HasForeignKey(x => new { x.ProfileId, x.CommunityId }).HasPrincipalKey(p => new { p.Id, p.CommunityId });
            e.HasOne<Unit>().WithMany().HasForeignKey(x => new { x.UnitId, x.CommunityId }).HasPrincipalKey(u => new { u.Id, u.CommunityId });
            e.HasOne<Profile>().WithMany().HasForeignKey(x => x.VerifiedBy);
        });

        b.Entity<ProfileLink>(e =>
        {
            e.ToTable(t => t.HasCheckConstraint("CK_ProfileLinks_Kind", "[Kind] IN ('portfolio','linkedin','github','website','other')"));
            e.Property(x => x.Kind).HasMaxLength(20);
            e.Property(x => x.Url).HasMaxLength(500);
            e.HasIndex(x => x.ProfileId);
            e.HasOne<Profile>().WithMany().HasForeignKey(x => new { x.ProfileId, x.CommunityId }).HasPrincipalKey(p => new { p.Id, p.CommunityId });
        });

        b.Entity<Document>(e =>
        {
            e.Property(x => x.Kind).HasMaxLength(20);
            e.Property(x => x.StoragePath).HasMaxLength(500);
            e.Property(x => x.FileName).HasMaxLength(260);
            e.HasOne<Profile>().WithMany().HasForeignKey(x => new { x.ProfileId, x.CommunityId }).HasPrincipalKey(p => new { p.Id, p.CommunityId });
        });

        b.Entity<Attestation>(e =>
        {
            e.ToTable(t => t.HasCheckConstraint("CK_Attestations_YearsKnown", "[YearsKnown] IS NULL OR [YearsKnown] BETWEEN 0 AND 80"));
            e.Property(x => x.GuarantorName).HasMaxLength(120);
            e.Property(x => x.GuarantorPhone).HasMaxLength(20);
            e.Property(x => x.Relationship).HasMaxLength(80);
            e.Property(x => x.Statement).HasMaxLength(600);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.TokenHash).HasMaxLength(64);
            e.Property(x => x.OtpHash).HasMaxLength(64);
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => new { x.ProfileId, x.Status });
            e.HasOne<Profile>().WithMany().HasForeignKey(x => new { x.ProfileId, x.CommunityId }).HasPrincipalKey(p => new { p.Id, p.CommunityId });
            e.HasOne<Profile>().WithMany().HasForeignKey(x => x.GuarantorUserId);
        });

        b.Entity<Testimonial>(e =>
        {
            e.Property(x => x.Body).HasMaxLength(800);
            e.Property(x => x.ImagePath).HasMaxLength(500);
            e.Property(x => x.Status).HasMaxLength(20);
            e.HasIndex(x => new { x.ProfileId, x.Status });
            e.HasOne<Profile>().WithMany().HasForeignKey(x => new { x.ProfileId, x.CommunityId }).HasPrincipalKey(p => new { p.Id, p.CommunityId });
            e.HasOne<Profile>().WithMany().HasForeignKey(x => x.AuthorId);
        });

        b.Entity<Invite>(e =>
        {
            e.ToTable(t =>
            {
                t.HasCheckConstraint("CK_Invites_Role", "[Role] IN ('member','viewer')");
                t.HasCheckConstraint("CK_Invites_UnitRole", "[UnitRole] IN ('member','leader')");
            });
            e.Property(x => x.Role).HasMaxLength(32);
            e.Property(x => x.UnitRole).HasMaxLength(20).HasDefaultValue(UnitRoles.Member);
            e.Property(x => x.TokenHash).HasMaxLength(64);
            e.Property(x => x.InviteeEmail).HasMaxLength(320);
            e.Property(x => x.InviteeName).HasMaxLength(120);
            e.Property(x => x.InviteePhone).HasMaxLength(20);
            e.Property(x => x.InviteePhotoUrl).HasMaxLength(500);
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => x.ApplicationId).IsUnique();
            e.HasIndex(x => new { x.CommunityId, x.CreatedAt });
            e.HasOne<Community>().WithMany().HasForeignKey(x => x.CommunityId);
            e.HasOne<Unit>().WithMany().HasForeignKey(x => x.UnitId);
            e.HasOne<Profile>().WithMany().HasForeignKey(x => x.UsedBy);
            e.HasOne<Profile>().WithMany().HasForeignKey(x => x.CreatedBy);
            e.HasOne<MembershipApplication>().WithMany().HasForeignKey(x => x.ApplicationId);
        });

        b.Entity<ContactLog>(e =>
        {
            e.HasIndex(x => new { x.CommunityId, x.ProfileId });
            e.HasOne<Profile>().WithMany().HasForeignKey(x => x.ViewerId);
            e.HasOne<Profile>().WithMany().HasForeignKey(x => x.ProfileId);
        });

        b.Entity<AuditLog>(e =>
        {
            e.Property(x => x.Actor).HasMaxLength(120);
            e.Property(x => x.Action).HasMaxLength(120);
            e.Property(x => x.Entity).HasMaxLength(120);
            e.HasIndex(x => new { x.CommunityId, x.At });
        });

        b.Entity<MembershipApplication>(e =>
        {
            e.ToTable(t =>
            {
                t.HasCheckConstraint("CK_MembershipApplications_FullName", "LEN([FullName]) BETWEEN 2 AND 120");
                t.HasCheckConstraint("CK_MembershipApplications_Phone", "LEN([Phone]) BETWEEN 10 AND 20");
            });
            e.Property(x => x.FullName).HasMaxLength(120);
            e.Property(x => x.Email).HasMaxLength(320);
            e.Property(x => x.Phone).HasMaxLength(20);
            e.Property(x => x.Headline).HasMaxLength(120);
            e.Property(x => x.Bio).HasMaxLength(1000);
            e.Property(x => x.PhotoPath).HasMaxLength(500);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.ReviewNote).HasMaxLength(500);
            // SQL Server's default collation is case-insensitive, matching the old lower(email) index.
            e.HasIndex(x => new { x.Email, x.UnitId }).IsUnique().HasFilter("[Status] IN ('pending','approved')")
                .HasDatabaseName("IX_MembershipApplications_OneOpenPerEmailUnit");
            e.HasIndex(x => new { x.UnitId, x.Status, x.CreatedAt });
            e.HasIndex(x => new { x.CommunityId, x.CreatedAt });
            e.HasOne<Community>().WithMany().HasForeignKey(x => x.CommunityId);
            e.HasOne<Unit>().WithMany().HasForeignKey(x => new { x.UnitId, x.CommunityId }).HasPrincipalKey(u => new { u.Id, u.CommunityId });
            e.HasOne<Profile>().WithMany().HasForeignKey(x => x.ReviewedBy);
        });

        b.Entity<MemberReference>(e =>
        {
            e.ToTable(t =>
            {
                t.HasCheckConstraint("CK_MemberReferences_NotSelf", "[RequesterId] <> [RecipientId]");
                t.HasCheckConstraint("CK_MemberReferences_YearsKnown", "[YearsKnown] IS NULL OR [YearsKnown] BETWEEN 0 AND 80");
            });
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.Relationship).HasMaxLength(80);
            e.Property(x => x.Statement).HasMaxLength(600);
            e.HasIndex(x => new { x.RequesterId, x.RecipientId }).IsUnique().HasFilter("[Status] = 'pending'")
                .HasDatabaseName("IX_MemberReferences_OnePendingRequest");
            e.HasIndex(x => new { x.RequesterId, x.Status, x.RespondedAt });
            e.HasIndex(x => new { x.RecipientId, x.Status, x.CreatedAt });
            e.HasOne<Community>().WithMany().HasForeignKey(x => x.CommunityId);
            e.HasOne<Profile>().WithMany().HasForeignKey(x => new { x.RequesterId, x.CommunityId }).HasPrincipalKey(p => new { p.Id, p.CommunityId });
            e.HasOne<Profile>().WithMany().HasForeignKey(x => new { x.RecipientId, x.CommunityId }).HasPrincipalKey(p => new { p.Id, p.CommunityId });
        });

        b.Entity<DirectConversation>(e =>
        {
            e.ToTable(t =>
            {
                t.HasCheckConstraint("CK_DirectConversations_NotSelf", "[RequesterId] <> [RecipientId]");
                t.HasCheckConstraint("CK_DirectConversations_Status", "[Status] IN ('pending','accepted','declined','cancelled')");
            });
            e.Property(x => x.Status).HasMaxLength(20);
            // One conversation per pair of members, whichever of them asked first.
            e.Property<Guid>("ParticipantLow")
                .HasComputedColumnSql("CASE WHEN [RequesterId] < [RecipientId] THEN [RequesterId] ELSE [RecipientId] END", stored: true);
            e.Property<Guid>("ParticipantHigh")
                .HasComputedColumnSql("CASE WHEN [RequesterId] < [RecipientId] THEN [RecipientId] ELSE [RequesterId] END", stored: true);
            e.HasIndex("CommunityId", "ParticipantLow", "ParticipantHigh").IsUnique().HasDatabaseName("IX_DirectConversations_Pair");
            e.HasIndex(x => new { x.RequesterId, x.UpdatedAt });
            e.HasIndex(x => new { x.RecipientId, x.UpdatedAt });
            e.HasOne<Community>().WithMany().HasForeignKey(x => x.CommunityId);
            e.HasOne<Profile>().WithMany().HasForeignKey(x => new { x.RequesterId, x.CommunityId }).HasPrincipalKey(p => new { p.Id, p.CommunityId });
            e.HasOne<Profile>().WithMany().HasForeignKey(x => new { x.RecipientId, x.CommunityId }).HasPrincipalKey(p => new { p.Id, p.CommunityId });
        });

        b.Entity<DirectMessage>(e =>
        {
            e.ToTable(t => t.HasCheckConstraint("CK_DirectMessages_Body", "LEN(LTRIM(RTRIM([Body]))) BETWEEN 1 AND 2000"));
            e.Property(x => x.Body).HasMaxLength(2000);
            e.HasIndex(x => new { x.ConversationId, x.CreatedAt });
            e.HasOne<DirectConversation>().WithMany().HasForeignKey(x => x.ConversationId);
            e.HasOne<Profile>().WithMany().HasForeignKey(x => x.SenderId);
        });

        b.Entity<DirectConversationRead>(e =>
        {
            e.HasKey(x => new { x.ConversationId, x.ProfileId });
            e.HasOne<DirectConversation>().WithMany().HasForeignKey(x => x.ConversationId);
            e.HasOne<Profile>().WithMany().HasForeignKey(x => x.ProfileId);
        });

        b.Entity<DirectMessageBlock>(e =>
        {
            e.ToTable(t => t.HasCheckConstraint("CK_DirectMessageBlocks_NotSelf", "[BlockerId] <> [BlockedId]"));
            e.HasKey(x => new { x.CommunityId, x.BlockerId, x.BlockedId });
            e.HasOne<Profile>().WithMany().HasForeignKey(x => new { x.BlockerId, x.CommunityId }).HasPrincipalKey(p => new { p.Id, p.CommunityId });
            e.HasOne<Profile>().WithMany().HasForeignKey(x => new { x.BlockedId, x.CommunityId }).HasPrincipalKey(p => new { p.Id, p.CommunityId });
        });

        b.Entity<DirectMessageReport>(e =>
        {
            e.ToTable(t =>
            {
                t.HasCheckConstraint("CK_DirectMessageReports_Reason", "[Reason] IN ('spam','harassment','unsafe','other')");
                t.HasCheckConstraint("CK_DirectMessageReports_Status", "[Status] IN ('open','reviewed','actioned','dismissed')");
            });
            e.Property(x => x.Reason).HasMaxLength(20);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.Details).HasMaxLength(1000);
            e.HasIndex(x => new { x.Status, x.CreatedAt });
            e.HasOne<DirectConversation>().WithMany().HasForeignKey(x => x.ConversationId);
            e.HasOne<Profile>().WithMany().HasForeignKey(x => x.ReporterId);
            e.HasOne<DirectMessage>().WithMany().HasForeignKey(x => x.MessageId);
        });

        // SQL Server rejects multiple cascade paths, so only the account -> profile/token links cascade.
        // The app never deletes community rows, so nothing relies on cascades below that.
        foreach (var fk in b.Model.GetEntityTypes().SelectMany(t => t.GetForeignKeys()))
        {
            var principal = fk.PrincipalEntityType.ClrType;
            var dependent = fk.DeclaringEntityType.ClrType;
            var isIdentityTable = dependent.Namespace?.StartsWith("Microsoft.AspNetCore.Identity") == true;
            if (principal == typeof(AppUser) || isIdentityTable) continue;
            fk.DeleteBehavior = DeleteBehavior.NoAction;
        }
    }
}

public static class JsonText
{
    public static string Serialize(Dictionary<string, string>? value) => value is null ? "{}" : JsonSerializer.Serialize(value);

    public static Dictionary<string, string> DeserializeDictionary(string value) =>
        string.IsNullOrWhiteSpace(value) ? [] : JsonSerializer.Deserialize<Dictionary<string, string>>(value) ?? [];
}
