using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Netrufy.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AspNetUsers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SignupFullName = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    SignupPhone = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UserName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    NormalizedUserName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    Email = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    NormalizedEmail = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    EmailConfirmed = table.Column<bool>(type: "bit", nullable: false),
                    PasswordHash = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    SecurityStamp = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ConcurrencyStamp = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    PhoneNumber = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    PhoneNumberConfirmed = table.Column<bool>(type: "bit", nullable: false),
                    TwoFactorEnabled = table.Column<bool>(type: "bit", nullable: false),
                    LockoutEnd = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LockoutEnabled = table.Column<bool>(type: "bit", nullable: false),
                    AccessFailedCount = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetUsers", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AuditLogs",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CommunityId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Actor = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    Action = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    Entity = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    EntityId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    At = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuditLogs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Communities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Type = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Slug = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Communities", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DataProtectionKeys",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    FriendlyName = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Xml = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DataProtectionKeys", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AspNetUserClaims",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClaimType = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ClaimValue = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetUserClaims", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AspNetUserClaims_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AspNetUserLogins",
                columns: table => new
                {
                    LoginProvider = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    ProviderKey = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    ProviderDisplayName = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetUserLogins", x => new { x.LoginProvider, x.ProviderKey });
                    table.ForeignKey(
                        name: "FK_AspNetUserLogins_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AspNetUserTokens",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LoginProvider = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Value = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetUserTokens", x => new { x.UserId, x.LoginProvider, x.Name });
                    table.ForeignKey(
                        name: "FK_AspNetUserTokens_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "RefreshTokens",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TokenHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RevokedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RefreshTokens", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RefreshTokens_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Profiles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CommunityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Role = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    FullName = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    Phone = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Headline = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Bio = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Skills = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Services = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Location = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    OpenToWork = table.Column<bool>(type: "bit", nullable: false),
                    Visibility = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    PublicListing = table.Column<bool>(type: "bit", nullable: false),
                    PhotoUrl = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Profiles", x => x.Id);
                    table.UniqueConstraint("AK_Profiles_Id_CommunityId", x => new { x.Id, x.CommunityId });
                    table.CheckConstraint("CK_Profiles_Role", "[Role] IN ('platform_admin','community_admin','member','viewer')");
                    table.ForeignKey(
                        name: "FK_Profiles_AspNetUsers_Id",
                        column: x => x.Id,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Profiles_Communities_CommunityId",
                        column: x => x.CommunityId,
                        principalTable: "Communities",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Units",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CommunityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Units", x => x.Id);
                    table.UniqueConstraint("AK_Units_Id_CommunityId", x => new { x.Id, x.CommunityId });
                    table.CheckConstraint("CK_Units_Kind", "[Kind] IN ('unit','home_cell')");
                    table.ForeignKey(
                        name: "FK_Units_Communities_CommunityId",
                        column: x => x.CommunityId,
                        principalTable: "Communities",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Attestations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProfileId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CommunityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GuarantorName = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    GuarantorPhone = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    GuarantorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Relationship = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    YearsKnown = table.Column<int>(type: "int", nullable: true),
                    Statement = table.Column<string>(type: "nvarchar(600)", maxLength: 600, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    TokenHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    TokenExpiresAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    OtpHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    OtpSentAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    OtpExpiresAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    OtpAttempts = table.Column<int>(type: "int", nullable: false),
                    OtpSendCount = table.Column<int>(type: "int", nullable: false),
                    VerifiedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RevokedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Attestations", x => x.Id);
                    table.CheckConstraint("CK_Attestations_YearsKnown", "[YearsKnown] IS NULL OR [YearsKnown] BETWEEN 0 AND 80");
                    table.ForeignKey(
                        name: "FK_Attestations_Profiles_GuarantorUserId",
                        column: x => x.GuarantorUserId,
                        principalTable: "Profiles",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Attestations_Profiles_ProfileId_CommunityId",
                        columns: x => new { x.ProfileId, x.CommunityId },
                        principalTable: "Profiles",
                        principalColumns: new[] { "Id", "CommunityId" });
                });

            migrationBuilder.CreateTable(
                name: "ContactLogs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CommunityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ViewerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProfileId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContactLogs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ContactLogs_Profiles_ProfileId",
                        column: x => x.ProfileId,
                        principalTable: "Profiles",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ContactLogs_Profiles_ViewerId",
                        column: x => x.ViewerId,
                        principalTable: "Profiles",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "DirectConversations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CommunityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequesterId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RecipientId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ParticipantHigh = table.Column<Guid>(type: "uniqueidentifier", nullable: false, computedColumnSql: "CASE WHEN [RequesterId] < [RecipientId] THEN [RecipientId] ELSE [RequesterId] END", stored: true),
                    ParticipantLow = table.Column<Guid>(type: "uniqueidentifier", nullable: false, computedColumnSql: "CASE WHEN [RequesterId] < [RecipientId] THEN [RequesterId] ELSE [RecipientId] END", stored: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DirectConversations", x => x.Id);
                    table.CheckConstraint("CK_DirectConversations_NotSelf", "[RequesterId] <> [RecipientId]");
                    table.CheckConstraint("CK_DirectConversations_Status", "[Status] IN ('pending','accepted','declined','cancelled')");
                    table.ForeignKey(
                        name: "FK_DirectConversations_Communities_CommunityId",
                        column: x => x.CommunityId,
                        principalTable: "Communities",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_DirectConversations_Profiles_RecipientId_CommunityId",
                        columns: x => new { x.RecipientId, x.CommunityId },
                        principalTable: "Profiles",
                        principalColumns: new[] { "Id", "CommunityId" });
                    table.ForeignKey(
                        name: "FK_DirectConversations_Profiles_RequesterId_CommunityId",
                        columns: x => new { x.RequesterId, x.CommunityId },
                        principalTable: "Profiles",
                        principalColumns: new[] { "Id", "CommunityId" });
                });

            migrationBuilder.CreateTable(
                name: "DirectMessageBlocks",
                columns: table => new
                {
                    CommunityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BlockerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BlockedId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DirectMessageBlocks", x => new { x.CommunityId, x.BlockerId, x.BlockedId });
                    table.CheckConstraint("CK_DirectMessageBlocks_NotSelf", "[BlockerId] <> [BlockedId]");
                    table.ForeignKey(
                        name: "FK_DirectMessageBlocks_Profiles_BlockedId_CommunityId",
                        columns: x => new { x.BlockedId, x.CommunityId },
                        principalTable: "Profiles",
                        principalColumns: new[] { "Id", "CommunityId" });
                    table.ForeignKey(
                        name: "FK_DirectMessageBlocks_Profiles_BlockerId_CommunityId",
                        columns: x => new { x.BlockerId, x.CommunityId },
                        principalTable: "Profiles",
                        principalColumns: new[] { "Id", "CommunityId" });
                });

            migrationBuilder.CreateTable(
                name: "Documents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProfileId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CommunityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    StoragePath = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(260)", maxLength: 260, nullable: false),
                    SizeBytes = table.Column<int>(type: "int", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Documents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Documents_Profiles_ProfileId_CommunityId",
                        columns: x => new { x.ProfileId, x.CommunityId },
                        principalTable: "Profiles",
                        principalColumns: new[] { "Id", "CommunityId" });
                });

            migrationBuilder.CreateTable(
                name: "MemberReferences",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CommunityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequesterId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RecipientId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Relationship = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    YearsKnown = table.Column<int>(type: "int", nullable: true),
                    Statement = table.Column<string>(type: "nvarchar(600)", maxLength: 600, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RespondedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MemberReferences", x => x.Id);
                    table.CheckConstraint("CK_MemberReferences_NotSelf", "[RequesterId] <> [RecipientId]");
                    table.CheckConstraint("CK_MemberReferences_YearsKnown", "[YearsKnown] IS NULL OR [YearsKnown] BETWEEN 0 AND 80");
                    table.ForeignKey(
                        name: "FK_MemberReferences_Communities_CommunityId",
                        column: x => x.CommunityId,
                        principalTable: "Communities",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_MemberReferences_Profiles_RecipientId_CommunityId",
                        columns: x => new { x.RecipientId, x.CommunityId },
                        principalTable: "Profiles",
                        principalColumns: new[] { "Id", "CommunityId" });
                    table.ForeignKey(
                        name: "FK_MemberReferences_Profiles_RequesterId_CommunityId",
                        columns: x => new { x.RequesterId, x.CommunityId },
                        principalTable: "Profiles",
                        principalColumns: new[] { "Id", "CommunityId" });
                });

            migrationBuilder.CreateTable(
                name: "ProfileLinks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProfileId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CommunityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Url = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProfileLinks", x => x.Id);
                    table.CheckConstraint("CK_ProfileLinks_Kind", "[Kind] IN ('portfolio','linkedin','github','website','other')");
                    table.ForeignKey(
                        name: "FK_ProfileLinks_Profiles_ProfileId_CommunityId",
                        columns: x => new { x.ProfileId, x.CommunityId },
                        principalTable: "Profiles",
                        principalColumns: new[] { "Id", "CommunityId" });
                });

            migrationBuilder.CreateTable(
                name: "Testimonials",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProfileId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CommunityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AuthorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Body = table.Column<string>(type: "nvarchar(800)", maxLength: 800, nullable: true),
                    ImagePath = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Testimonials", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Testimonials_Profiles_AuthorId",
                        column: x => x.AuthorId,
                        principalTable: "Profiles",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Testimonials_Profiles_ProfileId_CommunityId",
                        columns: x => new { x.ProfileId, x.CommunityId },
                        principalTable: "Profiles",
                        principalColumns: new[] { "Id", "CommunityId" });
                });

            migrationBuilder.CreateTable(
                name: "MembershipApplications",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CommunityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UnitId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FullName = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    Email = table.Column<string>(type: "nvarchar(320)", maxLength: 320, nullable: false),
                    Phone = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Headline = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    Bio = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Skills = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Services = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    WantsPublicListing = table.Column<bool>(type: "bit", nullable: false),
                    PhotoPath = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    ReviewNote = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ReviewedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ReviewedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MembershipApplications", x => x.Id);
                    table.CheckConstraint("CK_MembershipApplications_FullName", "LEN([FullName]) BETWEEN 2 AND 120");
                    table.CheckConstraint("CK_MembershipApplications_Phone", "LEN([Phone]) BETWEEN 10 AND 20");
                    table.ForeignKey(
                        name: "FK_MembershipApplications_Communities_CommunityId",
                        column: x => x.CommunityId,
                        principalTable: "Communities",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_MembershipApplications_Profiles_ReviewedBy",
                        column: x => x.ReviewedBy,
                        principalTable: "Profiles",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_MembershipApplications_Units_UnitId_CommunityId",
                        columns: x => new { x.UnitId, x.CommunityId },
                        principalTable: "Units",
                        principalColumns: new[] { "Id", "CommunityId" });
                });

            migrationBuilder.CreateTable(
                name: "Memberships",
                columns: table => new
                {
                    ProfileId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UnitId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CommunityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UnitRole = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Since = table.Column<DateOnly>(type: "date", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    VerifiedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    VerifiedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    JoinedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Memberships", x => new { x.ProfileId, x.UnitId });
                    table.CheckConstraint("CK_Memberships_Status", "[Status] IN ('pending','verified','rejected')");
                    table.CheckConstraint("CK_Memberships_UnitRole", "[UnitRole] IN ('member','leader')");
                    table.ForeignKey(
                        name: "FK_Memberships_Profiles_ProfileId_CommunityId",
                        columns: x => new { x.ProfileId, x.CommunityId },
                        principalTable: "Profiles",
                        principalColumns: new[] { "Id", "CommunityId" });
                    table.ForeignKey(
                        name: "FK_Memberships_Profiles_VerifiedBy",
                        column: x => x.VerifiedBy,
                        principalTable: "Profiles",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Memberships_Units_UnitId_CommunityId",
                        columns: x => new { x.UnitId, x.CommunityId },
                        principalTable: "Units",
                        principalColumns: new[] { "Id", "CommunityId" });
                });

            migrationBuilder.CreateTable(
                name: "DirectConversationReads",
                columns: table => new
                {
                    ConversationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProfileId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LastReadAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DirectConversationReads", x => new { x.ConversationId, x.ProfileId });
                    table.ForeignKey(
                        name: "FK_DirectConversationReads_DirectConversations_ConversationId",
                        column: x => x.ConversationId,
                        principalTable: "DirectConversations",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_DirectConversationReads_Profiles_ProfileId",
                        column: x => x.ProfileId,
                        principalTable: "Profiles",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "DirectMessages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ConversationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SenderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Body = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DirectMessages", x => x.Id);
                    table.CheckConstraint("CK_DirectMessages_Body", "LEN(LTRIM(RTRIM([Body]))) BETWEEN 1 AND 2000");
                    table.ForeignKey(
                        name: "FK_DirectMessages_DirectConversations_ConversationId",
                        column: x => x.ConversationId,
                        principalTable: "DirectConversations",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_DirectMessages_Profiles_SenderId",
                        column: x => x.SenderId,
                        principalTable: "Profiles",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Invites",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CommunityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UnitId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Role = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    TokenHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UsedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    UsedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    InviteeEmail = table.Column<string>(type: "nvarchar(320)", maxLength: 320, nullable: true),
                    InviteeName = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    InviteePhone = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    InviteePhotoUrl = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    InviteePublicListing = table.Column<bool>(type: "bit", nullable: false),
                    ApplicationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Invites", x => x.Id);
                    table.CheckConstraint("CK_Invites_Role", "[Role] IN ('member','viewer')");
                    table.ForeignKey(
                        name: "FK_Invites_Communities_CommunityId",
                        column: x => x.CommunityId,
                        principalTable: "Communities",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Invites_MembershipApplications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "MembershipApplications",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Invites_Profiles_CreatedBy",
                        column: x => x.CreatedBy,
                        principalTable: "Profiles",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Invites_Profiles_UsedBy",
                        column: x => x.UsedBy,
                        principalTable: "Profiles",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Invites_Units_UnitId",
                        column: x => x.UnitId,
                        principalTable: "Units",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "DirectMessageReports",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ConversationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReporterId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MessageId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Details = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DirectMessageReports", x => x.Id);
                    table.CheckConstraint("CK_DirectMessageReports_Reason", "[Reason] IN ('spam','harassment','unsafe','other')");
                    table.CheckConstraint("CK_DirectMessageReports_Status", "[Status] IN ('open','reviewed','actioned','dismissed')");
                    table.ForeignKey(
                        name: "FK_DirectMessageReports_DirectConversations_ConversationId",
                        column: x => x.ConversationId,
                        principalTable: "DirectConversations",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_DirectMessageReports_DirectMessages_MessageId",
                        column: x => x.MessageId,
                        principalTable: "DirectMessages",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_DirectMessageReports_Profiles_ReporterId",
                        column: x => x.ReporterId,
                        principalTable: "Profiles",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUserClaims_UserId",
                table: "AspNetUserClaims",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUserLogins_UserId",
                table: "AspNetUserLogins",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "EmailIndex",
                table: "AspNetUsers",
                column: "NormalizedEmail");

            migrationBuilder.CreateIndex(
                name: "UserNameIndex",
                table: "AspNetUsers",
                column: "NormalizedUserName",
                unique: true,
                filter: "[NormalizedUserName] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Attestations_GuarantorUserId",
                table: "Attestations",
                column: "GuarantorUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Attestations_ProfileId_CommunityId",
                table: "Attestations",
                columns: new[] { "ProfileId", "CommunityId" });

            migrationBuilder.CreateIndex(
                name: "IX_Attestations_ProfileId_Status",
                table: "Attestations",
                columns: new[] { "ProfileId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Attestations_TokenHash",
                table: "Attestations",
                column: "TokenHash",
                unique: true,
                filter: "[TokenHash] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AuditLogs_CommunityId_At",
                table: "AuditLogs",
                columns: new[] { "CommunityId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_Communities_Slug",
                table: "Communities",
                column: "Slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ContactLogs_CommunityId_ProfileId",
                table: "ContactLogs",
                columns: new[] { "CommunityId", "ProfileId" });

            migrationBuilder.CreateIndex(
                name: "IX_ContactLogs_ProfileId",
                table: "ContactLogs",
                column: "ProfileId");

            migrationBuilder.CreateIndex(
                name: "IX_ContactLogs_ViewerId",
                table: "ContactLogs",
                column: "ViewerId");

            migrationBuilder.CreateIndex(
                name: "IX_DirectConversationReads_ProfileId",
                table: "DirectConversationReads",
                column: "ProfileId");

            migrationBuilder.CreateIndex(
                name: "IX_DirectConversations_Pair",
                table: "DirectConversations",
                columns: new[] { "CommunityId", "ParticipantLow", "ParticipantHigh" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DirectConversations_RecipientId_CommunityId",
                table: "DirectConversations",
                columns: new[] { "RecipientId", "CommunityId" });

            migrationBuilder.CreateIndex(
                name: "IX_DirectConversations_RecipientId_UpdatedAt",
                table: "DirectConversations",
                columns: new[] { "RecipientId", "UpdatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_DirectConversations_RequesterId_CommunityId",
                table: "DirectConversations",
                columns: new[] { "RequesterId", "CommunityId" });

            migrationBuilder.CreateIndex(
                name: "IX_DirectConversations_RequesterId_UpdatedAt",
                table: "DirectConversations",
                columns: new[] { "RequesterId", "UpdatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_DirectMessageBlocks_BlockedId_CommunityId",
                table: "DirectMessageBlocks",
                columns: new[] { "BlockedId", "CommunityId" });

            migrationBuilder.CreateIndex(
                name: "IX_DirectMessageBlocks_BlockerId_CommunityId",
                table: "DirectMessageBlocks",
                columns: new[] { "BlockerId", "CommunityId" });

            migrationBuilder.CreateIndex(
                name: "IX_DirectMessageReports_ConversationId",
                table: "DirectMessageReports",
                column: "ConversationId");

            migrationBuilder.CreateIndex(
                name: "IX_DirectMessageReports_MessageId",
                table: "DirectMessageReports",
                column: "MessageId");

            migrationBuilder.CreateIndex(
                name: "IX_DirectMessageReports_ReporterId",
                table: "DirectMessageReports",
                column: "ReporterId");

            migrationBuilder.CreateIndex(
                name: "IX_DirectMessageReports_Status_CreatedAt",
                table: "DirectMessageReports",
                columns: new[] { "Status", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_DirectMessages_ConversationId_CreatedAt",
                table: "DirectMessages",
                columns: new[] { "ConversationId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_DirectMessages_SenderId",
                table: "DirectMessages",
                column: "SenderId");

            migrationBuilder.CreateIndex(
                name: "IX_Documents_ProfileId_CommunityId",
                table: "Documents",
                columns: new[] { "ProfileId", "CommunityId" });

            migrationBuilder.CreateIndex(
                name: "IX_Invites_ApplicationId",
                table: "Invites",
                column: "ApplicationId",
                unique: true,
                filter: "[ApplicationId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Invites_CommunityId_CreatedAt",
                table: "Invites",
                columns: new[] { "CommunityId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Invites_CreatedBy",
                table: "Invites",
                column: "CreatedBy");

            migrationBuilder.CreateIndex(
                name: "IX_Invites_TokenHash",
                table: "Invites",
                column: "TokenHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Invites_UnitId",
                table: "Invites",
                column: "UnitId");

            migrationBuilder.CreateIndex(
                name: "IX_Invites_UsedBy",
                table: "Invites",
                column: "UsedBy");

            migrationBuilder.CreateIndex(
                name: "IX_MemberReferences_CommunityId",
                table: "MemberReferences",
                column: "CommunityId");

            migrationBuilder.CreateIndex(
                name: "IX_MemberReferences_OnePendingRequest",
                table: "MemberReferences",
                columns: new[] { "RequesterId", "RecipientId" },
                unique: true,
                filter: "[Status] = 'pending'");

            migrationBuilder.CreateIndex(
                name: "IX_MemberReferences_RecipientId_CommunityId",
                table: "MemberReferences",
                columns: new[] { "RecipientId", "CommunityId" });

            migrationBuilder.CreateIndex(
                name: "IX_MemberReferences_RecipientId_Status_CreatedAt",
                table: "MemberReferences",
                columns: new[] { "RecipientId", "Status", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_MemberReferences_RequesterId_CommunityId",
                table: "MemberReferences",
                columns: new[] { "RequesterId", "CommunityId" });

            migrationBuilder.CreateIndex(
                name: "IX_MemberReferences_RequesterId_Status_RespondedAt",
                table: "MemberReferences",
                columns: new[] { "RequesterId", "Status", "RespondedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_MembershipApplications_CommunityId_CreatedAt",
                table: "MembershipApplications",
                columns: new[] { "CommunityId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_MembershipApplications_OneOpenPerEmailUnit",
                table: "MembershipApplications",
                columns: new[] { "Email", "UnitId" },
                unique: true,
                filter: "[Status] IN ('pending','approved')");

            migrationBuilder.CreateIndex(
                name: "IX_MembershipApplications_ReviewedBy",
                table: "MembershipApplications",
                column: "ReviewedBy");

            migrationBuilder.CreateIndex(
                name: "IX_MembershipApplications_UnitId_CommunityId",
                table: "MembershipApplications",
                columns: new[] { "UnitId", "CommunityId" });

            migrationBuilder.CreateIndex(
                name: "IX_MembershipApplications_UnitId_Status_CreatedAt",
                table: "MembershipApplications",
                columns: new[] { "UnitId", "Status", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Memberships_CommunityId_UnitId",
                table: "Memberships",
                columns: new[] { "CommunityId", "UnitId" });

            migrationBuilder.CreateIndex(
                name: "IX_Memberships_ProfileId_CommunityId",
                table: "Memberships",
                columns: new[] { "ProfileId", "CommunityId" });

            migrationBuilder.CreateIndex(
                name: "IX_Memberships_UnitId_CommunityId",
                table: "Memberships",
                columns: new[] { "UnitId", "CommunityId" });

            migrationBuilder.CreateIndex(
                name: "IX_Memberships_UnitId_Status",
                table: "Memberships",
                columns: new[] { "UnitId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Memberships_VerifiedBy",
                table: "Memberships",
                column: "VerifiedBy");

            migrationBuilder.CreateIndex(
                name: "IX_ProfileLinks_ProfileId",
                table: "ProfileLinks",
                column: "ProfileId");

            migrationBuilder.CreateIndex(
                name: "IX_ProfileLinks_ProfileId_CommunityId",
                table: "ProfileLinks",
                columns: new[] { "ProfileId", "CommunityId" });

            migrationBuilder.CreateIndex(
                name: "IX_Profiles_CommunityId",
                table: "Profiles",
                column: "CommunityId");

            migrationBuilder.CreateIndex(
                name: "IX_Profiles_Phone",
                table: "Profiles",
                column: "Phone",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RefreshTokens_TokenHash",
                table: "RefreshTokens",
                column: "TokenHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RefreshTokens_UserId",
                table: "RefreshTokens",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_Testimonials_AuthorId",
                table: "Testimonials",
                column: "AuthorId");

            migrationBuilder.CreateIndex(
                name: "IX_Testimonials_ProfileId_CommunityId",
                table: "Testimonials",
                columns: new[] { "ProfileId", "CommunityId" });

            migrationBuilder.CreateIndex(
                name: "IX_Testimonials_ProfileId_Status",
                table: "Testimonials",
                columns: new[] { "ProfileId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Units_CommunityId_Name",
                table: "Units",
                columns: new[] { "CommunityId", "Name" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AspNetUserClaims");

            migrationBuilder.DropTable(
                name: "AspNetUserLogins");

            migrationBuilder.DropTable(
                name: "AspNetUserTokens");

            migrationBuilder.DropTable(
                name: "Attestations");

            migrationBuilder.DropTable(
                name: "AuditLogs");

            migrationBuilder.DropTable(
                name: "ContactLogs");

            migrationBuilder.DropTable(
                name: "DataProtectionKeys");

            migrationBuilder.DropTable(
                name: "DirectConversationReads");

            migrationBuilder.DropTable(
                name: "DirectMessageBlocks");

            migrationBuilder.DropTable(
                name: "DirectMessageReports");

            migrationBuilder.DropTable(
                name: "Documents");

            migrationBuilder.DropTable(
                name: "Invites");

            migrationBuilder.DropTable(
                name: "MemberReferences");

            migrationBuilder.DropTable(
                name: "Memberships");

            migrationBuilder.DropTable(
                name: "ProfileLinks");

            migrationBuilder.DropTable(
                name: "RefreshTokens");

            migrationBuilder.DropTable(
                name: "Testimonials");

            migrationBuilder.DropTable(
                name: "DirectMessages");

            migrationBuilder.DropTable(
                name: "MembershipApplications");

            migrationBuilder.DropTable(
                name: "DirectConversations");

            migrationBuilder.DropTable(
                name: "Units");

            migrationBuilder.DropTable(
                name: "Profiles");

            migrationBuilder.DropTable(
                name: "AspNetUsers");

            migrationBuilder.DropTable(
                name: "Communities");
        }
    }
}
