# ObjeX — AI Context

Self-hosted blob storage built with Clean Architecture in .NET 11.

---

## Project Layout

```
src/
├── ObjeX.Api/           # ASP.NET Core host — Program.cs (composition only), Startup/, Endpoints/, Middleware/, Auth/, Jobs/
│   ├── Endpoints/       # AccountEndpoints, DownloadEndpoints, UploadEndpoints, PresignEndpoints
│   │   └── S3Endpoints/ # S3BucketEndpoint, S3ObjectEndpoint, S3MultipartEndpoint, S3PostObjectEndpoint
│   ├── Middleware/      # SigV4AuthMiddleware, SecurityHeadersMiddleware
│   ├── Auth/            # HangfireAuthorizationFilter
│   ├── Jobs/            # JobDefinitions (the recurring jobs: id, name, default cron, setting), HangfireJobMonitor (IJobMonitor: recurring jobs, recent runs, run details, run now, retry, delete, results in words), HangfireJobScheduler (IJobScheduler: save, reset, apply), JobCron (Cronos check)
│   ├── Options/         # ServerOptions (ports), ReverseProxyOptions, AuthOptions (lockout, RememberMeDays), DatabaseOptions, LogOptions (log file), MetricsOptions (/metrics on or off, Bearer token), SearchOptions (PostgreSQL search index on or off), StorageOptions (blob root, upload cap, min free disk), SeedOptions
│   ├── Startup/         # ServiceCollectionExtensions (AddObjeX* per concern), DatabaseInitializer (migrate, pragmas, roles, admin, seeding), BackgroundJobs (Hangfire wiring, recurring schedule, stale-job prune), SearchIndexBuilder (PostgreSQL search index after start, its state as ISearchIndex), NoSearchIndex (SQLite)
│   ├── Components/      # App.razor (host document), _Imports.razor
│   ├── wwwroot/         # tokens.css (design tokens, the only file with colour values), app.css (fonts, document base, Radzen grid/dialog/notification styles), favicons, fonts/, site.webmanifest
│   ├── S3/              # S3Pipeline (the S3 port's request pipeline), SigV4Parser, SigV4Signer, S3Xml, S3Errors, S3Subresources (501 for unsupported ?acl, ?tagging, …), ObjectHeaders (stored x-amz-meta-* and system headers), Preconditions (conditional writes), ContinuationToken, CopySourceRange, LimitedStream (UploadPartCopy), S3RequestBody, AwsChunkedStream, ObjectDeletion, StorageQuota, ContentMd5
│   └── Metrics/         # ObjeXMetrics, BucketMetricsSyncJob
├── ObjeX.Core/          # Domain — zero framework dependencies
│   ├── Interfaces/      # IMetadataService, IObjectStorageService, IStagedBlob, IStorageQuotaService, IStorageSpaceService, IKeyGate, IJobMonitor, IJobScheduler, ISearchIndex, IHashService, IHasTimestamps
│   ├── Models/          # Bucket, BlobObject, S3Credential, User, AuditEntry, ListObjectsResult, MultipartUpload, MultipartUploadPart, SystemSettings, JobSchedule
│   ├── Utilities/       # HashingStream (MD5 passthrough for ETag computation during upload), PresignedUrlGenerator, S3Conventions (region, addressing style), InlineMediaTypes (download/preview allowlist), ETags (multipart ETag detection)
│   └── Validation/      # BucketNameValidator (GetValidationError)
├── ObjeX.Infrastructure/
│   ├── Data/            # ObjeXDbContext (EF Core + SQLite, extends IdentityDbContext<User>)
│   ├── Hashing/         # Sha256HashService
│   ├── Health/          # BlobStorageHealthCheck
│   ├── Jobs/            # CleanupOrphanedBlobsJob, VerifyBlobIntegrityJob, CleanupAbandonedMultipartJob, RecountBucketStatsJob (Hangfire job classes)
│   ├── Metadata/        # EfCoreMetadataService (SQLite and PostgreSQL alike)
│   ├── Migrations/      # EF Core migrations
│   ├── Options/         # S3Options (PublicUrl), DefaultAdminOptions — here, not in Api, because Web needs them and cannot reference Api
│   └── Storage/         # FileSystemStorageService, StorageSpaceService (free disk of the blob volume)
├── ObjeX.Migrations.PostgreSql/  # PostgreSQL-specific EF Core migrations
├── ObjeX.Tests/         # xUnit v3 on Microsoft.Testing.Platform (`global.json` `test.runner`, run `dotnet test --solution ObjeX.slnx`) — unit (Core validators, hashing) + integration (WebApplicationFactory, real SQLite, or PostgreSQL with OBJEX_TEST_POSTGRES)
│   ├── Unit/            # BucketNameValidator, ObjectKeyValidator, HashingStream, Sha256HashService, StorageSpaceStatus, ETags, CustomMetadata, InlineMediaTypes, S3ClientSnippets, TextPreview, BrowserTimeZone, CronText, CronPreset, JobCron, AppVersion, SearchPattern, UploadQueue, UploadText, UiRules (design rules, reads the UI sources as text), ThemeMode, RelativeTime, LoginTarget (return URL and start page), CredentialUsage, RangeSelection, UiPreferences (classes on `<html>`, cookie filter), PaletteMatch, SearchIndexText
│   └── Integration/     # S3 API round-trips, S3 conformance and pagination, auth, multipart, quotas, storage space, resilience, cookie auth, browser upload (UiSession: login cookie plus antiforgery token), health, styleguide, background jobs and the Hangfire dashboard
└── ObjeX.Web/           # Razor class library: components, pages, dialogs, layout — no host, no wwwroot
    ├── Helpers/         # FileHelper, AppVersion, S3ClientSnippets, TextPreview, CustomMetadata, CronText (cron in words), CronPreset (daily and weekly presets ↔ cron), JobRunText, SearchIndexText (the search index card in words), UploadQueue (browser uploads: keys, state, totals), UploadText (the upload panel in words), RelativeTime ("12 min ago", null from a week on), StartPages (start pages by role, checked by the login endpoint), CredentialUsage ("Never used" a week after creation, "Unused 90+ days"), RangeSelection (Shift-click ranges in the order on screen), PaletteMatch (command palette ranking), LoginTarget (the page a login returns to)
    ├── Services/        # ThemeMode (objex-theme cookie → Radzen theme and token mode class), BrowserTimeZone (the circuit's browser zone, set by Routes from the objex-tz cookie), UiPreferences (theme, sidebar collapse and width, compact rows, system font, 12-hour clock, relative times, start page: one cookie each, loaded by Routes, Changed event; `HtmlClass` for `<html>`), CommandPaletteState (opens the palette from the sidebar, spells ⌘K or Ctrl K), UiClock (one 30 s timer per circuit for text that ages)
    └── Components/      # Routes, RedirectToLogin, S3ConnectSnippets
        ├── Pages/       # Dashboard, Buckets, Objects, Settings, Login, NotFound, Users, ChangePassword, AuditLog, Jobs, Error, Profile, Styleguide (Development only)
        ├── Dialogs/     # CreateBucketDialog, UploadObjectDialog, CreateS3CredentialDialog, ShowS3CredentialDialog, CreateFolderDialog, CreateUserDialog, ShowUserPasswordDialog, ChangeOwnerDialog, FilePreviewDialog, FileMetadataDialog, PresignedUrlDialog, S3ConnectDialog, ConfirmDialog, SetQuotaDialog, EditJobDialog
        ├── Layout/      # MainLayout, NavMenu, SidebarFooter, EmptyLayout, ReconnectModal
        └── Ui/          # the UI library: Ox* components with scoped CSS, OxEnums.cs (enums, OxSizes)
```

Outside `src/`: `tests/s3-conformance/` (harness that runs ceph/s3-tests against the checkout), `deploy/` (compose files, Helm chart), `docs/` (configuration, API, architecture).

`docs/architecture.md` holds the architecture, sequence, ER and state diagrams. Source is `docs/diagrams/objex.mmd` (one diagram per `%%% Title` section); `docs/diagrams/render.sh` regenerates the committed SVGs, `docs/diagrams/index.html` is a live viewer. Update the diagrams when a flow they show changes.

---

## Architecture Rules

- **ObjeX.Core** depends on the BCL plus `Microsoft.AspNetCore.Identity.EntityFrameworkCore`, only because `User` extends `IdentityUser`. Add no other package.
- **ObjeX.Infrastructure** implements Core interfaces. Never reference Api or Web. Internals are visible to `ObjeX.Tests` (`InternalsVisibleTo`).
- **ObjeX.Api** wires everything together. `Program.cs` only composes: typed options → `Startup/ServiceCollectionExtensions` (`AddObjeXDatabase/Storage/Identity/Blazor`, `AddObjeXBackgroundJobs`, `AddS3Api`) → `DatabaseInitializer` → pipeline. No business logic here.
- **ObjeX.Web** references both `ObjeX.Core` and `ObjeX.Infrastructure` (for `ObjeXDbContext` injection in Blazor components).
- New storage backends → implement `IObjectStorageService`. New metadata stores → implement `IMetadataService`. No other changes needed.

---

## Authentication & Authorization

### Overview — Dual Auth

ObjeX uses **two authentication mechanisms** operating independently:

| Mechanism | Scheme name | Used by |
|---|---|---|
| Cookie (ASP.NET Core Identity) | `Identity.Application` | Browser / Blazor UI |
| AWS Signature V4 | `"SigV4"` (custom middleware) | S3 clients on port 9000 |

The cookie is the default for the browser. S3 clients on port 9000 authenticate via AWS Sig V4 — no cookie, no `X-API-Key`.

### Ports and Pipelines

Ports come from `Server:UiPort` (default 9001) and `Server:S3Port` (default 9000) — `ObjeX.Api/Options/ServerOptions.cs`. Kestrel listeners are defined in code, so `ASPNETCORE_URLS` is ignored; do not set it anywhere. A request is dispatched by the TCP port it arrived on (`Connection.LocalPort`), never by the Host header — S3 clients sign the Host header, and behind a proxy it carries no port.

```
Shared (both ports)
  UseForwardedHeaders      ← only if ReverseProxy:Enabled (X-Forwarded-For/Proto from trusted proxies)
  UseSerilogRequestLogging
  UseHttpMetrics           ← only if Metrics:Enabled
  app.Use(...)             ← security headers (X-Content-Type-Options, X-Frame-Options, etc.)
  UseS3Api(s3Port)         ← terminal: S3-port requests enter the S3 pipeline and never continue below

S3 pipeline (ObjeX.Api/S3/S3Pipeline.cs — own ApplicationBuilder, own routing, invisible to the UI port)
  UseExceptionHandler      ← S3 XML InternalError 500
  UseCors("S3")            ← permissive CORS for S3 clients only; the UI port has no CORS (same-origin)
  SigV4AuthMiddleware      ← validates Sig V4, sets context.User; S3 XML error + short-circuit on failure
  UseRouting / UseAuthorization / MapGroup("/").RequireAuthorization() with the S3 endpoints
  Run                      ← fallback S3 XML 404 — nothing on this port answers with HTML or an empty body

UI pipeline (everything else)
  UseExceptionHandler      ← JSON 500 (Development: developer exception page)
  UseWhen(/styleguide)     ← outside Development only: plain 404, ahead of the status code pages
  UseWhen(!api, !metrics)  ← UseStatusCodePagesWithRedirects("/not-found") — only browser paths, never /api, /metrics, /_framework or /_content
  UseResponseCompression   ← zstd, Brotli, gzip (zstd is on by default since ASP.NET Core 11)
  UseStaticFiles
  UseRouting               ← explicit, so routing runs after the port split (WebApplication would otherwise insert it first)
  UseAuthentication        ← Identity cookie handler, sets context.User for cookie sessions
  UseAuthorization         ← enforces policies on the already-resolved context.User
  UseAntiforgery
  UseHangfireDashboard     ← Admin only (HangfireAuthorizationFilter), "Back to site" → /jobs
  health, metrics, Blazor, /api/*, /account/*
```

The S3 pipeline is a fresh `ApplicationBuilder`, not an `app.MapWhen` branch: a branch of `app` shares the global endpoint route builder, and UI endpoints would match inside it. Integration tests select the pipeline with the `X-ObjeX-Test-Port` header (see `ObjeXFactory`), because TestServer has no sockets and `LocalPort` is always 0.

### HTTP Security Headers

