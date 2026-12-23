using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Netrufy.Api;
using Netrufy.Api.Auth;
using Netrufy.Api.Data;
using Netrufy.Api.Endpoints;
using Netrufy.Api.Hubs;
using Netrufy.Api.Services;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

// ---------- settings
builder.Services.Configure<AppSettings>(config.GetSection("App"));
builder.Services.Configure<JwtSettings>(config.GetSection("Jwt"));
builder.Services.Configure<EmailSettings>(config.GetSection("Email"));
builder.Services.Configure<SmsSettings>(config.GetSection("Sms"));
builder.Services.Configure<StorageSettings>(config.GetSection("Storage"));
var jwt = config.GetSection("Jwt").Get<JwtSettings>() ?? new JwtSettings();
if (jwt.SigningKey.Length < 32)
    throw new InvalidOperationException("Set Jwt:SigningKey (at least 32 random characters), e.g. with the Jwt__SigningKey environment variable.");

// ---------- database and accounts
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlServer(config.GetConnectionString("Default"), sql => sql.EnableRetryOnFailure()));

builder.Services.AddIdentityCore<AppUser>(options =>
    {
        options.User.RequireUniqueEmail = true;
        options.Password.RequiredLength = 8;
        options.Password.RequireDigit = false;
        options.Password.RequireLowercase = false;
        options.Password.RequireUppercase = false;
        options.Password.RequireNonAlphanumeric = false;
        options.Password.RequiredUniqueChars = 1;
        options.Lockout.AllowedForNewUsers = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    })
    .AddEntityFrameworkStores<AppDbContext>()
    .AddDefaultTokenProviders();
builder.Services.Configure<DataProtectionTokenProviderOptions>(options => options.TokenLifespan = TimeSpan.FromHours(24));
builder.Services.AddScoped<IPasswordHasher<AppUser>, LegacyAwarePasswordHasher>();
// Keys live in the database so email and reset links keep working across restarts and servers.
builder.Services.AddDataProtection().PersistKeysToDbContext<AppDbContext>().SetApplicationName("netrufy");

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
{
    options.MapInboundClaims = false;
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidIssuer = jwt.Issuer,
        ValidAudience = jwt.Audience,
        IssuerSigningKey = jwt.Key(),
        NameClaimType = JwtRegisteredClaimNames.Sub,
        ClockSkew = TimeSpan.FromSeconds(30),
    };
    // Browsers cannot set headers on WebSockets, so SignalR sends the token in the query string.
    options.Events = new JwtBearerEvents
    {
        OnMessageReceived = context =>
        {
            var token = context.Request.Query["access_token"];
            if (!string.IsNullOrEmpty(token) && context.HttpContext.Request.Path.StartsWithSegments("/hubs"))
                context.Token = token;
            return Task.CompletedTask;
        },
    };
});
builder.Services.AddAuthorization();

// ---------- app services
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<TokenService>();
builder.Services.AddScoped<AccessRules>();
builder.Services.AddScoped<Billing>();
builder.Services.AddScoped<FileUrls>();
builder.Services.AddScoped<Notifier>();
builder.Services.AddSingleton<IFileStore, LocalFileStore>();
builder.Services.AddHttpClient<IEmailSender, EmailSender>();
builder.Services.AddHttpClient<ISmsSender, TermiiSmsSender>();

// The Angular models use snake_case (full_name, community_id …), as Supabase returned them.
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower);
builder.Services.AddSignalR().AddJsonProtocol(options => options.PayloadSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower);
builder.Services.AddSingleton<IUserIdProvider, SubjectUserIdProvider>();

var allowedOrigins = config.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
    policy.WithOrigins(allowedOrigins).AllowAnyHeader().AllowAnyMethod().AllowCredentials()));

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, token) =>
    {
        context.HttpContext.Response.ContentType = "application/json";
        await context.HttpContext.Response.WriteAsync("{\"error\":\"Too many requests. Wait a minute and try again.\"}", token);
    };
    static string ClientIp(HttpContext context) => context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    options.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(ClientIp(context),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1) }));
    options.AddPolicy("public", context => RateLimitPartition.GetFixedWindowLimiter(ClientIp(context),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1) }));
});

// Hosts such as Azure App Service sit behind a proxy; this restores the real client IP and https scheme.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

var app = builder.Build();

if (args.FirstOrDefault() == "seed-admin")
    return await SeedAdminCommand.RunAsync(app.Services, args);
if (args.FirstOrDefault() == "import-supabase")
    return await ImportSupabaseCommand.RunAsync(app.Services, args);
if (args.FirstOrDefault() == "set-plan")
    return await SetPlanCommand.RunAsync(app.Services, args);

if (config.GetValue("Database:MigrateOnStartup", true))
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
}

app.UseForwardedHeaders();
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
    {
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsync("{\"error\":\"Unexpected error.\"}");
    }));
    app.UseHsts();
}
app.UseCors();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/api/health", () => Results.Ok(new { ok = true }));
app.MapAuthEndpoints();
app.MapProfileEndpoints();
app.MapDirectoryEndpoints();
app.MapFileEndpoints();
app.MapInviteEndpoints();
app.MapApplicationEndpoints();
app.MapAdminEndpoints();
app.MapChurchEndpoints();
app.MapTrustEndpoints();
app.MapGuarantorEndpoints();
app.MapMessageEndpoints();
app.MapHub<NotificationsHub>("/hubs/notifications");

// Optional single deployment: copy the Angular build into wwwroot and this API serves the app too.
if (Directory.Exists(Path.Combine(app.Environment.ContentRootPath, "wwwroot")))
{
    app.UseDefaultFiles();
    app.UseStaticFiles();
    app.MapFallbackToFile("index.html");
}

await app.RunAsync();
return 0;

public partial class Program;
