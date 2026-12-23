# Netrufy API (ASP.NET Core + SQL Server)

This replaces Supabase. It provides the database, sign-in, file storage, live updates and all
server logic that used to live in `supabase/migrations` (RLS policies, SQL functions) and
`supabase/functions` (edge functions). The `supabase/` folder is kept only as a reference.

| Was (Supabase)                 | Now                                                                    |
|--------------------------------|------------------------------------------------------------------------|
| Postgres tables + migrations   | EF Core entities (`Data/`) + migrations (`Data/Migrations/`), SQL Server |
| Row-level security policies    | Explicit checks in each endpoint, using `Services/AccessRules.cs`        |
| SQL functions / RPCs           | Endpoints in `Endpoints/`                                                |
| Edge functions                 | Endpoints in `Endpoints/`                                                |
| Supabase Auth                  | ASP.NET Identity + JWT access tokens + rotating refresh tokens          |
| Storage buckets                | `Services/FileStore.cs` (local disk; swap for blob storage if needed)   |
| Realtime channels              | SignalR hub at `/hubs/notifications`                                    |

## Run locally

Needs the .NET 10 SDK and SQL Server (LocalDB, which comes with Visual Studio, is the default).

```bash
cd api/Netrufy.Api
dotnet run                     # http://localhost:5080, creates/updates the database on start
```

Create your community and first admin account (replaces `seed_first_admin.sql`):

```bash
dotnet run -- seed-admin --email you@example.com --password "a-strong-password" \
  --name "Your Name" --phone 08012345678 --community "Winners Chapel" --slug winners-chapel --unit Choir
```

Then start the Angular app from the repo root with `npm start` and sign in.

Without an email provider configured, emails (account confirmation, password reset) are written
to the API's console log instead of being sent, so you can copy the link from there.

## Settings

Set these in `appsettings.json`, or (better for secrets) as environment variables, using `__` for
nesting, e.g. `Jwt__SigningKey`.

| Setting | What it is |
|---|---|
| `ConnectionStrings:Default` | SQL Server connection string |
| `Jwt:SigningKey` | **Required.** At least 32 random characters. Keep it secret. Changing it signs everyone out. |
| `App:BaseUrl` | Public address of the Angular app, used in invite, guarantor and email links |
| `App:ApiBaseUrl` | Public address of this API (optional; used for photo links) |
| `App:RequireConfirmedEmail` | `true` (default): new accounts must click the emailed link before signing in |
| `Cors:AllowedOrigins` | The app's address(es), only needed if the app and API are on different domains |
| `Email:From` + `Email:ResendApiKey` | Send email through Resend, or instead… |
| `Email:SmtpHost`/`SmtpPort`/`SmtpUser`/`SmtpPassword` | …send through any SMTP server |
| `Sms:TermiiApiKey` + `Sms:TermiiSenderId` | Termii SMS for guarantor codes |
| `Storage:RootPath` | Folder for uploaded photos |
| `Database:MigrateOnStartup` | `true` (default) applies database changes when the API starts |

## Deploying

The simplest setup is **one Azure App Service + one Azure SQL Database**:

1. Create an Azure SQL Database and copy its connection string.
2. Build the Angular app (`npm run build` from the repo root) and copy
   `dist/community-trust-app/browser/*` into `api/Netrufy.Api/wwwroot/`. The API then serves the app
   as well, so both share one address and no CORS setup is needed (`environment.prod.ts` already
   points the app at its own site).
3. Publish: `dotnet publish -c Release` and deploy the output to an App Service (Linux or Windows, .NET 10).
4. In the App Service configuration, set `ConnectionStrings__Default`, `Jwt__SigningKey`,
   `App__BaseUrl`, the email settings and the SMS settings.
5. Set `Storage__RootPath` to a folder under `/home` (for example `/home/data/storage`) so uploads
   survive restarts. Turn on **Web sockets** in the App Service settings for live updates.
6. Run the `seed-admin` command once against the production database (e.g. from your machine
   with `ConnectionStrings__Default` set to the Azure SQL connection string).

Any host that runs .NET works the same way (a VPS, Docker, other clouds); you can also keep the app
on Vercel and host only the API, by setting `apiUrl` in `src/environments/environment.prod.ts` and
`Cors:AllowedOrigins` to the Vercel address.

## Bringing data across from Supabase

`import-supabase` copies the Supabase project into this API's database and file storage:
- every account. Members keep their passwords, because `Auth/LegacyAwarePasswordHasher.cs` accepts Supabase's
  bcrypt hashes and upgrades them on the next sign-in.
- every table.
- the files in the `member-photos`, `applications` and `documents` buckets. Photo links are rewritten to `/api/files/...`.

Invite and guarantor links keep working because tokens use the same hashing.

1. Store the credentials as user-secrets, so they stay out of the repo and your shell history:
   ```bash
   cd api/Netrufy.Api
   dotnet user-secrets set "Supabase:DbConnection" "postgresql://postgres.<ref>:<password>@<pooler-host>:5432/postgres"
   dotnet user-secrets set "Supabase:Url" "https://<ref>.supabase.co"
   dotnet user-secrets set "Supabase:ServiceRoleKey" "<service_role key>"
   ```
   In the Supabase dashboard, use **Connect → Session pooler** for the connection string (the direct
   `db.<ref>.supabase.co` host is IPv6-only). The service_role key is under **Project Settings → API Keys**.
2. `dotnet run -- import-supabase --dry-run` reads everything and reports counts and problems. It changes nothing.
3. `dotnet run -- import-supabase` imports into an empty database.
   - `--replace` deletes everything in the target database first. Use it to re-run the import at cut-over.
   - `--skip-files` copies the data only, not the stored files.

The import runs as one transaction: it either completes or leaves the database unchanged. Sign-in sessions are not
copied, so everyone signs in once more after the switch. Run the import a final time just before you move people to
the new app, so nothing written to Supabase in the meantime is lost.