Set by `UseSecurityHeaders()` (`Middleware/SecurityHeadersMiddleware.cs`), in the part of the pipeline shared by both ports:

| Header | Value | Condition |
|--------|-------|-----------|
| `Server` | removed | `AddServerHeader = false` on Kestrel |
| `X-Powered-By` | removed | `ctx.Response.Headers.Remove(...)` |
| `X-Content-Type-Options` | `nosniff` | always |
| `X-Frame-Options` | `SAMEORIGIN` | always |
| `X-Permitted-Cross-Domain-Policies` | `none` | always |
| `Referrer-Policy` | `strict-origin-when-cross-origin` | always |
| `Strict-Transport-Security` | `max-age=63072000; includeSubDomains` | non-dev only |

CSP is intentionally omitted — Blazor Server requires inline scripts and a SignalR WebSocket (`ws://`/`wss://`), making a safe policy non-trivial. Deferred.

`GET /api/objects/{bucket}/{*key}` applies its own media-type allowlist, because the stored `Content-Type` is chosen by whoever uploaded the object. Only the allowlist in `InlineMediaTypes` (`ObjeX.Core/Utilities`: `image/png|jpeg|gif|webp|avif|bmp|x-icon`, `video/*`, `audio/*`, `application/pdf`, `text/plain`, compared on the media type with parameters stripped) is served inline; the preview gate in `Objects.razor` and `FilePreviewDialog` reads the same list, plus the text types of `TextPreview.IsTextLike`, which the dialog loads through storage rather than the endpoint; everything else — `text/html`, `image/svg+xml`, `application/octet-stream` — becomes `application/octet-stream` with `Content-Disposition: attachment`. Inline responses also carry `Content-Security-Policy: sandbox`, except PDFs, which Chrome's viewer refuses to render in a sandboxed document and which cannot script the parent DOM anyway.

`SigV4AuthMiddleware` (`ObjeX.Api/Middleware/`) runs inside the S3 pipeline (`S3Pipeline.UseS3Api`), i.e. for every request arriving on `Server:S3Port`. It: parses the `Authorization: AWS4-HMAC-SHA256 ...` header (or presigned query params), looks up the `AccessKeyId` in `db.S3Credentials`, validates the HMAC-SHA256 signature, refuses any `x-amz-*` header the signature does not cover (403 AccessDenied, as AWS; `x-amz-cf-id` from CloudFront is exempt), checks timestamp freshness (±15 min, presigned URLs use `X-Amz-Expires`), verifies the payload hash against `x-amz-content-sha256` — only that branch calls `EnableBuffering()`, so `UNSIGNED-PAYLOAD`, `STREAMING-*`, presigned and POST Object bodies are never spilled to a temp file — then sets `context.User` to a `ClaimsIdentity` with scheme `"SigV4"`. Returns S3 XML error responses on failure.

### 401 vs 302 for API Paths

By default, cookie auth challenges redirect to the login page (302). For API endpoints this is wrong — external clients expect 401. Two fixes are applied:

1. **`ConfigureApplicationCookie`** in `Startup/ServiceCollectionExtensions.AddObjeXIdentity` overrides `OnRedirectToLogin` and `OnRedirectToAccessDenied`: if `Request.Path.StartsWithSegments("/api")`, sets `StatusCode = 401` and returns without redirecting.

2. **`UseStatusCodePagesWithRedirects`** is wrapped in `app.UseWhen(ctx => !ctx.Request.Path.StartsWithSegments("/api"), ...)` so it only intercepts non-API responses. Without this, the 401 would be caught by the status code middleware and redirected to `/not-found`, which then redirects to login.

### Authorization

No named policies are defined. S3 endpoints use `.RequireAuthorization()` on the route group (default policy = require authenticated user). Both auth mechanisms set `context.User` before `UseAuthorization` runs, so the default policy just checks `IsAuthenticated`.

### ASP.NET Core Identity Setup

- `User` model in `ObjeX.Core/Models/` extends `IdentityUser`
- `ObjeXDbContext` extends `IdentityDbContext<User>`
- Roles: `Admin`, `Manager`, `User` — all three seeded on every startup (idempotent). See role table below.
- Role hierarchy: Admin (1, permanent singleton) → Manager (0–N, promoted by Admin) → User (default)
  - **Admin**: full access, user management, role promotion, Settings incl. presigned URLs + storage quotas + search index status (read only), Jobs page and Hangfire dashboard, all buckets, unlimited storage by default
  - **Manager**: Users page, Settings incl. presigned URLs + storage quotas, all buckets — manages accounts with the role User only (create, reset password, deactivate, delete, quota; `Helpers/UserRules`, checked again in each handler), cannot promote/demote roles, no Jobs page, unlimited storage by default
  - **User**: S3 credentials, dark mode, own buckets only, subject to global storage quota (configurable in Settings)
- Password requirements relaxed for MVP (min 4 chars, no complexity rules)
- Account lockout: `Auth:Lockout:MaxFailedAttempts` (default 5) failed logins lock the account for `Auth:Lockout:DurationMinutes` (default 5). Per account, failures only, enforced by Identity via `lockoutOnFailure: true` in `AccountEndpoints`. No IP-based rate limiting by design — CGNAT and shared proxies put many users behind one IP. A locked account shows as `Locked` on the Users page; **Unlock** is the first entry of the row's menu (Admin on any row including its own, Manager on User rows) that clears `LockoutEnd` and resets the failed-attempt count. `Auth:RememberMeDays` (default 30) is the cookie lifetime for logins that tick "Stay signed in".
- Email flows are no-ops — no `IEmailSender` registered, no email verification
- Data protection keys (login cookie, antiforgery) live in the `data_protection_keys` table: `PersistKeysToDbContext<ObjeXDbContext>` with application name `ObjeX` in `AddObjeXDatabase`. The container has no user profile, so the default store would keep them in memory and every restart would sign everyone out. Stored without an XML encryptor, the same trust boundary as `SecretAccessKey`; the `No XML encryptor configured` warning on key creation is expected

**Default admin** (created by `DatabaseInitializer` when no user has the Admin role, so a renamed admin is never recreated; an existing user is never modified; seeded resources and the buckets of a deleted user go to the Admin found by role):
```
Username: admin  (or DefaultAdmin:Username in config)
Email:    admin@objex.local  (or DefaultAdmin:Email)
Password: admin  (or DefaultAdmin:Password)
```
When the configured password equals the built-in default, the admin is created with `MustChangePassword = true` and lands on `/change-password` after the first login. `TemporaryPasswordExpiresAt` stays null, so a fresh install cannot lock itself out. A password set via `DefaultAdmin:Password` is not forced. Integration tests that log in as `admin/admin` therefore get a redirect to `/change-password`, not to `returnUrl`.

⚠️ Change this in production via `appsettings.json` or environment variables.

### Login / Logout

Blazor Server cannot set HTTP cookies — the SignalR response is already committed by the time component code runs. Auth actions that touch cookies are therefore handled by **real HTTP endpoints**, not Blazor components:

```
POST /account/login   ← HTML form POST; sets Identity cookie; redirects to returnUrl, else to the start page
POST /account/change-password ← forced first password (form from ChangePassword.razor, antiforgery token); resets it and reissues the cookie with RefreshSignInAsync
GET  /account/logout  ← clears Identity cookie; redirects to /login
```

