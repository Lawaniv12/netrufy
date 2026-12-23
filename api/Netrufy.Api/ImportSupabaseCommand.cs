using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Netrufy.Api.Data;
using Netrufy.Api.Services;

namespace Netrufy.Api;

/// <summary>
/// Copies the old Supabase project into this API's database and file storage: accounts (with their
/// existing passwords), every table, and the files in the member-photos, applications and documents buckets.
/// Usage:
///   dotnet run -- import-supabase --dry-run     read everything and report, change nothing
///   dotnet run -- import-supabase               import into an empty database
///   dotnet run -- import-supabase --replace     delete all data in this database first, then import
/// Settings (user-secrets or environment variables, never the command line, so secrets stay out of shell history):
///   Supabase:DbConnection    Postgres connection string or postgresql:// URI (Supabase: Project Settings -> Database)
///   Supabase:Url             https://&lt;ref&gt;.supabase.co
///   Supabase:ServiceRoleKey  service_role key (Project Settings -> API); needed to download private files
/// </summary>
public static class ImportSupabaseCommand
{
    private static readonly string[] FileBuckets = [Buckets.MemberPhotos, Buckets.Applications, "documents"];
    private const string PublicPhotoMarker = "/storage/v1/object/public/member-photos/";

    public static async Task<int> RunAsync(IServiceProvider services, string[] args)
    {
        var dryRun = args.Contains("--dry-run");
        var replace = args.Contains("--replace");
        var skipFiles = args.Contains("--skip-files");

        using var scope = services.CreateScope();
        var config = scope.ServiceProvider.GetRequiredService<IConfiguration>();
        var connection = config["Supabase:DbConnection"];
        var supabaseUrl = (config["Supabase:Url"] ?? "").TrimEnd('/');
        var serviceKey = config["Supabase:ServiceRoleKey"];
        if (string.IsNullOrWhiteSpace(connection))
        {
            Console.Error.WriteLine("Set Supabase:DbConnection first, e.g. dotnet user-secrets set \"Supabase:DbConnection\" \"postgresql://...\"");
            return 1;
        }
        if (!skipFiles && (supabaseUrl.Length == 0 || string.IsNullOrWhiteSpace(serviceKey)))
        {
            Console.Error.WriteLine("Set Supabase:Url and Supabase:ServiceRoleKey to copy stored photos and documents, or pass --skip-files.");
            return 1;
        }

        var warnings = new List<string>();

        // ---------- 1. read everything from Supabase
        Console.WriteLine("Reading from Supabase…");
        Source source;
        try
        {
            await using var pg = new NpgsqlConnection(ToNpgsql(connection));
            await pg.OpenAsync();
            source = await Source.ReadAsync(pg, warnings);
        }
        catch (Exception error) when (error is NpgsqlException or InvalidOperationException or ArgumentException or UriFormatException)
        {
            Console.Error.WriteLine($"Could not read the Supabase database: {error.Message}");
            for (var inner = error.InnerException; inner is not null; inner = inner.InnerException)
                Console.Error.WriteLine($"  because: {inner.Message}");
            return 1;
        }

        // ---------- 2. convert to this API's entities
        var normalizer = scope.ServiceProvider.GetRequiredService<ILookupNormalizer>();
        var data = Map(source, normalizer, warnings);

        Console.WriteLine();
        Console.WriteLine("Found in Supabase:");
        foreach (var (name, count) in data.Counts()) Console.WriteLine($"  {name,-28}{count,6}");
        Console.WriteLine($"  {"stored files",-28}{source.Files.Count,6}");
        var bcrypt = data.Users.Count(u => u.PasswordHash?.StartsWith("$2") == true);
        Console.WriteLine($"  accounts that keep their password: {bcrypt} of {data.Users.Count}");

        var unsafeFiles = source.Files.Where(f => !LocalFileStore.IsSafePath(f.Bucket) || !LocalFileStore.IsSafePath(f.Name)).ToList();
        foreach (var f in unsafeFiles) warnings.Add($"File {f.Bucket}/{f.Name} has characters this storage does not allow; it will not be copied.");

        PrintWarnings(warnings);
        if (dryRun)
        {
            Console.WriteLine("\nDry run: nothing was changed.");
            return 0;
        }

        // ---------- 3. target checks
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync();
        var hasData = await db.Users.AnyAsync() || await db.Communities.AnyAsync();
        if (hasData && !replace)
        {
            Console.Error.WriteLine("\nThis database already has data. Point ConnectionStrings:Default at an empty database, or pass --replace to delete everything in it first.");
            return 1;
        }

        // ---------- 4. files (copied first; re-running simply overwrites them)
        if (!skipFiles)
        {
            var store = scope.ServiceProvider.GetRequiredService<IFileStore>();
            var copied = await CopyFilesAsync(source.Files.Except(unsafeFiles).ToList(), supabaseUrl, serviceKey!, store, warnings);
            Console.WriteLine($"\nCopied {copied} of {source.Files.Count} files.");
        }

        // ---------- 5. database, all or nothing
        Console.WriteLine(replace && hasData ? "Replacing database contents…" : "Writing database…");
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            foreach (var log in data.AuditLogs) log.Id = 0; // identity column: a retried attempt must not send old ids
            await using var transaction = await db.Database.BeginTransactionAsync();
            if (replace) await WipeAsync(db);
            foreach (var batch in data.InsertOrder())
            {
                if (batch.Count == 0) continue;
                db.AddRange(batch);
                await db.SaveChangesAsync();
                db.ChangeTracker.Clear();
            }
            await transaction.CommitAsync();
        });

        PrintWarnings(warnings);
        Console.WriteLine("\nImport finished. Members sign in with their existing email and password.");
        return 0;
    }

    // ======================================================================= reading

    private sealed record StoredFile(string Bucket, string Name);

    private sealed class Source
    {
        public required List<Row> Users, Communities, Units, Profiles, Memberships, Links, Documents, Attestations,
            Testimonials, Invites, ContactLogs, AuditLog, Applications, References, Conversations, Messages, Reads,
            Blocks, Reports;
        public required List<StoredFile> Files;

        public static async Task<Source> ReadAsync(NpgsqlConnection pg, List<string> warnings)
        {
            async Task<List<Row>> Table(string name, string orderBy = "")
            {
                try { return await Rows(pg, $"select * from public.{name} {orderBy}"); }
                catch (PostgresException e) when (e.SqlState == "42P01")
                {
                    warnings.Add($"Supabase has no table public.{name} (its migration was never applied); nothing to copy.");
                    return [];
                }
            }

            var files = (await Rows(pg,
                    "select bucket_id, name from storage.objects where bucket_id = any(@buckets) and name not like '%.emptyFolderPlaceholder'",
                    ("buckets", FileBuckets)))
                .Select(r => new StoredFile(r.Text("bucket_id"), r.Text("name"))).ToList();

            return new Source
            {
                Users = await Rows(pg, """
                    select id, email, encrypted_password, email_confirmed_at, created_at, deleted_at, banned_until,
                           raw_user_meta_data::text as meta
                    from auth.users
                    """),
                Communities = await Table("communities"),
                Units = await Table("units"),
                Profiles = await Table("profiles"),
                Memberships = await Table("memberships"),
                Links = await Table("profile_links"),
                Documents = await Table("documents"),
                Attestations = await Table("attestations"),
                Testimonials = await Table("testimonials"),
                Invites = await Table("invites"),
                ContactLogs = await Table("contact_logs"),
                AuditLog = await Table("audit_log", "order by id"),
                Applications = await Table("membership_applications"),
                References = await Table("member_references"),
                Conversations = await Table("direct_conversations"),
                Messages = await Table("direct_messages", "order by created_at"),
                Reads = await Table("direct_conversation_reads"),
                Blocks = await Table("direct_message_blocks"),
                Reports = await Table("direct_message_reports"),
                Files = files,
            };
        }

        private static async Task<List<Row>> Rows(NpgsqlConnection pg, string sql, params (string Name, object Value)[] parameters)
        {
            await using var command = new NpgsqlCommand(sql, pg) { CommandTimeout = 120 };
            foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
            await using var reader = await command.ExecuteReaderAsync();
            var rows = new List<Row>();
            while (await reader.ReadAsync())
            {
                var values = new Dictionary<string, object?>(StringComparer.Ordinal);
                for (var i = 0; i < reader.FieldCount; i++)
                {
                    // Postgres enums have no .NET type here, so read them as text.
                    values[reader.GetName(i)] = reader.IsDBNull(i) ? null
                        : IsEnum(reader, i) ? reader.GetFieldValue<string>(i)
                        : reader.GetValue(i);
                }
                rows.Add(new Row(values));
            }
            return rows;
        }

        private static bool IsEnum(NpgsqlDataReader reader, int i) =>
            reader.GetPostgresType(i) is Npgsql.PostgresTypes.PostgresEnumType;
    }

    private sealed class Row(Dictionary<string, object?> values)
    {
        private object? Raw(string column) => values.TryGetValue(column, out var v) ? v : null;

        public Guid Id(string column) => (Guid)Raw(column)!;
        public Guid? IdOrNull(string column) => Raw(column) as Guid?;
        public string? Str(string column) => Raw(column)?.ToString();
        public string Text(string column) => Str(column) ?? "";
        public bool Bool(string column) => Raw(column) is true;
        public int? Int(string column) => Raw(column) is { } v ? Convert.ToInt32(v) : null;
        public List<string> List(string column) => Raw(column) is string[] a ? [.. a] : [];

        public DateTimeOffset? Time(string column) => Raw(column) switch
        {
            DateTime d => new DateTimeOffset(DateTime.SpecifyKind(d, DateTimeKind.Utc)),
            DateTimeOffset o => o,
            _ => null,
        };

        public DateTimeOffset TimeOr(string column, DateTimeOffset fallback) => Time(column) ?? fallback;

        public DateOnly? Date(string column) => Raw(column) switch
        {
            DateOnly d => d,
            DateTime d => DateOnly.FromDateTime(d),
            _ => null,
        };
    }

    // ======================================================================= mapping

    private sealed class Data
    {
        public List<AppUser> Users = [];
        public List<Community> Communities = [];
        public List<Subscription> Subscriptions = [];
        public List<Unit> Units = [];
        public List<Profile> Profiles = [];
        public List<Membership> Memberships = [];
        public List<ProfileLink> Links = [];
        public List<Document> Documents = [];
        public List<MembershipApplication> Applications = [];
        public List<Invite> Invites = [];
        public List<Attestation> Attestations = [];
        public List<Testimonial> Testimonials = [];
        public List<ContactLog> ContactLogs = [];
        public List<AuditLog> AuditLogs = [];
        public List<MemberReference> References = [];
        public List<DirectConversation> Conversations = [];
        public List<DirectMessage> Messages = [];
        public List<DirectConversationRead> Reads = [];
        public List<DirectMessageBlock> Blocks = [];
        public List<DirectMessageReport> Reports = [];

        /// <summary>Parents before children, so every foreign key already exists when its row is written.</summary>
        public IEnumerable<List<object>> InsertOrder() =>
        [
            [.. Users], [.. Communities], [.. Subscriptions], [.. Units], [.. Profiles], [.. Memberships], [.. Links], [.. Documents],
            [.. Applications], [.. Invites], [.. Attestations], [.. Testimonials], [.. ContactLogs], [.. AuditLogs],
            [.. References], [.. Conversations], [.. Messages], [.. Reads], [.. Blocks], [.. Reports],
        ];

        public IEnumerable<(string, int)> Counts() =>
        [
            ("accounts", Users.Count), ("communities", Communities.Count),
            ("subscriptions (free Church plan)", Subscriptions.Count), ("units and homecells", Units.Count),
            ("member profiles", Profiles.Count), ("memberships", Memberships.Count), ("profile links", Links.Count),
            ("documents", Documents.Count), ("membership applications", Applications.Count), ("invites", Invites.Count),
            ("guarantor attestations", Attestations.Count), ("testimonials", Testimonials.Count),
            ("member references", References.Count), ("contact reveals", ContactLogs.Count),
            ("audit log entries", AuditLogs.Count), ("conversations", Conversations.Count),
            ("messages", Messages.Count), ("read markers", Reads.Count), ("blocks", Blocks.Count),
            ("message reports", Reports.Count),
        ];
    }

    private static Data Map(Source s, ILookupNormalizer normalizer, List<string> warnings)
    {
        string? Fit(string? value, int max, string where)
        {
            if (value is null || value.Length <= max) return value;
            warnings.Add($"{where}: shortened from {value.Length} to {max} characters to fit the new database.");
            return value[..max];
        }
        string Req(Row r, string column, int max, string where) => Fit(r.Text(column), max, where)!;
        var epoch = DateTimeOffset.UtcNow;

        var d = new Data();

        foreach (var r in s.Users)
        {
            var id = r.Id("id");
            var email = r.Str("email")?.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(email)) email = null;
            var meta = ParseObject(r.Str("meta"));
            var password = r.Str("encrypted_password");
            var lockedUntil = r.Time("deleted_at") is not null ? DateTimeOffset.MaxValue : r.Time("banned_until");
            var userName = email ?? id.ToString();
            var phone = meta.GetValueOrDefault("phone");
            d.Users.Add(new AppUser
            {
                Id = id,
                UserName = userName,
                NormalizedUserName = normalizer.NormalizeName(userName),
                Email = email,
                NormalizedEmail = email is null ? null : normalizer.NormalizeEmail(email),
                EmailConfirmed = r.Time("email_confirmed_at") is not null,
                PasswordHash = string.IsNullOrEmpty(password) ? null : password,
                SecurityStamp = Guid.NewGuid().ToString("N").ToUpperInvariant(),
                ConcurrencyStamp = Guid.NewGuid().ToString(),
                LockoutEnabled = true,
                LockoutEnd = lockedUntil,
                SignupFullName = Fit(meta.GetValueOrDefault("full_name"), 120, $"Account {email ?? id.ToString()} sign-up name"),
                SignupPhone = string.IsNullOrEmpty(phone) ? null : Fit(Tokens.NormalizeNgPhone(phone), 20, $"Account {email} sign-up phone"),
                CreatedAt = r.TimeOr("created_at", epoch),
            });
        }

        foreach (var r in s.Communities)
        {
            d.Communities.Add(new Community
            {
                Id = r.Id("id"), Name = Req(r, "name", 200, "Community name"), Type = Req(r, "type", 40, "Community type"),
                Slug = Req(r, "slug", 120, "Community slug"), CreatedAt = r.TimeOr("created_at", epoch),
                SetupCompletedAt = r.TimeOr("created_at", epoch), // set up by hand before self-service sign-up existed
            });
            // Churches that were already on Netrufy before plans existed keep full access, free of charge.
            d.Subscriptions.Add(new Subscription { CommunityId = r.Id("id"), PlanCode = Plans.Church, Status = SubscriptionStatuses.Comped });
        }

        foreach (var r in s.Units)
            d.Units.Add(new Unit
            {
                Id = r.Id("id"), CommunityId = r.Id("community_id"), Name = Req(r, "name", 120, "Unit name"),
                Kind = r.Str("kind") ?? UnitKinds.Unit,
            });

        foreach (var r in s.Profiles)
        {
            var who = $"Profile {r.Text("full_name")}";
            d.Profiles.Add(new Profile
            {
                Id = r.Id("id"), CommunityId = r.Id("community_id"), Role = r.Str("role") ?? Roles.Member,
                FullName = Req(r, "full_name", 120, who + " name"), Phone = Req(r, "phone", 20, who + " phone"),
                Headline = Fit(r.Str("headline"), 200, who + " headline"), Bio = r.Str("bio"),
                Skills = r.List("skills"), Services = r.List("services"),
                Location = Fit(r.Str("location"), 120, who + " location"), OpenToWork = r.Bool("open_to_work"),
                Visibility = ParseObject(r.Str("visibility")), PublicListing = r.Bool("public_listing"),
                PhotoUrl = Fit(RewritePhotoUrl(r.Str("photo_url")), 500, who + " photo"),
                CreatedAt = r.TimeOr("created_at", epoch), UpdatedAt = r.TimeOr("updated_at", epoch),
            });
        }

        foreach (var r in s.Memberships)
            d.Memberships.Add(new Membership
            {
                ProfileId = r.Id("profile_id"), UnitId = r.Id("unit_id"), CommunityId = r.Id("community_id"),
                UnitRole = r.Str("unit_role") ?? UnitRoles.Member, Since = r.Date("since"),
                Status = r.Str("status") ?? MembershipStatuses.Pending, VerifiedBy = r.IdOrNull("verified_by"),
                VerifiedAt = r.Time("verified_at"), JoinedAt = r.Time("joined_at"),
            });

        foreach (var r in s.Links)
            d.Links.Add(new ProfileLink
            {
                Id = r.Id("id"), ProfileId = r.Id("profile_id"), CommunityId = r.Id("community_id"),
                Kind = r.Text("kind"), Url = Req(r, "url", 500, "Profile link"), CreatedAt = r.TimeOr("created_at", epoch),
            });

        foreach (var r in s.Documents)
            d.Documents.Add(new Document
            {
                Id = r.Id("id"), ProfileId = r.Id("profile_id"), CommunityId = r.Id("community_id"), Kind = r.Text("kind"),
                StoragePath = Req(r, "storage_path", 500, "Document path"), FileName = Req(r, "file_name", 260, "Document name"),
                SizeBytes = r.Int("size_bytes"), CreatedAt = r.TimeOr("created_at", epoch),
            });

        foreach (var r in s.Applications)
        {
            var who = $"Application from {r.Text("email")}";
            d.Applications.Add(new MembershipApplication
            {
                Id = r.Id("id"), CommunityId = r.Id("community_id"), UnitId = r.Id("unit_id"),
                FullName = Req(r, "full_name", 120, who + " name"), Email = Req(r, "email", 320, who + " email"),
                Phone = Req(r, "phone", 20, who + " phone"), Headline = Fit(r.Str("headline"), 120, who + " headline"),
                Bio = Fit(r.Str("bio"), 1000, who + " bio"), Skills = r.List("skills"), Services = r.List("services"),
                WantsPublicListing = r.Bool("wants_public_listing"), PhotoPath = Req(r, "photo_path", 500, who + " photo"),
                Status = r.Str("status") ?? ApplicationStatuses.Pending, ReviewNote = Fit(r.Str("review_note"), 500, who + " review note"),
                ReviewedBy = r.IdOrNull("reviewed_by"), ReviewedAt = r.Time("reviewed_at"), CreatedAt = r.TimeOr("created_at", epoch),
            });
        }

        foreach (var r in s.Invites)
            d.Invites.Add(new Invite
            {
                Id = r.Id("id"), CommunityId = r.Id("community_id"), UnitId = r.IdOrNull("unit_id"),
                Role = r.Str("role") ?? Roles.Member, TokenHash = r.Text("token_hash"), ExpiresAt = r.TimeOr("expires_at", epoch),
                UsedAt = r.Time("used_at"), UsedBy = r.IdOrNull("used_by"), CreatedBy = r.Id("created_by"),
                CreatedAt = r.TimeOr("created_at", epoch), InviteeEmail = Fit(r.Str("invitee_email"), 320, "Invite email"),
                InviteeName = Fit(r.Str("invitee_name"), 120, "Invite name"), InviteePhone = Fit(r.Str("invitee_phone"), 20, "Invite phone"),
                InviteePhotoUrl = Fit(RewritePhotoUrl(r.Str("invitee_photo_url")), 500, "Invite photo"),
                InviteePublicListing = r.Bool("invitee_public_listing"), ApplicationId = r.IdOrNull("application_id"),
            });

        foreach (var r in s.Attestations)
            d.Attestations.Add(new Attestation
            {
                Id = r.Id("id"), ProfileId = r.Id("profile_id"), CommunityId = r.Id("community_id"),
                GuarantorName = Req(r, "guarantor_name", 120, "Guarantor name"), GuarantorPhone = Req(r, "guarantor_phone", 20, "Guarantor phone"),
                GuarantorUserId = r.IdOrNull("guarantor_user_id"), Relationship = Fit(r.Str("relationship"), 80, "Guarantor relationship"),
                YearsKnown = r.Int("years_known"), Statement = Fit(r.Str("statement"), 600, "Guarantor statement"),
                Status = r.Str("status") ?? AttestationStatuses.Pending, TokenHash = r.Str("token_hash"),
                TokenExpiresAt = r.TimeOr("token_expires_at", epoch), OtpHash = r.Str("otp_hash"), OtpSentAt = r.Time("otp_sent_at"),
                OtpExpiresAt = r.Time("otp_expires_at"), OtpAttempts = r.Int("otp_attempts") ?? 0, OtpSendCount = r.Int("otp_send_count") ?? 0,
                VerifiedAt = r.Time("verified_at"), RevokedAt = r.Time("revoked_at"), CreatedAt = r.TimeOr("created_at", epoch),
            });

        foreach (var r in s.Testimonials)
            d.Testimonials.Add(new Testimonial
            {
                Id = r.Id("id"), ProfileId = r.Id("profile_id"), CommunityId = r.Id("community_id"), AuthorId = r.Id("author_id"),
                Body = Fit(r.Str("body"), 800, "Testimonial"), ImagePath = Fit(r.Str("image_path"), 500, "Testimonial image"),
                Status = r.Str("status") ?? ReviewStatuses.Pending, CreatedAt = r.TimeOr("created_at", epoch),
            });

        foreach (var r in s.ContactLogs)
            d.ContactLogs.Add(new ContactLog
            {
                Id = r.Id("id"), CommunityId = r.Id("community_id"), ViewerId = r.Id("viewer_id"), ProfileId = r.Id("profile_id"),
                CreatedAt = r.TimeOr("created_at", epoch),
            });

        foreach (var r in s.AuditLog)
            d.AuditLogs.Add(new AuditLog
            {
                CommunityId = r.IdOrNull("community_id"), Actor = Fit(r.Str("actor"), 120, "Audit actor"),
                Action = Req(r, "action", 120, "Audit action"), Entity = Fit(r.Str("entity"), 120, "Audit entity"),
                EntityId = r.IdOrNull("entity_id"), At = r.TimeOr("at", epoch),
            });

        foreach (var r in s.References)
            d.References.Add(new MemberReference
            {
                Id = r.Id("id"), CommunityId = r.Id("community_id"), RequesterId = r.Id("requester_id"), RecipientId = r.Id("recipient_id"),
                Status = r.Str("status") ?? ReferenceStatuses.Pending, Relationship = Fit(r.Str("relationship"), 80, "Reference relationship"),
                YearsKnown = r.Int("years_known"), Statement = Fit(r.Str("statement"), 600, "Reference statement"),
                CreatedAt = r.TimeOr("created_at", epoch), RespondedAt = r.Time("responded_at"),
            });

        foreach (var r in s.Conversations)
            d.Conversations.Add(new DirectConversation
            {
                Id = r.Id("id"), CommunityId = r.Id("community_id"), RequesterId = r.Id("requester_id"), RecipientId = r.Id("recipient_id"),
                Status = r.Str("status") ?? ConversationStatuses.Pending, CreatedAt = r.TimeOr("created_at", epoch),
                UpdatedAt = r.TimeOr("updated_at", epoch),
            });

        foreach (var r in s.Messages)
            d.Messages.Add(new DirectMessage
            {
                Id = r.Id("id"), ConversationId = r.Id("conversation_id"), SenderId = r.Id("sender_id"),
                Body = Req(r, "body", 2000, "Message"), CreatedAt = r.TimeOr("created_at", epoch),
            });

        foreach (var r in s.Reads)
            d.Reads.Add(new DirectConversationRead
            {
                ConversationId = r.Id("conversation_id"), ProfileId = r.Id("profile_id"), LastReadAt = r.TimeOr("last_read_at", epoch),
            });

        foreach (var r in s.Blocks)
            d.Blocks.Add(new DirectMessageBlock
            {
                CommunityId = r.Id("community_id"), BlockerId = r.Id("blocker_id"), BlockedId = r.Id("blocked_id"),
                CreatedAt = r.TimeOr("created_at", epoch),
            });

        foreach (var r in s.Reports)
            d.Reports.Add(new DirectMessageReport
            {
                Id = r.Id("id"), ConversationId = r.Id("conversation_id"), ReporterId = r.Id("reporter_id"),
                MessageId = r.IdOrNull("message_id"), Reason = r.Str("reason") ?? "other",
                Details = Fit(r.Str("details"), 1000, "Message report details"), Status = r.Str("status") ?? "open",
                CreatedAt = r.TimeOr("created_at", epoch),
            });

        return d;
    }

    /// <summary>https://x.supabase.co/storage/v1/object/public/member-photos/a/b.jpg?v=1 -> /api/files/member-photos/a/b.jpg?v=1</summary>
    private static string? RewritePhotoUrl(string? url)
    {
        if (string.IsNullOrEmpty(url)) return url;
        var at = url.IndexOf(PublicPhotoMarker, StringComparison.Ordinal);
        if (at < 0) return url;
        var rest = url[(at + PublicPhotoMarker.Length)..];
        var query = rest.IndexOf('?') is var q and >= 0 ? rest[q..] : "";
        var path = Uri.UnescapeDataString(query.Length > 0 ? rest[..rest.IndexOf('?')] : rest);
        return FileUrls.MemberPhotoPath(path) + query;
    }

    private static Dictionary<string, string> ParseObject(string? json)
    {
        var result = new Dictionary<string, string>();
        if (string.IsNullOrWhiteSpace(json)) return result;
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object) return result;
        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (property.Value.ValueKind == JsonValueKind.String) result[property.Name] = property.Value.GetString()!;
            else if (property.Value.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined)) result[property.Name] = property.Value.GetRawText();
        }
        return result;
    }

    // ======================================================================= files

    private static async Task<int> CopyFilesAsync(List<StoredFile> files, string supabaseUrl, string serviceKey,
        IFileStore store, List<string> warnings)
    {
        using var http = new HttpClient { BaseAddress = new Uri(supabaseUrl + "/"), Timeout = TimeSpan.FromMinutes(2) };
        http.DefaultRequestHeaders.Add("apikey", serviceKey);
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", serviceKey);

        var copied = 0;
        foreach (var file in files)
        {
            var escaped = string.Join('/', file.Name.Split('/').Select(Uri.EscapeDataString));
            try
            {
                using var response = await http.GetAsync($"storage/v1/object/{file.Bucket}/{escaped}");
                if (!response.IsSuccessStatusCode)
                {
                    warnings.Add($"File {file.Bucket}/{file.Name} could not be downloaded ({(int)response.StatusCode}).");
                    continue;
                }
                await store.SaveAsync(file.Bucket, file.Name, await response.Content.ReadAsByteArrayAsync());
                copied++;
                if (copied % 25 == 0) Console.WriteLine($"  {copied} files copied…");
            }
            catch (HttpRequestException error)
            {
                warnings.Add($"File {file.Bucket}/{file.Name} could not be downloaded: {error.Message}");
            }
        }
        return copied;
    }

    // ======================================================================= helpers

    /// <summary>Deletes all community data and accounts, children first.</summary>
    private static async Task WipeAsync(AppDbContext db)
    {
        await db.DirectMessageReports.ExecuteDeleteAsync();
        await db.DirectMessageBlocks.ExecuteDeleteAsync();
        await db.DirectConversationReads.ExecuteDeleteAsync();
        await db.DirectMessages.ExecuteDeleteAsync();
        await db.DirectConversations.ExecuteDeleteAsync();
        await db.MemberReferences.ExecuteDeleteAsync();
        await db.AuditLogs.ExecuteDeleteAsync();
        await db.ContactLogs.ExecuteDeleteAsync();
        await db.Testimonials.ExecuteDeleteAsync();
        await db.Attestations.ExecuteDeleteAsync();
        await db.Invites.ExecuteDeleteAsync();
        await db.MembershipApplications.ExecuteDeleteAsync();
        await db.Documents.ExecuteDeleteAsync();
        await db.ProfileLinks.ExecuteDeleteAsync();
        await db.Memberships.ExecuteDeleteAsync();
        await db.Profiles.ExecuteDeleteAsync();
        await db.Units.ExecuteDeleteAsync();
        await db.SmsLogs.ExecuteDeleteAsync();
        await db.Subscriptions.ExecuteDeleteAsync();
        await db.Communities.ExecuteDeleteAsync();
        await db.RefreshTokens.ExecuteDeleteAsync();
        await db.UserTokens.ExecuteDeleteAsync();
        await db.UserLogins.ExecuteDeleteAsync();
        await db.UserClaims.ExecuteDeleteAsync();
        await db.Users.ExecuteDeleteAsync();
    }

    /// <summary>Accepts Supabase's postgresql://user:password@host:port/db form as well as a normal connection string.</summary>
    private static string ToNpgsql(string value)
    {
        if (!value.StartsWith("postgres://", StringComparison.Ordinal) && !value.StartsWith("postgresql://", StringComparison.Ordinal))
            return value;
        // Parsed by hand rather than with Uri, because passwords pasted from the dashboard often contain
        // unescaped '@', '%', '#' or '/' characters. The host part never contains '@', so split at the last one.
        var rest = value[(value.IndexOf("://", StringComparison.Ordinal) + 3)..];
        var at = rest.LastIndexOf('@');
        if (at < 0) throw new ArgumentException("The connection string has no user name or password.");
        var userInfo = rest[..at].Split(':', 2);
        var location = rest[(at + 1)..];
        var slash = location.IndexOf('/');
        var hostPort = slash < 0 ? location : location[..slash];
        var database = slash < 0 ? "" : location[(slash + 1)..].Split('?')[0];
        var colon = hostPort.LastIndexOf(':');
        var host = colon < 0 ? hostPort : hostPort[..colon];
        var port = colon < 0 ? 5432 : int.Parse(hostPort[(colon + 1)..]);
        if (host.Contains("...") || host.Contains('['))
            throw new ArgumentException($"The host '{host}' is a placeholder. Copy the real one from Supabase → Connect → Session pooler.");
        return new NpgsqlConnectionStringBuilder
        {
            Host = host,
            Port = port,
            Database = database.Length > 0 ? Uri.UnescapeDataString(database) : "postgres",
            Username = Uri.UnescapeDataString(userInfo[0]),
            Password = userInfo.Length > 1 ? DecodeIfEncoded(userInfo[1]) : null,
            SslMode = SslMode.Require,
            Timeout = 30,
        }.ConnectionString;
    }

    /// <summary>Decodes a percent-encoded password; leaves one alone if its '%' signs are not valid escapes.</summary>
    private static string DecodeIfEncoded(string password) =>
        password.Contains('%') && System.Text.RegularExpressions.Regex.IsMatch(password, "^([^%]|%[0-9A-Fa-f]{2})*$")
            ? Uri.UnescapeDataString(password)
            : password;

    private static void PrintWarnings(List<string> warnings)
    {
        if (warnings.Count == 0) return;
        Console.WriteLine($"\n{warnings.Count} warning(s):");
        foreach (var warning in warnings.Distinct()) Console.WriteLine($"  - {warning}");
        warnings.Clear();
    }
}