The login endpoint accepts `login` (username or email — detected by `@` presence), `password`, and `returnUrl` form fields. On failure it redirects back to `/login?error=1&login={value}` so the form can pre-fill the username; `&msg=` carries a specific reason for locked, deactivated, or temporary-password-expired accounts. A ticked "Stay signed in" checkbox sends `rememberMe=true`. The endpoint checks the password with `CheckPasswordSignInAsync`, then calls `SignInAsync` with `IsPersistent = rememberMe` and `ExpiresUtc = now + Auth:RememberMeDays`. Unticked logins get a session cookie on the 60-minute sliding lifetime. Sliding renewal reuses the ticket's own lifetime (`ExpiresUtc - IssuedUtc`), so remembered sessions keep renewing at `RememberMeDays`. Every login POST also sets the `objex-remember` cookie (`1` or `0`, one year, HttpOnly) with the last choice; `Login.razor` reads it while prerendering and carries the value into the interactive render through `PersistentComponentState`, because `HttpContext` is null inside the circuit. After a successful login `LoginTarget.Local` (`ObjeX.Web/Helpers`) decides the target: `RedirectToLogin` sends the absolute URL of the page, so a URL on the request's host becomes its path and query; another host, control characters (browsers drop tab and newline from a `Location`, so `/\t/evil.example` would become `//evil.example`), `/` and `/not-found` (where an anonymous request for an Admin page ends up) count as no particular page, and the start page from the `objex-start` cookie applies (`StartPages.Resolve`: only listed paths, only for the user's roles, else `/`). `Login.razor` sends a user who is already signed in through the same check.

`Login.razor` uses `@layout EmptyLayout` and `[AllowAnonymous]`. It renders a plain HTML `<form method="post" action="/account/login">` — not a Blazor event handler. The fields are `OxTextInput` without `ValueChanged`, so they are plain form inputs and the password never travels over the circuit. It shows a Radzen toast notification on error (detected via `?error=1` query param in `OnAfterRenderAsync`).

### Blazor Global Route Protection

All pages using `MainLayout` are protected via `<AuthorizeView>` in `MainLayout.razor`. The `<Authorized>` branch renders the layout; `<NotAuthorized>` renders `<RedirectToLogin />`. `AuthorizeRouteView` alone is insufficient without per-page `[Authorize]` — `AuthorizeView` in the layout is the actual gate.

`RedirectToLogin.razor` calls `Navigation.NavigateTo("/login?returnUrl=...", forceLoad: true)` — `forceLoad: true` is required to escape the SignalR context and do a real page load.

`AddCascadingAuthenticationState()` is registered in DI (`Startup/ServiceCollectionExtensions.AddObjeXBlazor`). Do not use the `<CascadingAuthenticationState>` wrapper component — it cannot cascade to interactive children from a static SSR parent. Components read the user from `[CascadingParameter] Task<AuthenticationState> AuthState`, never from `AuthenticationStateProvider` directly (analyzer BL0013): the cascade follows `AuthenticationStateChanged`.

`Auth/RevalidatingIdentityStateProvider` is the circuit's `AuthenticationStateProvider`: every minute it checks that the account still exists, is not deactivated and has the security stamp of the circuit's principal (role change, password reset and deactivation update it); otherwise the layout redirects to login. The cookie's `SecurityStampValidator` uses the same one-minute interval, so `/api/*` follows within a minute too.

### S3Credential Model (`ObjeX.Core/Models/S3Credential.cs`)

```csharp
public class S3Credential : IHasTimestamps {
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string Name { get; set; }
    public required string AccessKeyId { get; set; }      // "OBX" + 17 random uppercase alphanumeric (20 chars total)
    public required string SecretAccessKey { get; set; }  // 40 random bytes → base64url (~54 chars); stored plain — required for HMAC
    public required string UserId { get; set; }
    public User? User { get; set; }
    public DateTime? LastUsedAt { get; set; }
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
```

**Credential generation:** use `S3Credential.Create(name, userId)` — returns `(S3Credential entity, string secretAccessKey)`. The secret is returned to the caller once (shown in UI) and stored in the DB plain — **this is intentional**: HMAC-SHA256 signing requires the original secret; a hashed version cannot be used for verification.

**Why plain storage:** AWS itself stores secret access keys in plain (or symmetrically encrypted) form. The security model is: protect the DB (encryption at rest, access control), not hash the secret. A hashed secret is incompatible with Sig V4.

EF Core `.ValueGeneratedNever()` on `Id`. Unique index on `AccessKeyId`.

### Hangfire Dashboard Auth

The Hangfire dashboard is mapped at `/hangfire` in every environment (`Program.cs`) for what the Jobs page does not cover (queues, servers, bulk actions). The Jobs page header links to it, a run's details page links to the run in it, and the dashboard's "Back to site" returns to `/jobs` (`AppPath`). An anonymous or non-admin request is refused, and the status code pages turn that into the `/not-found` redirect. `HangfireAuthorizationFilter` (`ObjeX.Api/Auth/`) requires `IsInRole("Admin")` on the cookie-authenticated user; there is no localhost bypass. Covered by `HangfireDashboardTests`.

---

## Background Jobs (Hangfire)

Hangfire is wired in `ObjeX.Api` only. Job classes live in `ObjeX.Infrastructure/Jobs/` — no job logic in the API layer.

**Packages (ObjeX.Api only):** `Hangfire.Core`, `Hangfire.AspNetCore`, `Hangfire.Storage.SQLite`, `Cronos` (Hangfire embeds it internally, so cron checks need the package itself). `Hangfire.Storage.SQLite` goes through sqlite-net, which still pulls the SQLitePCLRaw 2 native library; EF Core 11 ships SQLitePCLRaw 3 with a native library of the same name. `ObjeX.Api.csproj` pins `sqlite-net-pcl` 1.11, which ships its own `libe_sqlite3` in `SourceGear.sqlite3`. It references `SQLitePCLRaw.lib.e_sqlite3` and `SourceGear.sqlite3` with `ExcludeAssets="all"`, so only EF's `libe_sqlite3` (package `SQLite`) ships and sqlite-net runs on the shared 3.x provider.

**Storage:** Hangfire reuses the same `objex.db` SQLite file. Note: `Hangfire.Storage.SQLite` takes a **file path** (`/path/objex.db`), not an EF Core connection string (`Data Source=...`). `DatabaseOptions.SqliteFilePath` carries that absolute path; `BackgroundJobs.AddObjeXBackgroundJobs` (`Startup/`) passes it to `UseSQLiteStorage`, or uses `UsePostgreSqlStorage` for PostgreSQL.

**Recurring schedule and pruning:** `JobDefinitions` (`Api/Jobs/`) lists the four jobs below with id, name, default cron (UTC) and their setting, if they have one. `BackgroundJobs.RegisterRecurringJobs(app.Services)` declares each of them on its stored schedule (`job_schedules` row) or its default through `HangfireJobScheduler.Apply`, then removes every recurring job Hangfire still holds in storage that this version does not declare. Without that, a removed or renamed job class stays in storage and fails to load on every scheduler tick. A disabled job is declared with `Cron.Never()`, never removed, so its last run stays visible and Run now still works. A stored row this host cannot apply never stops the start: a zone the host does not know runs the cron in UTC, a cron Hangfire refuses runs the default schedule (a database moved from another host, or edited by hand). `HangfireJobScheduler.Resolve` decides this in one place for the start, the save and the monitor: `RecurringJobStatus.Cron` and `TimeZone` are the schedule Hangfire runs, `Warning` says why it differs from the stored row. The log, a warning icon in the Schedule column and an alert in `EditJobDialog` show it; Save is enabled right away so one click stores a schedule the host can run. Covered by `BackgroundJobsTests`.

**Schedules and settings:** the Admin edits a job on `/jobs` (Edit schedule in the row, `EditJobDialog`): enabled, daily or weekly with day and time, or a custom five-field cron, plus the job's setting. `IJobScheduler` (`ObjeX.Core/Interfaces`) is implemented by `HangfireJobScheduler` (singleton, `IDbContextFactory`). `SaveAsync` checks cron and zone with Cronos (`JobCron`; `ArgumentException` for an invalid or never-firing cron, an unknown zone or a setting out of range, nothing is stored), writes the `JobSchedule` row, the setting in `SystemSettings` (a value equal to the default is stored as null) and an `UpdateJobSchedule` audit entry with old → new in one `SaveChanges`, then calls `AddOrUpdate` with `RecurringJobOptions.TimeZone`. The dialog saves in the browser's zone (`BrowserTimeZone`), so "Sunday 04:00" stays 04:00 across daylight saving time; the defaults stay UTC. `Helpers/JobScheduleDraft` holds the dialog's schedule: presets are shown and saved in the browser's zone, filled from the next run (`CronPreset.Read`), or from the cron itself when the job's zone is the browser's (a spring-forward day can move the next run); a custom cron keeps the zone it is read in, named in the field hint. Until the schedule itself is edited, Save sends the job's own cron and zone, so changing only Enabled or the setting never moves the job. Save stays disabled until a field changes. `ResetAsync` deletes the row, clears the setting and writes `ResetJobSchedule`. The jobs read their setting from `SystemSettings` when they run. Covered by `JobSchedulerTests`, `JobMonitorScheduleTests`, `JobParameterTests`, `JobCronTests`, `CronPresetTests`.

**Retention:** `WithJobExpirationTimeout(BackgroundJobs.RunRetention)` in `AddObjeXBackgroundJobs` keeps succeeded and deleted runs 30 days instead of Hangfire's one day, so the Jobs page still shows the last run of a weekly job. Failed runs never expire.

**Jobs page:** `/jobs` (`Pages/Jobs.razor`, Admin only) replaces the dashboard. It reads `IJobMonitor` (`ObjeX.Core/Interfaces`, plain records), implemented by `HangfireJobMonitor` (`ObjeX.Api/Jobs/`, singleton from `AddObjeXBackgroundJobs`), because `ObjeX.Web` cannot reference Hangfire or `ObjeX.Api`. The monitor lists the jobs of `JobDefinitions` with their Hangfire entry and stored schedule (cron, zone, enabled, `IsDefault`, setting with default and range; a disabled job has no next run), collects run ids from `IMonitoringApi` (`ProcessingJobs`, `SucceededJobs`, `FailedJobs`) and reads every run from `JobDetails(id).History`, whose data the Hangfire state classes write themselves (the `StateData` of the list DTOs is null on SQLite). The job result is deserialized with `SerializationHelper` into its record and put in words (`HangfireJobMonitor.Describe`); a new job needs an entry in `JobDefinitions` and a case in `Describe`. "Run now" calls `IRecurringJobManager.Trigger`, also for a disabled job. Both tables start with Job and Status at the same widths and end with row actions, Details first (the last run, or the run); names and results are plain text. Recurring jobs: Job, Status, Schedule (`CronText`), Last run, Next run, no result column (the result is in Recent runs and behind Details). Recent runs: Job, Status, Started, Duration, Result. Recurring rows have Details, Edit schedule and a More menu (Run now, Reset to default); a disabled job shows the badge Disabled. Run rows have Details, Retry when possible and a More menu with Delete. Every run links to `/jobs/runs/{id}` (`Pages/JobRunDetailsPage.razor`, `IJobMonitor.GetRun`): summary (created from the oldest history entry, started, finished, duration, server, method), the result in words plus its JSON without Hangfire's `$type`, the exception type, message and stack trace, and the full state history. Failed and retrying runs have Retry (`IBackgroundJobClient.Requeue`); runs that are not running have Delete (`IBackgroundJobClient.Delete`). The recent runs list also holds retrying runs (`ScheduledJobs`). Display rules live in `Helpers/JobRunText`. A failed attempt that `AutomaticRetry` (default 10 attempts) reschedules shows as Retrying with the retry reason. The page reloads every 3 s while a run is queued or running. Covered by `JobMonitorTests`.

**DI registration:** `FileSystemStorageService` is registered as a singleton under its **concrete type first**, then aliased as `IObjectStorageService` (`ServiceCollectionExtensions.AddObjeXStorage`). This lets the job inject the concrete type directly (no cast) while the rest of the app uses the interface:
```csharp
services.AddSingleton(sp => new FileSystemStorageService(blobBasePath, ...));
services.AddSingleton<IObjectStorageService>(sp => sp.GetRequiredService<FileSystemStorageService>());
```

**Jobs:**

| Job class | Location | Schedule | Return type | What it does |
|---|---|---|---|---|
| `CleanupOrphanedBlobsJob` | `Infrastructure/Jobs/` | Default weekly Sun 03:00 UTC | `Task<CleanupResult>` | Derives the expected path of every object from bucket + key (never from the stored `StoragePath`, which goes stale when the data directory moves), scans `*.blob` files on disk, deletes any not in that set unless modified within the grace (`SystemSettings.OrphanGraceMinutes`, default 60, 15 to 10 080; an upload's blob exists before its row). Fails without deleting anything when 10 or more orphans are over half the blob files: the database does not match the volume |
| `VerifyBlobIntegrityJob` | `Infrastructure/Jobs/` | Default weekly Sun 04:00 UTC | `Task<IntegrityResult>` | Reads every blob file, recomputes MD5, compares against stored ETag — logs errors for corrupted or missing blobs; an object overwritten or deleted since the run listed it is not reported (its row is read again). Multipart objects (`ETags.IsMultipart`, ETag carries `-N`) count as `Skipped` and are never hashed, because their ETag is the MD5 of the part MD5s; a missing blob is still reported for them |
| `CleanupAbandonedMultipartJob` | `Infrastructure/Jobs/` | Default weekly Sun 05:00 UTC | `Task<AbandonedMultipartResult>` | Deletes multipart uploads older than `SystemSettings.AbandonedMultipartDays` (default 7, 1 to 365; DB rows + part files on disk), also removes orphaned `_multipart` directories older than an hour (an upload initiated during the run already has one) |
| `RecountBucketStatsJob` | `Infrastructure/Jobs/` | Default weekly Sun 06:00 UTC | `Task<RecountResult>` | Compares ObjectCount and TotalSize of every bucket with its objects in one query and recounts only the buckets that drifted, through `UpdateBucketStatsAsync`; logs a warning per corrected bucket |

`CleanupResult` (record, defined in same file): `FilesChecked`, `FilesDeleted`, `DurationSeconds`, `Timestamp`.
`IntegrityResult` (record, defined in same file): `Checked`, `Corrupted`, `Missing`, `Skipped`, `DurationSeconds`, `Timestamp`.
`AbandonedMultipartResult` (record, defined in same file): `UploadsChecked`, `UploadsDeleted`, `DurationSeconds`, `Timestamp`.
`RecountResult` (record, defined in same file): `BucketsChecked`, `BucketsCorrected`, `DurationSeconds`, `Timestamp`. Returning a value from the job method makes the result visible on the Jobs page.

`FileSystemStorageService.BasePath` is `internal` — accessible to jobs in the same `ObjeX.Infrastructure` assembly, not visible outside.

---

## Core Interfaces

```csharp
// ObjeX.Core/Interfaces/IObjectStorageService.cs
public interface IObjectStorageService
{
    Task<string> StoreAsync(string bucketName, string key, Stream data, CancellationToken ctk = default); // stage + commit
    Task<IStagedBlob> StageAsync(string bucketName, string key, Stream data, CancellationToken ctk = default);
    Task<Stream> RetrieveAsync(string bucketName, string key, CancellationToken ctk = default);
    Task DeleteAsync(string bucketName, string key, CancellationToken ctk = default);
    Task DeleteBucketAsync(string bucketName, CancellationToken ctk = default); // removes the bucket's blob folder; called after the rows are gone
    Task<bool> ExistsAsync(string bucketName, string key, CancellationToken ctk = default);
    Task<long> GetSizeAsync(string bucketName, string key, CancellationToken ctk = default);
}

// ObjeX.Core/Interfaces/IStagedBlob.cs
public interface IStagedBlob : IAsyncDisposable
{
    long Size { get; }                                          // bytes written to the temp file
    Task<string> CommitAsync(CancellationToken ctk = default);  // moves the temp file into place, returns the storage path
}
// DisposeAsync without a commit deletes the temp file; the object under the key keeps its old bytes.

// ObjeX.Core/Interfaces/IMetadataService.cs
public interface IMetadataService
{
    Task<Bucket> CreateBucketAsync(Bucket bucket, string? auditUserId = null, CancellationToken ctk = default);
    Task<Bucket?> GetBucketAsync(string bucketName, string? ownerFilter = null, CancellationToken ctk = default);
    Task<IEnumerable<Bucket>> ListBucketsAsync(string? ownerFilter = null, CancellationToken ctk = default);
    Task<bool> DeleteBucketAsync(string bucketName, string userId, bool isPrivileged, string? auditUserId = null, bool onlyIfEmpty = false, CancellationToken ctk = default);
    // onlyIfEmpty (S3 DeleteBucket): false when an object exists, checked inside the delete's transaction
    // ownerFilter: null = no filter (Admin/Manager), userId = restrict to owner (User role)
    // isPrivileged: true = skip ownership check on delete (Admin/Manager bypass)
    // auditUserId: when non-null, writes an AuditEntry in the same transaction as the mutation
    Task<bool> ExistsBucketAsync(string bucketName, CancellationToken ctk = default);
    Task<BlobObject> SaveObjectAsync(BlobObject blobObject, string? auditUserId = null, CancellationToken ctk = default);
    Task<BlobObject?> GetObjectAsync(string bucketName, string key, CancellationToken ctk = default);
    Task<ListObjectsResult> ListObjectsAsync(string bucketName, string? prefix = null, string? delimiter = null, string? startAfter = null, int? maxKeys = null, CancellationToken ctk = default);
    // Keys in UTF-8 byte order: ORDER BY key, COLLATE "C" on PostgreSQL (decided by Database.ProviderName), also for the key > startAfter seek.
    // A prefix is a byte-order range (key >= prefix AND key < Successor(prefix)), never StartsWith: SQLite's LIKE ignores ASCII case.
    // Reads 1000 rows per query; after a common prefix it jumps past all its keys (prefix with the last char + 1), so a folder of any size costs one row.
    // startAfter is exclusive and skips a common prefix at or before it; maxKeys counts objects plus prefixes, null = everything (UI, ZIP)
    // Search term: split into words at whitespace, a key must contain every word in any order. Per word: NFC and NFD spellings match alike (keys stay byte for byte); * = any run of characters, ? = exactly one; %, _ and \ stay literal. No wildcard = matches anywhere; with a wildcard = anchored at the end (*.pdf excludes a.pdfx). Translation in Infrastructure/Metadata/SearchPattern.cs
    Task<IReadOnlyList<BlobObject>> SearchObjectsAsync(string bucketName, string? prefix, string term, int limit, CancellationToken ctk = default);
    // keys under prefix, case-insensitive, placeholders excluded, byte order, at most limit
    // Match: key LIKE on SQLite (its LIKE ignores ASCII case, its lower() folds nothing more), lower(key) LIKE on PostgreSQL; one LIKE when NFC and NFD agree.
    // PostgreSQL has a GIN trigram index on lower(key): migration AddTrigramExtension installs pg_trgm (best effort), Startup/SearchIndexBuilder builds the index
    // after start, CONCURRENTLY and without a command timeout (millions of keys outlast a migration's 30 s and the health probe), rebuilds one an interrupted
    // build left invalid, and logs a warning when pg_trgm is missing. Search:TrigramIndex (SearchOptions, default true) false drops it at start instead.
    // ISearchIndex (Core) reports the state for a read-only card in Settings (Admin): the builder on PostgreSQL, NoSearchIndex on SQLite. SQLite scans, about 100 ms per million keys; no FTS5, because the TEXT
    // primary key leaves blob_objects with a rowid that VACUUM renumbers and an EF table rebuild would drop the sync triggers.
    Task<IReadOnlyList<BlobObject>> SearchAllObjectsAsync(string? ownerFilter, string term, int limit, bool bestFirst = false, CancellationToken ctk = default);
    // same term semantics across every bucket owned by ownerFilter (null = all); ordered by bucket then key, provider-aware collation.
    // bestFirst (command palette): keys in which any word starts the key or a segment after "/" first (SearchPattern.SegmentStarts, both forms), then shorter
    // keys, then bucket and key; wildcard words add no rank. Ranking reads every match, so the query no longer stops at the limit.
    Task<IEnumerable<BlobObject>> ListAllObjectsAsync(CancellationToken ctk = default); // all objects across all buckets — NOT filtered, used by Hangfire cleanup
    Task DeleteObjectAsync(string bucketName, string key, string? auditUserId = null, CancellationToken ctk = default);
    Task<int> DeleteObjectsAsync(string bucketName, IEnumerable<string> keys, string? auditUserId = null, CancellationToken ctk = default);
    // DeleteObjectsAsync: one transaction, one stats update, one DeleteObject audit entry per deleted key; unknown keys are ignored (S3 semantics), returns rows deleted
    Task<bool> ExistsObjectAsync(string bucketName, string key, CancellationToken ctk = default);
    Task UpdateBucketStatsAsync(string bucketName, CancellationToken ctk = default);
    // UpdateBucketStatsAsync is the full recount in one UPDATE with subqueries, for repair only (RecountBucketStatsJob); on PostgreSQL it locks the bucket row first (FOR UPDATE), so a concurrent write is counted. SaveObjectAsync/DeleteObjectAsync/DeleteObjectsAsync adjust ObjectCount and TotalSize
    // by the changed object's delta via ExecuteUpdate in the same transaction as the row change; overwrite = count unchanged, size delta = new - old.
    // Every write begins its transaction before it reads the stored row (BeginBucketWriteAsync: BEGIN IMMEDIATE on SQLite, the bucket row FOR UPDATE
    // on PostgreSQL), so parallel writes of one key take their delta from the current size and a parallel first write updates instead of colliding.
}

// ObjeX.Core/Models/ListObjectsResult.cs
public record ListObjectsResult(IEnumerable<BlobObject> Objects, IEnumerable<string> CommonPrefixes, bool IsTruncated = false, string? NextMarker = null);
// Objects = files at current level; CommonPrefixes = virtual folder paths (e.g. "photos/2024/")
// Placeholder objects (key ends with "/", ContentType "application/x-directory") are filtered from UI; S3 listings return every key, so clients can delete them

// ObjeX.Core/Interfaces/IStorageQuotaService.cs
public record StorageQuotaStatus(long UsedBytes, long? QuotaBytes); // HasQuota, UsedPercent
public interface IStorageQuotaService
{
    // Used = size of the user's buckets. Quota = per-user value, else the global default for the User role, else null (unlimited).
    // The Dashboard's "My Storage" card uses the same rule; the Users page applies it in one query for all users.
    Task<StorageQuotaStatus> GetAsync(string userId, CancellationToken ctk = default);
    // The one quota rule of every upload path: null when newSize bytes under the key fit, else QuotaExceeded(RequestedBytes, QuotaBytes).
    // It resolves the bucket's OwnerId and calls GetAsync(ownerId), never the caller: an Admin or Manager uploading into a user's bucket
    // is bound by that user's quota. An overwrite is charged newSize - existingSize, floored at zero. An unknown bucket passes.
    // The S3 endpoints call it through Api/S3/StorageQuota, which turns it into the S3 507 EntityTooLarge document; PUT /api/upload answers JSON.
    // Used alone only as an early check before the body or the copy is written.
    Task<QuotaExceeded?> CheckWriteAsync(string bucketName, string key, long newSize, CancellationToken ctk = default);
    // Runs write (commit plus SaveObjectAsync) unless CheckWriteAsync refuses it. For an owner with a quota, check and write run one at a time
    // behind a gate per owner; the write ends with the new TotalSize, so the next check counts it. The write runs behind IKeyGate for every
    // owner, so file and row never come from two different uploads. StorageQuotaService is a singleton for the gates.
    Task<QuotaExceeded?> WriteWithinQuotaAsync(string bucketName, string key, long newSize, Func<Task> write, CancellationToken ctk = default);
}

// ObjeX.Core/Interfaces/IStorageSpaceService.cs
public record StorageSpaceStatus(long FreeBytes, long TotalBytes, long MinimumFreeBytes); // IsBelowMinimum, IsNearMinimum (<= 2x minimum), UsedBytes, UsedPercent
public interface IStorageSpaceService
{
    // DriveInfo of the blob root plus Storage:MinimumFreeDiskBytes. Every upload path (PUT object, CopyObject, UploadPart, Complete,
    // POST Object, PUT /api/upload) answers 507 unless Fits(size), the known upload size leaving more than the minimum free; nothing else reads the drive. Singleton from AddObjeXStorage.
    StorageSpaceStatus Get();
}

// ObjeX.Core/Interfaces/IHashService.cs
public interface IHashService
{
    string ComputeHash(string input); // returns 64-char lowercase hex string
}
```

---

## Models

```csharp
// Bucket: Id (Guid), Name, OwnerId (FK → AspNetUsers, Restrict), Owner? (nav), ObjectCount, TotalSize, Objects (nav), CreatedAt, UpdatedAt
// BlobObject: Id (Guid), BucketName, Key, Size, ContentType, ETag, StoragePath, CustomMetadata (JSON), Bucket (nav), CreatedAt, UpdatedAt
// S3Credential: Id (Guid), Name, AccessKeyId, SecretAccessKey (plain), UserId, User (nav), LastUsedAt, CreatedAt, UpdatedAt
// AuditEntry: Id (long autoincrement), UserId (required), Action (required), BucketName?, Key?, Details?, Timestamp (DateTime.UtcNow default)
// SystemSettings: Id (always 1), PresignedUrlDefaultExpirySeconds, PresignedUrlMaxExpirySeconds, DefaultStorageQuotaBytes?, OrphanGraceMinutes?, AbandonedMultipartDays? (null = default)
// JobSchedule: JobId (PK, recurring job id), Cron (five fields), TimeZone (the zone the cron is read in), Enabled, CreatedAt, UpdatedAt — no row = default schedule
// User: extends IdentityUser — adds StorageQuotaBytes (nullable, per-user override), IsDeactivated, MustChangePassword, TemporaryPasswordExpiresAt, CreatedAt, UpdatedAt
// All implement IHasTimestamps (User via explicit properties; AuditEntry does not — immutable append-only)
```

---

## Conventions

- **DB columns**: snake_case via `EFCore.NamingConventions` (`UseSnakeCaseNamingConvention()`)
- **JSON responses**: camelCase, nulls omitted (`JsonNamingPolicy.CamelCase`, `WhenWritingNull`)
- **EF migrations**: run automatically on startup via `db.Database.Migrate()` in `Startup/DatabaseInitializer.cs` (disable with `Database:AutoMigrate=false`)
- **Bucket name rules**: 3–63 chars, lowercase letters, digits, hyphens and periods, starting and ending with a letter or digit; no `..`, no period next to a hyphen, not an IP address — enforced by `BucketNameValidator`
- **Object keys**: support slashes (virtual paths). Validated by `ObjectKeyValidator.GetValidationError` (in `ObjeX.Core/Validation/`) — rejects empty, >1024 chars, leading `/` and control characters (including null bytes). `..` and `\` are ordinary key characters. `FileSystemStorageService` hashes the raw key, never a normalised form, so two distinct keys never share a blob; the logical key is stored as-is in DB, the physical path is always a SHA256 hash
- **ETag**: MD5 of the uploaded stream, hex-encoded lowercase

---

## Startup Seeding

`Startup/DatabaseInitializer.cs` seeds buckets and S3 credentials from config on startup (typed `SeedOptions`; idempotent, skipped if already exists). All seeded resources are owned by the default admin.

| Config key | Env var | Effect |
|---|---|---|
| `Seed:Buckets` | `Seed__Buckets` | Comma-separated bucket names to create |
| `Seed:S3Credential:AccessKeyId` | `Seed__S3Credential__AccessKeyId` | User-chosen access key |
| `Seed:S3Credential:SecretAccessKey` | `Seed__S3Credential__SecretAccessKey` | User-chosen secret key |
| `Seed:S3Credential:Name` | `Seed__S3Credential__Name` | Display name (default: `seed-credential`) |

Empty or unset values are no-ops. Invalid bucket names are logged and skipped. See `deploy/docker-compose.yml` for usage example.

---

## Storage Paths

- **Database**: `data/db/objex.db` (set in `ConnectionStrings:DefaultConnection`; hardcoded default when absent from config)
- **Blob storage**: `data/blobs` (set in `Storage:BasePath`; hardcoded default when absent from config)
- **Logs**: stdout always; `data/logs/objex-.log` from `Log:FilePath` (file sink added in `Program.cs`, because configuration cannot remove a `Serilog:WriteTo` entry). The image sets it empty: the container logs to stdout only

Relative paths resolve against the **content root** via `ResolvePath()` in `Program.cs` — the project directory under `dotnet run` (so `src/ObjeX.Api/data/`), `/app` in the container. Never against the process working directory: that used to leave a second `data/` behind whenever the app was started from a different shell location. `launchSettings.json` must not set `workingDirectory` (`dotnet run` ignores it anyway). Deployed instances should still configure absolute paths.

### Content-Addressable Blob Layout

Physical blob paths are **derived from a SHA256 hash of `"{bucketName}/{key}"`**, not from the key string itself.

```
{basePath}/{bucketName}/{L1}/{L2}/{hash}.blob

L1 = hash[0..1]   (first 2 hex chars)
L2 = hash[2..3]   (next  2 hex chars)

Example:
  bucket = "photos", key = "2024/trip.jpg"
  hash   = sha256("photos/2024/trip.jpg") = "a3f7c2..."
  path   = /data/blobs/photos/a3/f7/a3f7c2....blob
```

**Staged writes:** `StageAsync` writes `{hash}.blob.{guid}.tmp` and returns an `IStagedBlob`. PUT object, CopyObject, UploadPart, POST Object, CompleteMultipartUpload (`FileSystemStorageService.StageAssembledPartsAsync`) and the browser upload (`PUT /api/upload`) stage before they commit. Between stage and commit, PUT object and UploadPart check `Content-MD5`, and every path except UploadPart checks the quota with the real size; an early return disposes the staged blob, and the previous object keeps its bytes and its metadata row. The quota check, the commit and the row run through `IStorageQuotaService.WriteWithinQuotaAsync` (S3: `StorageQuota.WriteAsync`): for an owner with a quota one at a time, behind a gate per owner, so parallel uploads cannot pass the quota together; owners without one write in parallel. Uploads and deletes of the same key run one at a time behind `IKeyGate` (singleton `KeyGate`), so the bytes in place and the row come from the same upload, and a delete never removes a file between an upload's commit and its row; `ObjectDeletion` and the Objects page enter it for every key they delete, several keys in ordinal order. Owner gate first, key gate second; `NamedGates` (`Infrastructure/Metadata`) drops a gate once nobody holds or waits for it. The gates are in-process, which covers the single replica ObjeX runs as. `CommitAsync` is the `File.Move(..., overwrite: true)`, atomic on Linux. `StoreAsync` is stage plus commit; only the zero-byte folder placeholder uses it, which no quota can refuse. Parts follow the same pattern through `FileSystemStorageService.StagePartAsync`, which also yields the part ETag. On crash the `.tmp` file is cleaned up at next startup (files older than 1 hour are deleted).

**Why hashed paths:**
- Eliminates path traversal risk — the logical key never touches the filesystem raw
- Distributes files evenly across 256×256 = 65,536 directories — no hot directories
- Decouples the public key namespace from the physical layout entirely

---

## Blazor UI Architecture

**Hosting model:** Blazor Server (InteractiveServer), not WASM.

**Combined host:** `ObjeX.Api` is the single process — it serves both the REST API and the Blazor UI. `ObjeX.Web` is a Razor class library (`Microsoft.NET.Sdk.Razor`) holding components, pages, dialogs and layout; it has no entry point and no `wwwroot`. The host document `App.razor`, `wwwroot` (app.css, favicons, fonts) and `MapRazorComponents<App>().AddAdditionalAssemblies(typeof(Routes).Assembly)` live in `ObjeX.Api`. Assets that ship inside the class library — collocated `*.razor.js` modules and scoped CSS — are served under `_content/ObjeX.Web/...`; JS interop imports and `@Assets[...]` references in Web components must use that prefix. Scoped CSS of the library is folded into the host bundle `ObjeX.Api.styles.css`.

**Data access from Blazor:** Components inject Core interfaces (`IMetadataService`) or `IDbContextFactory<ObjeXDbContext>` — no HttpClient, no API calls. File downloads and uploads are the two exceptions, see below. Pages take the factory, never the scoped `ObjeXDbContext`, because a scoped context would live as long as the SignalR circuit. Each operation opens its own `await using var db = await DbFactory.CreateDbContextAsync()`; an entity read in one operation is detached by the next, so re-query it (or let `Remove`/`Update` attach it) before saving on a new context.

`AddObjeXDatabase` registers `AddDbContextFactory<ObjeXDbContext>`, which also registers `ObjeXDbContext` as scoped — that scoped context still serves Identity, `SigV4AuthMiddleware` and the endpoints. Mutations of `User` on the Users page therefore go through `UserManager` (Identity's scoped context), reads through the factory; mixing them would let a stale tracked `User` overwrite fresh columns, since `UserStore.UpdateAsync` marks every property modified. Identity's context lives as long as the circuit, so the page loads a user with `FindFreshAsync` (`Helpers/FreshUser`, reloads the tracked entity) and reports every failed `IdentityResult`. `EfCoreMetadataService` opens its own short context per call through the factory: a context shared for a whole circuit would track every object it wrote, and a later overwrite or delete would work on stale values or throw (`MetadataScopeTests`). Work that runs beside the circuit — the Dashboard timer, the layout's account check — takes its own scope or factory context too.

```
Browser → SignalR → Blazor Server (ObjeX.Api process)
                         ↓
      IMetadataService / IDbContextFactory<ObjeXDbContext>
                         ↓
                   EfCoreMetadataService / EF Core

External S3 clients → HTTP → ObjeX.Api endpoints → same services
```

**Render mode:** Set globally on `<Routes @rendermode="InteractiveServer" />` in `ObjeX.Api/Components/App.razor`. Do NOT add `@rendermode` per-page — the global setting covers all pages.

**Layout:** `MainLayout` renders `OxShell`: sidebar with `NavMenu` (Dashboard, Buckets, Audit Log, Users, Jobs, Settings; Audit Log and Jobs for the Admin only) and `SidebarFooter` (disk meter, user, theme switch, sign out, version). Below 900 px the sidebar is a drawer. From 900 px up the sidebar collapses to a rail of icons (`--ox-size-sidebar-rail`, 64 px): through the round button on its edge (always visible, faint until the sidebar is hovered) or a drag of the edge below the middle between rail and minimum width. Dragging the edge resizes it between 200 and 360 px, double-click resets the width; `OxShell.razor.js` writes only the aside's inline width during the drag and reports once on release. State and width are `UiPreferences.SidebarCollapsed` and `SidebarWidth` (`objex-sidebar`, `objex-sidebar-width`), so the first render already has them. Every row is an `OxSideItem` (nav entries through `OxNavItem`, profile, theme, sign out) with a 24 px slot for the icon at the same x in both forms: collapsing changes only the width, labels clip and fade, nothing moves. The aside is a size container (`ox-side`); `@container ox-side (max-width: 120px)` rules in the entries fade the labels and switch their tooltips on, so the rail look follows the width alone (a drag previews it, the full-width drawer never shows it). After the width transition the shell dispatches a window `resize`, because Radzen charts measure only then. Page content starts with `OxPageHeader`; its title or `OxBreadcrumbs` is the `<h1>` that `FocusOnNavigate` targets.

**UI library:** `ObjeX.Web/Components/Ui/`, style "Papier". Pages, dialogs and layout use only `Ox*` components plus the Radzen components that stay: `RadzenDataGrid`, charts, `RadzenDialog`, `RadzenContextMenu`, `RadzenTooltip`, `RadzenChartTooltip`, `RadzenDropDown`, `RadzenNumeric`. No `RadzenStack`, `RadzenText`, `RadzenButton`, `RadzenCard`, `RadzenLayout`, `RadzenSidebar`, `RadzenPanelMenu`, `RadzenBadge`, `RadzenFormField`. When a value or a component is missing, add it to the tokens or to `Ui/` first, then use it. Radzen is registered via `AddRadzenComponents()` in `Startup/ServiceCollectionExtensions.AddObjeXBlazor`. `MainLayout.razor` hosts `<RadzenDialog />`, `<RadzenContextMenu />`, `<RadzenTooltip />`, `<RadzenChartTooltip />` and `<OxToastHost />` once each — every host subscribes to its service unguarded, so a second one renders every popup twice. `EmptyLayout` (login, change password, styleguide) has its own `<RadzenDialog />` and `<OxToastHost />`, because it never renders together with `MainLayout`. No `<RadzenNotification />` and no `<RadzenComponents />` (which contains it): `OxToastHost` renders `NotificationService.Messages`, so pages keep calling `NotificationService.Notify`. A toast shows at least 5 s (warning 7 s, error 10 s, `ToastTiming`); its bar is a CSS animation that pauses while the pointer or the focus is on the stack, and its `animationend` expires the toast through `OxToastHost.razor.js` (Blazor maps no animation events). Toasts stack bottom right, newest at the bottom; equal messages are one toast (Radzen compares them by value).

**Command palette:** ⌘K or Ctrl+K anywhere (taken from Firefox, which binds it), or the "Search" entry at the top of the sidebar, opens `OxPalette` through `Layout/CommandPalette.razor` (in `MainLayout`). It lists Pages (`StartPages`, so roles apply), Buckets, Actions (New bucket via `/buckets?new=1`, theme, sidebar, sign out) and, from two characters on, up to 8 objects from `SearchAllObjectsAsync(…, bestFirst: true)` after a 150 ms pause, shown as file name with bucket and folder as the hint (`FileHelper.Name`, `Location`); each object opens its folder (`FileHelper.FolderUrl`). With more than 8 hits a last entry, Show all results, opens `/buckets?q=<term>`. Groups keep their order; pages, buckets and actions rank by `PaletteMatch` (prefix, word start, substring, letters in order), objects keep the order of the search. ↑ ↓ and Tab / Shift+Tab move, Enter opens, Esc (wherever the focus is), a click outside or the field losing the focus closes it (something in front of the page, the app's browser pane or an extension such as Vimium, can take Esc and only blur the field); a click inside the palette leaves the focus in its field, and closing hands the focus back to where it was (a grid row, for example). `?new` on `/buckets` is a string, so no value can fail to parse and end the circuit.

**Bucket switcher:** the bucket's breadcrumb carries a menu (`OxCrumb.Menu`) with the user's other buckets. The Objects page component stays when it opens another bucket, so `OnParametersSetAsync` compares `BucketName` with the loaded one and `OpenBucketAsync` drops selection, search, rows and the upload panel (a Retry must not send files into another bucket) before loading. Until the new bucket is checked the page has none. Every `LoadObjects` asks `GetBucketAsync` with the owner filter again and shows nothing when it returns null, and a load counter drops results that a newer navigation overtook: `BucketName` can change while an older load still runs, and only the owner check keeps another user's keys out of the grid, the preview and the delete paths.

**Tooltips:** one `<OxTooltipHost />` per layout (`MainLayout`, `EmptyLayout`) owns a single tooltip element, fixed to the viewport, and a script (`OxTooltipHost.razor.js`) that listens on the document. Any element with `data-ox-tooltip="…"` is an anchor; the text is read when it shows. `OxIconButton` shows its `Label`, `OxButton` and `OxSearch` take `Tooltip`, any other content goes inside `<OxTooltip Text="…">` (no box of its own, `display: contents`). `Placement` (`OxPlacement`) picks the side; the tooltip flips when there is no room. `WhenTruncated` shows it only while the text is cut off; without a text it shows the content's own words, which is how `OxFileName` shows a cut-off name in full. A text that changes under the pointer shows at once, so `OxCopyButton` (used by `OxCode`) can say "Copied" right after the click. An anchor whose CSS sets `--ox-tooltip: off` stays quiet. Hover shows after 450 ms, the next anchor at once; keyboard focus shows it only for `:focus-visible`; Escape, a click, scrolling and a removed anchor hide it. Touch input shows none. When the text equals the anchor's `aria-label`, no `aria-describedby` is added, so screen readers do not repeat it. `OxTime` renders every timestamp in a grid column: with relative times on (default) "12 min ago" within a week and the full `Tz.Format` after it, with the other form as tooltip; with relative times off always the full timestamp. It listens to the circuit's `UiClock` while the text can change (within a week) and to `UiPreferences.Changed`; one timer per circuit, not per cell, and a disposed cell ignores a tick that was already queued. Audit log entries and detail panels (file metadata, run details) keep `Tz.FormatSeconds`: exact times on purpose.

**Design tokens:** `ObjeX.Api/wwwroot/tokens.css`, three layers. Layer 1 is base values: the palette (`--ox-paper-*`, `--ox-teal-*`, `--ox-viz-*`) and the scales for font size, space, radius and control size. Layer 2 is semantic roles (`--ox-surface`, `--ox-text`, `--ox-line`, `--ox-accent`, `--ox-chart-1…8`, …), one set on `:root, .ox-light` and one on `.ox-dark`. Layer 3 derives the `--rz-*` variables from the roles, so Radzen follows the tokens. Components read layer 2 and the scales only. Colour values exist in `tokens.css` only. `App.razor` loads `<RadzenTheme>`, then `tokens.css`, then `app.css`, then the scoped CSS bundle; the order decides. Every `Ox*` component has a scoped `.razor.css`; styles that reach into Radzen markup from outside (grid rows, row actions on hover, dialog, notification) are global in `app.css`.

**Ui rules, enforced by `UiRulesTests`:** no `style="…"` attribute and no `<style>` block in a `.razor` file outside `Components/Ui/`; no hex, `rgb()` or `hsl()` value in `.razor`, `.css` or `.razor.js` outside `tokens.css`; no Radzen layout component; every other Radzen component must be on the allow list in the test; no `title="…"` attribute in a `.razor` file except on `<iframe>` (use the tooltips). Sizes a page hands to a Radzen parameter (column widths, dialog widths) are constants in `OxSizes`. A control gets a width through `OxBox`.

**Styleguide:** `/styleguide` renders every `Ui/` component in light and dark side by side (`OxThemeScope`). Development only: outside Development the host answers 404 (`Program.cs`, ahead of the status code pages) and the page calls `NavigationManager.NotFound()`. No page links to it.

**Validation pattern:**
- **Enforcement** → service layer only (`EfCoreMetadataService` calls `BucketNameValidator`, throws `ArgumentException` on invalid input)
- **UX feedback** → Blazor dialogs use the same `BucketNameValidator` from Core for inline errors as the user types
- **API endpoints** → do NOT duplicate validation; catch `ArgumentException` from the service and return `400 BadRequest`

**Input reactivity:** `OxTextInput` and `OxSearch` wrap a native `<input>` and fire `ValueChanged` on every keystroke (`@bind-Value` works). `OxTextInput` attaches its handlers only when someone listens: a handler that ignores the event would make Blazor reset the input to its rendered value. Without `ValueChanged` it is a plain form field (login).

**EF Core + `init` properties:** Both `Bucket` and `BlobObject` use `Guid Id { get; init; } = Guid.NewGuid()`. EF Core 10 must be told not to generate its own value — both entities have `.ValueGeneratedNever()` configured in `ObjeXDbContext`. Do not remove this — removing it causes "Unexpected entry.EntityState: Detached" on insert. Same applies to `S3Credential.Id`.

**Dialogs:** Use `DialogService.OpenAsync<TComponent>("Title")` — returns the value passed to `DialogService.Close(value)`, or `null` if cancelled. Always null-check the return before acting on it. For complex return types, define a nested `public record` inside the dialog's `@code` block and reference it as `DialogComponent.RecordType` from the caller. Use `OpenAsync` (not `Alert`) when the dialog body needs rendered HTML — `Alert` renders plain text only.

Keyboard handling: text-input dialogs (`CreateBucketDialog`, `CreateS3CredentialDialog`, `CreateFolderDialog`, `CreateUserDialog`) use `OnEnter` and `OnEscape` of `OxTextInput` — Enter submits (if valid), Escape cancels. `ShowS3CredentialDialog` binds `@onkeydown` on the container `<OxStack tabindex="-1">`. Yes-or-no questions go through `ConfirmDialog.AskAsync(DialogService, title, message, confirmText, danger, requireText)`, not `DialogService.Confirm`; with `requireText` the confirm button stays disabled until that text is typed (deleting a bucket that holds objects asks for its name); dialog widths come from `OxSizes.Dialog*`. Do NOT rely on Radzen's built-in Enter-to-submit — it doesn't exist.

`FileMetadataDialog` renders the stored `x-amz-meta-*` headers as a "Custom metadata" section via `Helpers/CustomMetadata.Parse` — prefix stripped, ordinal key order, malformed or empty JSON treated as no entries.

`ShowS3CredentialDialog` displays both `AccessKeyId` and `SecretAccessKey` with copy-to-clipboard buttons. Shows a warning alert: "Save your secret access key now — it won't be shown again." The dialog has `CloseDialogOnOverlayClick = false, ShowClose = false` — user must click Done.

**File downloads are the exception to "no API calls from Blazor":** Blazor Server runs on the server and cannot push file bytes to the browser's download manager through SignalR. Download buttons use a plain `<a href="/api/objects/..." download>` pointing at the API endpoint. This is not an architecture violation — it's a browser constraint.

**Uploads go over HTTP, never through the circuit.** The bytes travel from the browser straight to `PUT /api/upload/{bucket}/{*key}` (`Endpoints/UploadEndpoints.cs`), one file per request, raw body. `Pages/Objects.razor.js` exports `createUploader(page, tokenHeader, token)`; the page creates it in `OnAfterRenderAsync` with the antiforgery token from `AntiforgeryStateProvider` and the header name from `AntiforgeryOptions`, and passes the object as `Sink` to `OxDropZone` and, through the dialog's parameters, to `OxFileDrop`. Those two only collect `{ file, path }` (drop: `webkitGetAsEntry()` for every item synchronously inside the drop handler, then recursively; picker: `webkitRelativePath`) and call `sink.add`. The script keeps the files and sends their metadata to `[JSInvokable] OnFilesAdded(drop, files)`; every call to the page goes in batches under the circuit's 32 KB message limit, counted in UTF-8 bytes. `UploadQueue.Add` fixes each key under the folder shown when the drop's first batch arrived, so a folder change while a large drop is still arriving moves nothing, and validates it with `ObjectKeyValidator`: a refused key becomes a failed row and is never sent. The page answers with `start([{ id, url, type }])`, URLs from `FileHelper.UploadUrl` (per-segment encoding, like `ObjectUrl`). The script runs three `XMLHttpRequest`s at a time (`fetch` has no upload progress) and reports progress, done, failed and cancelled to `[JSInvokable] OnUploadEvents` at most every 250 ms, progress coalesced per file; reports that do not arrive, for example while the circuit reconnects, are sent again a second later. Cancel per file and Cancel all abort the requests; Retry sends a failed or cancelled file again from the file the script still holds; Close lets it go (`forget`). The listing refreshes when a run ends, and while files arrive at most every 3 s when nothing is selected. `<NavigationLock>` makes the browser ask before an unload while uploads run, and `OnBeforeInternalNavigation` asks with `ConfirmDialog` before another page (another folder of the bucket passes); leaving cancels the uploads. An existing key is overwritten without asking, like S3. There is no limit on the number of files; the size limit is `Storage:MaxUploadBytes` and the free disk.

**JS interop:** every call from a component or `UiPreferences` sits in a `try` that catches `JSDisconnectedException` (analyzer BL0016), as `DisposeAsync` always did: a circuit that went away has no page to update. `Objects` and `UiPreferences` route their calls through one guarded helper.

**Clickable links in grids:** `OxFileName` (icon plus name, a link when `Href` is set) for buckets, folders and objects; `OxLink` for any other link. Row actions sit in `OxRowActions`: at most two direct `OxIconButton`s (three on object rows, `OxSizes.ObjectActionsColumn`) and one `OxMenuButton` with `OxMenuItem`s for the rest, destructive entries last. They show on the row under the pointer, keyboard focus, always on touch devices. The pointer row is marked `data-ox-hover` by a script in `App.razor` (pointer events; never `.rz-data-row:hover`, which a browser can keep stale after a dialog closes, `UiRulesTests`), which also gives the row its hover background. A selected row gets `OxSizes.SelectedRowClass` through `RowRender`.

**Virtual folder navigation:** `Objects.razor` tracks `_currentPrefix` (e.g. `"photos/2024/"`) as component state. Calls `ListObjectsAsync` with `delimiter: "/"` — folders render as links, files as regular rows in a unified `RadzenDataGrid`. Breadcrumb segments and folder names are real links (`?prefix=`); the router keeps the circuit and `OnParametersSetAsync` loads the folder, so Back and Forward work. Folder create writes a zero-byte placeholder object with key `prefix/` and `ContentType: application/x-directory`. Upload (the Upload dialog with "Choose a folder", or a drop anywhere on the page, folders included) puts each file's relative path under `_currentPrefix`; empty folders create no placeholder. The upload panel (`OxUploadPanel` with `OxUploadRow`s in a `Virtualize`, fixed at the bottom right) lists every file with its bytes, a bar while it is sent, its error, Cancel or Retry; the header has Cancel all while files run, Retry failed and Close afterwards. It stays while the user changes folders, because the page component stays. No toast at the end of a run: the panel says it, and toasts move left of the floating panel (`app.css`). Placeholder objects (key ends with `/`) are filtered from file rows. File rows show Download, Share link and Preview (disabled for a type without preview, so the icons line up); the More menu holds Metadata, "Copy key", "Copy S3 URI" (`s3://{bucket}/{key}`) and Delete. Folder rows have the menu only (Download ZIP, Delete). After Preview and Metadata the row gets the focus back (`focusRow`), so its actions stay visible and the arrow keys go on from it. `?select=<key>` (palette, global search: `FileHelper.ObjectInFolderUrl`) selects and focuses that row. Copy feedback is a Success notification. Shift-click on a checkbox selects the range from the last clicked row (`RangeSelection`); range and preview paging use the grid's `View`, the order on screen, not `_rows`. The preview dialog pages with ← → (and its chevron buttons) through the previewable files of that order; its title is "Preview" and the file name is the heading inside, because a Radzen dialog title cannot change. Video and audio keep the arrow keys for seeking. Pasting files (Cmd+V, outside text fields and dialogs) uploads them into the folder shown, like a drop (`watchPaste` in `Objects.razor.js`); a screenshot named `image.png` becomes `Pasted <date> <time>.png`. While files go up, the tab title starts with `↑ done/total` (`UploadText.TabPrefix`). The grid works by keyboard (`watchKeys` in `Objects.razor.js`): rows carry `tabindex="-1"` and `data-ox-row` (folder path or key) from `RowRender`; ↑ ↓ move the focus, Enter opens a folder or previews a file (metadata when it has no preview), Space previews, Delete or Backspace deletes the selection or else the focused row, always through the confirm dialog. Keys in fields, with a modifier, or while a dialog or menu is open are left alone. The listener runs in the capture phase and stops the keys it handles, because `RadzenDataGrid` has its own cell navigation that takes the arrows once the focus is inside the grid. A focused row shows its hover look and a ring (`app.css`). While at least one row is selected, `OxSelectionBar` ("N selected", Download ZIP, Delete, clear) takes the place of New folder and Upload on the header line, so selecting never moves the table; search stays. The "Modified" column shows `UpdatedAt`. A search box in the toolbar (hidden while the bucket is empty) filters with a 300 ms debounce over `_currentPrefix` and everything below it — the grid then shows file rows only, keyed relative to the prefix, capped at 500 with a "N results · first 500 shown" caption; Escape, the clear button and breadcrumb navigation restore the folder view.

**Disk space:** free of total space of the blob volume via `IStorageSpaceService`, in the sidebar footer (`SidebarFooter.razor`) for every role, because the 507 hits every role; re-read on each navigation. The meter turns `Warning` at or below twice `Storage:MinimumFreeDiskBytes` and `Danger` at or below it. The Dashboard has no Disk card; it shows an alert in those two states. For the Admin it also shows an alert when the last run of a recurring job failed or is retrying (`IJobMonitor`), linking to `/jobs`. The disk read and the job states in `LoadStats` have their own change labels, because both move without any bucket changing. The refresh button in the header reloads at once and spins for at least `OxMotion.SpinTurn`; it shares the 30 s timer's guard. A click anywhere on a bucket row opens the bucket: `OxSizes.ClickableGridClass` stretches the name link of `OxFileName` over the row (`app.css`), so there is one navigation and Cmd-click or a middle click open a tab as on any link.

**Dashboard charts:** `RadzenChart` inside `OxChart`. A click on a slice of the two bucket charts opens that bucket (`SeriesClick`, `OxChart Clickable` for the pointer). Slices take `OxChart.Slot(n)` (`--ox-chart-1…8`, then `--ox-chart-other`) with a 2 px surface stroke as the gap. A bucket keeps its colour in both bucket charts: the slot comes from its rank by size. The chart colours are validated as a set for colour-blind separation and 3:1 against the surface; do not add a ninth hue.

**Users page:** one table. From two users on, a search (name or email) and filter chips for role and status narrow the table in memory; chips of one group combine with or, the groups with and. Columns: User, Email, Role, Status, Buckets (links to `/buckets?owner=<name>`, which shows only that user's buckets with a chip that removes the filter), Storage, Last activity (the later of the last S3 request, `S3Credential.LastUsedAt`, and the last audit entry; sign-ins are not recorded, so "No activity" can mean a user who only signed in).

**Global search on `/buckets`:** `Buckets.razor` has a 300 ms debounced search box (hidden when the user has no buckets) that calls `SearchAllObjectsAsync(_isPrivileged ? null : userId, term, 501)` and swaps the bucket grid for a result grid — Bucket link, Key linking to its folder (`?prefix=`, per-segment encoded), Size, Modified, download; Escape or the clear button restores the bucket grid. `?q=<term>` (the palette's Show all results) runs that search on arrival; only a new `q` starts one, and the page removes `q` (`replace`) as soon as the box changes, so its echo never overwrites a keystroke and a reload never brings back an older term.

**Dark mode:** Theme stored in the `objex-theme` cookie (`standard` or `standard-dark`; `ThemeMode` also reads the older `material` and `material-dark`). `App.razor` reads the cookie via `IHttpContextAccessor` server-side, passes `ThemeMode.Radzen(...)` to `<RadzenTheme>` and sets `ox-light` or `ox-dark` on `<html>` — no flash on load. An inline `<script>` in `<head>` sets the cookie from `prefers-color-scheme` on the first visit and reloads once when that is dark. `App.razor` also passes the cookie to `<Routes ThemeCookie="…" />`, which loads it into the scoped `UiPreferences`; the switch in Settings and the button in the sidebar footer both call `UiPreferences.SetDarkAsync`, which calls `ThemeService.SetTheme()`, writes the cookie through JS and calls `ObjeX.setTheme()` (toggles the two classes, leaves any other class on `<html>`), then raises `Changed` so both controls follow. Compact rows (`ox-compact`, `--ox-size-row: 32px`) and the system font (`ox-font-system`, overrides `--ox-font`) work the same way: switches in Settings → Appearance, cookies `objex-density` and `objex-font`, `UiPreferences.HtmlClass` puts all classes on `<html>` while prerendering, `ObjeX.setClass` toggles them afterwards. `ThemeService` is registered as `AddScoped<ThemeService>()` — do NOT use `AddRadzenCookieThemeService` (it fights the server-side rendering). Never read the state from `ThemeService.Theme` (null on Blazor init).

**Time zone:** All stored timestamps are UTC; the browser's zone comes from the `objex-tz` cookie. An inline `<script>` in `App.razor` writes it on every load (`Intl.DateTimeFormat().resolvedOptions().timeZone`), unconditionally, because a laptop may change zones. `App.razor` reads the cookie via `IHttpContextAccessor` and passes it as `<Routes TimeZoneId="..." />`; `Routes.OnParametersSet` calls `BrowserTimeZone.Set()`. `BrowserTimeZone` is scoped, registered in `AddObjeXBlazor` next to `ThemeService`, so it lives as long as the circuit. Pages and dialogs inject `BrowserTimeZone Tz` and render `Tz.Format(...)` (`yyyy-MM-dd HH:mm`, invariant culture) or `Tz.FormatSeconds(...)` only where seconds were already shown; grid columns use `OxTime`. `Tz.Hour12` (the 12-hour clock preference, default off, set by `UiPreferences`) switches them and `Tz.FormatClock` to `h:mm tt`; `OxSizes.DateColumn` and `TimestampColumn` fit that form. Never use `ToLocalTime()` or `DateTime.Now` in the UI: both give the server's zone. `ToLocal` stamps `DateTimeKind.Utc` first, because SQLite returns `Kind == Unspecified`. An unknown, empty or over-long id falls back to UTC; `UnknownId` keeps a non-empty id the server does not know, and `EditJobDialog` warns with it instead of silently saving in UTC. The first server render before the cookie exists is UTC; the login redirect is a full page load, so every page after login carries the cookie. The `mcr.microsoft.com/dotnet/aspnet:11.0` base image (Ubuntu 26.04) ships tzdata and ICU; an Alpine or chiseled base would need tzdata added.

**Font:** Inter, self-hosted in `ObjeX.Api/wwwroot/fonts/` (weights 400, 500, 600 are declared). Set on `body` and as `--rz-text-font-family` through `--ox-font`. Icons are Material Symbols Outlined from the font Radzen ships (`--ox-font-icon`), rendered by `OxIcon`; no second icon set.

**Theme colors:** teal `--ox-accent` for the primary action, warm greys for everything else, colour on the folder, image and video icons. All of it is in `tokens.css`; the Radzen base theme is `standard` / `standard-dark`.

**Skeletons:** a navigation inside the circuit renders a page before its `OnInitializedAsync` finishes, which used to flash the empty state ("No buckets yet"). Dashboard, Buckets, Objects, Users and the S3 credentials in Settings keep a `_loaded` flag and show `OxSkeleton` (`Line`, `Figure`, `Chart`, `Rows`) until the first load ends; refreshes and the timer do not show it. The skeleton fades in after 150 ms, so a fast load shows none. A full page load prerenders the content, then the interactive render loads again: there the content gives way to the skeleton for that moment.

**Server-side paging with Radzen + prerender:** Radzen DataGrid's `LoadData` event does NOT fire after the interactive WebSocket reconnects — the prerender phase consumes the initial trigger. Fix: call `_grid.Reload()` in `OnAfterRenderAsync(firstRender)`. See `AuditLog.razor` for the pattern.

**Profile page** (`/profile`): username (alphanumeric only, no spaces, validated per-keystroke via `@oninput`), email, and password change sections. Error messages use `OxField` with `ReserveError`, which keeps the line so the form does not jump. Username and email are saved with `UserManager.UpdateAsync`, never `SetUserNameAsync` or `ChangeEmailAsync`: those change the security stamp, and the circuit cannot reissue the cookie, so revalidation would sign the user out. After username save: `forceLoad: true` reload to refresh NavMenu. After password change: forced logout (`Navigation.NavigateTo("/account/logout", forceLoad: true)`).

---

## Endpoint Routes

```
# Internal endpoints — port 9001 (used by Blazor UI, cookie auth)
GET    /api/objects/{bucket}/{*key}          → download object (browser file download); x-objex-verify-integrity re-hashes, multipart objects skip the check
GET    /api/objects/{bucket}?key=            → the same for a key with a "." or ".." segment, which browsers would resolve in the path (FileHelper.ObjectUrl); PUT /api/upload/{bucket}?key= likewise
GET    /api/zip/{bucket}?prefix=             → ZIP of a folder or the bucket; entry names drop empty, `.` and `..` segments, `\` splits like `/` (no zip slip)
POST   /api/zip/{bucket}                     → ZIP of a selection: form field keys (newline-separated) plus the antiforgery token (Objects.razor.js postDownload, into a hidden frame: no beforeunload, an error response never replaces the app); a URL would outgrow ~150 keys
PUT    /api/upload/{bucket}/{*key}           → browser upload: raw body, Content-Type from the header (else application/octet-stream), 200 {key, size, etag}; errors {error}:
                                               400 antiforgery token missing or invalid (header first, IAntiforgery.IsRequestValidAsync), 400 key refused by ObjectKeyValidator,
                                               404 bucket unknown or not the caller's (Admin and Manager: all), 507 free disk below the minimum, 411 without Content-Length,
                                               507 owner quota on the declared size before any byte is written and again on the real size after staging, 413 over Storage:MaxUploadBytes;
                                               disk → declared size → StageAsync(HashingStream) → WriteWithinQuotaAsync(check, CommitAsync, SaveObjectAsync(auditUserId)); a client abort leaves no object and no .tmp

# Auth (no auth required)
POST   /account/login     → form login (sets cookie), redirects to returnUrl
GET    /account/logout    → clears cookie, redirects to /login

# System
GET    /health            → liveness (200 if process is up, no checks); also at /health/live
GET    /health/ready      → readiness (checks DB connectivity + blob storage writability)
GET    /metrics           → Prometheus metrics (HTTP request stats + per-bucket storage gauges, synced every 30s, deleted buckets dropped); open unless Metrics:Token is set (Bearer)
GET    /audit             → Audit log (Admin only); server-side paginated table of bucket/object operations
GET    /jobs              → Jobs page (Admin only); recurring jobs, recent runs, run now, edit schedule and setting, reset, retry, delete
GET    /jobs/runs/{id}    → one run: summary, result, error with stack trace, state history
GET    /hangfire          → Hangfire dashboard (Admin role); anonymous and other roles are redirected to /not-found
GET    /styleguide        → Ui library styleguide (Development only, 404 otherwise)

# S3-Compatible API — Server:S3Port, default 9000 (AWS Signature V4 required)
# Own pipeline (ObjeX.Api/S3/S3Pipeline.cs): MapGroup("/").RequireAuthorization() inside its own routing.
# Selected by TCP port, no RequireHost — the Host header is free (proxies, ingresses, tunnels).
# Auth: SigV4AuthMiddleware runs before UseAuthorization, sets context.User on valid signature
GET    /                        → list all buckets (S3 ListAllMyBuckets XML); prefix, max-buckets (1–10000), continuation-token
HEAD   /{bucket}                → bucket exists check (200/404)
GET    /{bucket}?location       → GetBucketLocation (S3Conventions.Region, us-east-1)
GET    /{bucket}?uploads        → ListMultipartUploads XML (UploadListing): prefix, delimiter, key-marker, upload-id-marker, max-uploads (cap 1000), key then initiation order
GET    /{bucket}                → ListObjects (marker, NextMarker only with a delimiter) or ?list-type=2 ListObjectsV2 (continuation-token = base64url of the last key or prefix, start-after, fetch-owner);
                                  max-keys default and cap 1000, negative or non-numeric → 400; encoding-type=url encodes per path segment, but V1 leaves the top-level Prefix raw because botocore does not decode it there
GET    /{bucket}?versions       → ListObjectVersions with key-marker paging; each object is its own "null" version (buckets are never versioned)
GET    /{bucket}?versioning     → empty VersioningConfiguration (never versioned)
GET|PUT|DELETE /{bucket}?acl|policy|cors|lifecycle|tagging|… → 501 NotImplemented (S3Subresources, ObjeX.Api/S3/); never falls through to create or delete
PUT    /{bucket}                → create bucket; repeating it for your own bucket is a 200 no-op (us-east-1 behaviour) unless it carries x-amz-acl, someone else's → 409 BucketAlreadyExists
DELETE /{bucket}                → delete bucket
PUT    /{bucket}/{*key}         → upload object (returns ETag header); x-amz-copy-source → CopyObject (onto itself only with x-amz-metadata-directive: REPLACE, which takes Content-Type and x-amz-meta-* from the request); x-amz-meta-* captured
GET|PUT|DELETE /{bucket}/{*key}?acl|tagging|attributes|retention|… → 501 NotImplemented; never touches the object
GET    /{bucket}/{*key}?tagging → empty TagSet (objects carry no tags; aws s3 cp reads it before a multipart copy)
x-amz-object-lock-* headers (and POST Object form fields) → 400 InvalidRequest (no bucket has an Object Lock configuration); SSE-C headers and x-amz-bucket-object-lock-enabled: true → 501 (S3Subresources.UnsupportedHeaders, ahead of the endpoints)
PUT    /{bucket}/{*key}?partNumber=N&uploadId=X → UploadPart; upserts part, returns ETag header; with x-amz-copy-source it is UploadPartCopy (optional x-amz-copy-source-range bytes=first-last, CopyPartResult XML)
GET    /{bucket}/{*key}         → download object; ?download=true forces application/octet-stream attachment; Range requests supported; x-amz-meta-* and stored system headers returned; response-content-type/-cache-control/-content-disposition/-content-encoding/-content-language/-expires override them; x-objex-verify-integrity header triggers ETag re-hash (500 on mismatch; multipart objects are served without the check)
GET    /{bucket}/{*key}?uploadId=X → ListParts XML
HEAD   /{bucket}/{*key}         → object metadata (ETag, Content-Length, Content-Type, x-amz-meta-* and stored system headers)
DELETE /{bucket}/{*key}         → delete object (204)
DELETE /{bucket}/{*key}?uploadId=X → AbortMultipartUpload; deletes parts + session
POST   /{bucket}/{*key}?uploads → InitiateMultipartUpload; returns UploadId XML
POST   /{bucket}/{*key}?uploadId=X → CompleteMultipartUpload; assembles parts, saves object, returns ETag
POST   /{bucket}                → S3 POST Object (presigned POST); multipart form with policy + file
POST   /{bucket}?delete         → DeleteObjects (batch delete); XML body with key list
POST   /                        → S3 POST Object (bucketEndpoint mode); bucket from form field

# S3 implementation details:
# - SigV4Parser (ObjeX.Api/S3/SigV4Parser.cs) — parses Authorization header + presigned query params
# - SigV4Signer (ObjeX.Api/S3/SigV4Signer.cs) — canonical request, string-to-sign, HMAC key derivation
# - SigV4AuthMiddleware (ObjeX.Api/Middleware/) — orchestrates auth: lookup → timestamp → sig → payload hash
# - S3Xml helper (ObjeX.Api/S3/S3Xml.cs) — XML response builders, SecurityElement.Escape() for injection prevention
# - S3Errors constants (ObjeX.Api/S3/S3Errors.cs) — S3 error code strings
# - S3PostObjectEndpoint (ObjeX.Api/Endpoints/S3Endpoints/) — browser-based uploads via presigned POST policy
#   Auth is form-field-based (policy + X-Amz-Signature), not header SigV4. Middleware handles this as a third auth path.
#   The policy must carry a parsable expiration, otherwise 403 — it is the only time limit on a leaked signature. Malformed policy JSON is a 403 too, never a 500. Every form field needs a policy condition (403 otherwise), except policy, the X-Amz-* signing fields and x-ignore-*. Its form limit is Storage:MaxUploadBytes, else 5 GiB (S3Pipeline.PostObjectFormOptions, set for POST Object only; every other form keeps the 128 MB default).
# - S3RequestBody (ObjeX.Api/S3/) — unwraps aws-chunked bodies for PUT and UploadPart. A body counts as aws-chunked only with x-amz-content-sha256: STREAMING-* or with Content-Encoding: aws-chunked plus x-amz-decoded-content-length; Content-Encoding: aws-chunked alone is just stored metadata. SDKs send that framing whenever they stream with a trailing checksum, the CLI does so over HTTPS. AwsChunkedStream copies chunk data straight into the caller's buffer; only header lines use a fixed 1 KB scratch buffer, so a declared chunk size never sizes an allocation. A chunk size that is not hex, wider than 8 hex digits or above 1 GiB, and a body that ends before its terminating chunk, throw InvalidDataException, which the S3 exception handler answers with 400 IncompleteBody. Chunk signatures and trailer checksums are not verified.
# - ObjectDeletion (ObjeX.Api/S3/) — shared row-then-blob delete for the S3 endpoints, behind IKeyGate for its keys; DeleteManyAsync backs DeleteObjects: all rows in one DeleteObjectsAsync call, then one blob delete per key, so a metadata failure yields an <Error> for every key of the batch
# - 412 and 416 from Results.File, and the bare 400 of a parameter that does not bind (?download=abc), get an S3 error document (PreconditionFailed, InvalidRange, InvalidArgument) from a small middleware in S3Pipeline; in Development binding throws instead, and the exception handler answers the same 400
# - Every S3 response carries x-amz-request-id (HttpContext.TraceIdentifier); error documents repeat it as <RequestId>
# - ObjectHeaders (ObjeX.Api/S3/) — x-amz-meta-* plus Cache-Control, Content-Disposition, Content-Encoding (without aws-chunked), Content-Language and Expires,
#   stored together as JSON in BlobObject.CustomMetadata (and MultipartUpload.CustomMetadata from the initiate request); the UI's CustomMetadata.Parse shows only x-amz-meta-*
# - Preconditions (ObjeX.Api/S3/) — If-Match / If-None-Match on PUT and CompleteMultipartUpload (If-Match on a missing key → 404), x-amz-copy-source-if-* on CopyObject and UploadPartCopy. PUT and Complete check before the body and again behind IKeyGate right before the commit, so of parallel If-None-Match: * writers exactly one wins; the copy-source conditions are check-then-write
# - A retried CompleteMultipartUpload succeeds when the object under the key has the ETag the listed parts produce
# - Kestrel writes response headers as Latin-1 (Program.cs), so non-ASCII x-amz-meta-* values round-trip for SDKs instead of failing the response
# - SigV4Signer canonicalizes the path from IHttpRequestFeature.RawTarget (decoded once per segment) and percent-encodes per code point (Rune), so keys outside the BMP (emoji) sign; tests pass the raw target via the X-ObjeX-Test-Raw-Target header because TestServer leaves it empty
# - ContentMd5 (ObjeX.Api/S3/) — verifies the optional Content-MD5 header on PUT object, UploadPart and DeleteObjects. Decoded before the body is read: 400 InvalidDigest unless base64 of 16 bytes. Compared after: 400 BadDigest, the blob or part file is deleted, no row is written. CopyObject, POST Object and CompleteMultipartUpload do not check it; for aws-chunked bodies the digest covers the decoded payload.
# - S3MultipartEndpoint (ObjeX.Api/Endpoints/S3Endpoints/) — Initiate + Complete (single MapPost dispatch on ?uploads vs ?uploadId)
# - Parts stored at {BasePath}/_multipart/{uploadId}/{partNumber}.part; cleaned up after Complete or Abort
# - Final ETag: MD5(binary concat of part MD5 bytes) + "-" + partCount (S3 multipart format)
# - CleanupAbandonedMultipartJob — weekly by default, deletes uploads older than SystemSettings.AbandonedMultipartDays (default 7)
# - UI single-file downloads use /api/objects/{bucket}/{*key}?download=true on port 9001 (cookie auth)
# - ZIP downloads use /api/zip/{bucket}?prefix= (folders) and POST /api/zip/{bucket} (selections) on port 9001
# - Presigned URL generation: GET /api/presign/{bucket}/{*key}?expires=N (port 9001, cookie auth)
#   → PresignedUrlGenerator (ObjeX.Core/Utilities/) — pure BCL, no ASP.NET dependency
#   → Expiry defaults/max: stored in SystemSettings DB row (Id=1); configurable via Settings UI — NOT via appsettings/env vars
#   → The max is enforced in SigV4AuthMiddleware on every presigned request (client-signed URLs included), capped at 604800 s like AWS; violations get 400 AuthorizationQueryParametersError
#   → UI: link icon button opens PresignedUrlDialog — chip presets + custom number/unit input, live expiry preview
```

---

## Key NuGet Packages

| Package | Used for |
|---|---|
| `Microsoft.EntityFrameworkCore.Sqlite` | SQLite persistence |
| `EFCore.NamingConventions` | snake_case DB columns |
| `Microsoft.AspNetCore.Identity.EntityFrameworkCore` | User auth, password hashing, roles |
| `Serilog.AspNetCore` | Structured request logging |
| `Hangfire.Core` | Background job scheduling |
| `Hangfire.AspNetCore` | Hangfire DI + ASP.NET Core host integration |
| `Hangfire.Storage.SQLite` | Hangfire job store (reuses `objex.db`) |
| `Cronos` | Cron check and next-run preview for job schedules |
| `Radzen.Blazor` | UI component library |
| `Npgsql.EntityFrameworkCore.PostgreSQL`, `Hangfire.PostgreSql` | PostgreSQL persistence and job store |
| `prometheus-net.AspNetCore` | `/metrics` |
| `xunit.v3` | Tests on Microsoft.Testing.Platform |

---

## CI/CD

**`ci.yml`** — build + test gate, GitHub-hosted runner (`ubuntu-latest`). Triggers on push to `main` and all PRs, except changes to `docs/**` and `*.md` only. Runs twice, once per database (matrix `sqlite`, `postgresql`); the PostgreSQL leg sets `OBJEX_TEST_POSTGRES`, which makes `ObjeXFactory` create one PostgreSQL database per factory instead of a SQLite file. Locally: start any PostgreSQL and set `OBJEX_TEST_POSTGRES="Host=localhost;Port=5432;Username=…;Password=…"` (no `Database=`). Steps: checkout → setup .NET (from `global.json`) → restore → build Release → run xUnit test suite. A third job, `image`, builds the Docker image for amd64 without pushing it, starts it and checks `/health/ready`, `/login`, the S3 error document on port 9000 and tzdata; the release builds the image only on a tag.

**S3 conformance** — `tests/s3-conformance/run.sh` runs ceph/s3-tests (pinned commit) against this checkout: it builds, starts its own ObjeX on ports 19000/19001 with throwaway data and a random seeded credential, runs `test_s3.py` without the markers in `excluded-markers.txt` and prints the in-scope pass rate (`summarize.py`; 83% on 2026-09-30). Manual for now; `MIN_PASS_RATE` makes it a CI gate later. Run it after changing S3 endpoints.

**`cd.yml`** — triggers only on a `v*` tag push, so `latest` is always the last release. Runs the tests, builds multi-arch image (amd64/arm64) via Buildx + QEMU and pushes to GitHub Container Registry (`ghcr.io/centrolabs/objex:latest` + `ghcr.io/centrolabs/objex:<tag>`), then packages `deploy/helm/objex` with chart version `X.Y.Z` and appVersion `vX.Y.Z` and pushes it to `oci://ghcr.io/centrolabs/charts`. The image tag in the chart defaults to its appVersion; the repo copy carries `0.0.0`/`latest` placeholders. The image carries BuildKit SBOM and provenance attestations, plus a Sigstore-signed provenance from `actions/attest-build-provenance`; verify with `gh attestation verify oci://ghcr.io/centrolabs/objex:<tag> --owner centrolabs`. The `scan` job builds an SPDX SBOM of the pushed image with Syft (`anchore/sbom-action`), scans it with Grype and uploads the SARIF to Code Scanning; the scan never fails the release, because the image is already public by then. The release job attaches `objex-<tag>.spdx.json`. Uses `GITHUB_TOKEN` (automatic, no manual secrets needed).

**Release** — tag a commit on `main` as `vX.Y.Z` and push the tag; no release commit. Optional hand-written notes go in `.github/release-notes/vX.Y.Z.md`; CD puts them above the generated release notes. CD strips the `v` and passes the rest as the `VERSION` build arg (`-p:Version`), builds and pushes the image and creates the GitHub release. `Directory.Build.props` keeps `<Version>0.0.0</Version>`, so the lock files never change on a release. The nav footer shows `ObjeX <version> (<sha>)`, and `ObjeX dev (<sha>)` for a local build, whose version is 0.0.0 (`AppVersion.Display`); the sha comes from the SDK locally and from the `SOURCE_REVISION` build arg in Docker. The same arg sets the image labels `org.opencontainers.image.revision` and `org.opencontainers.image.source`.

**`.github/dependabot.yml`** — weekly Monday PRs: one `nuget` group for all minor and patch updates (major updates come as single PRs, max 5 open) and one `github-actions` group.

**`.dockerignore`** is present at repo root. It excludes `src/**/bin/`, `src/**/obj/`, `data/`, `.git/`, IDE folders, and local config overrides (`appsettings.Development.json`). Without it, `docker build` would send ~230MB of build artifacts as context on every build.

---

## Run Locally

```bash
cd src/ObjeX.Api
dotnet run
# → http://localhost:9001  (login: admin / admin, forced password change on first login)
# → http://localhost:9001/jobs       (background jobs, Admin)
# → http://localhost:9001/jobs       (Jobs page; the Hangfire dashboard is at /hangfire)
# → http://localhost:9001/health
```

## Database Provider

ObjeX supports SQLite (default) and PostgreSQL. Set via `Database:Provider` config or `DATABASE_PROVIDER` env var.

| Provider | Value | Connection string example |
|---|---|---|
| SQLite (default) | `sqlite` | `Data Source=./data/db/objex.db` |
| PostgreSQL | `postgresql` | `Host=localhost;Database=objex;Username=objex;Password=secret` |

Invalid provider or mismatched connection string → fail-fast at startup with clear error.

Hangfire storage follows the same switch: `Hangfire.Storage.SQLite` for SQLite, `Hangfire.PostgreSql` for PostgreSQL. SQLite PRAGMAs (WAL, busy_timeout) only run on SQLite.

**Docker Compose with Postgres:** `docker compose -f deploy/docker-compose.postgres.yml up`

## EF Migrations

**Dual-provider setup:** SQLite migrations live in `ObjeX.Infrastructure/Migrations/`. PostgreSQL migrations live in `ObjeX.Migrations.PostgreSql/Migrations/`. Each assembly is independent.

```bash
cd src/ObjeX.Api

# SQLite migration (default)
dotnet ef migrations add <Name> --project ../ObjeX.Infrastructure

# PostgreSQL migration (requires a running Postgres instance)
Database__Provider=postgresql \
  ConnectionStrings__DefaultConnection="Host=localhost;Port=5432;Database=objex;Username=objex;Password=objex" \
  dotnet ef migrations add <Name> --project ../ObjeX.Migrations.PostgreSql

# Apply — or just run the app (auto-migrates on startup)
dotnet ef database update
```

When adding a new model or changing an existing one, generate a migration for **both** providers.
