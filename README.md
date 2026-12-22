# PermissionManager.AspNetCore

**English** | [Türkçe](README.tr.md)

A **global authentication + controller/method-level authorization** package for ASP.NET Core.

Targets **.NET 10** (LTS) and **.NET 11**.

```bash
dotnet add package PermissionManager.AspNetCore --prerelease
```

- Users sign in with their **user name**, **email** or **either one** (chosen in `Program.cs`) and receive a JWT.
- **Refresh tokens**: a short-lived access token + a long-lived refresh token that rotates on every use. If a stolen token is reused, all of that user's sessions are closed.
- **Account lockout**: repeated wrong passwords temporarily lock the account; it can be unlocked from the admin UI.
- **Forgot password**: a one-time reset link by email, sent from **your own SMTP server** (or your own sender). Configurable **password rules** and users **changing their own password**.
- **Audit log**: who did what and when, who gave which role to whom; sign-ins, failed attempts, password actions. Its own page in the admin UI.
- **Request logging**: every HTTP request with method, path, status, duration, IP, user, headers, request and response body; password/token fields are masked. Written to the database, to ILogger (Serilog → Elastic) or to your own sink.
- **Every controller and action in the app is discovered automatically at startup** and stored as a permission (`Products.Delete`, `Orders.GetAll` ...).
- A single **global filter** checks every request; you don't need to put `[Authorize]` on your controllers.
- **Minimal API** support: endpoints protected with `.RequirePermission("Reports")` join the permission list too.
- **Human-readable permission names** (`[PermissionDisplay("Delete product")]`); permissions not given to any role are marked "New" in the UI.
- **Active sessions**: see where you're signed in and sign out with one click; a signed-out session's token stops working right away.
- **Email encryption**: emails are stored AES-256-GCM encrypted; login and lookups keep working.
- **Frontend helper** (`/pm-client.js`): login, automatic token refresh, `pm.can("Products.Delete")` and hiding buttons/menus with `data-pm-permission`.
- **Rate limiting**: per user/IP request limits plus a strict limit on login endpoints against password guessing; over-limit requests get 429.
- Flow: **user → role(s) → controller/method**. Permissions are granted to roles only; a user can have several roles and gets the combined permissions of all of them. Permissions are never granted directly to a user.
- **A single SuperAdmin**: has access to everything and is the only one who manages users, roles and permissions. Whoever installs the package sets its user name and password in `Program.cs` with `UseAdmin(...)`. The SuperAdmin can't make another user a SuperAdmin.
- A built-in **admin UI**: at `/pm-admin` you manage users, roles and controller → method permissions with checkboxes. No extra setup needed.
- A ready-made REST API (`api/pm/...`) for managing users, roles and permissions.
- Database-agnostic (SQL Server, PostgreSQL, SQLite, MySQL... anything EF Core supports).
- Permission cache in memory or in **Redis**, your choice.

## Folder structure

```
PermissionManager/
├── src/PermissionManager/        ← NuGet package (class library)
│   ├── AdminUi/                  ← Built-in admin UI (embedded in the package)
│   ├── Client/                   ← Frontend helper: pm-client.js + pm-client.d.ts
│   ├── Authorization/            ← Global filter, attributes, permission keys, discovery
│   ├── Controllers/              ← Management API (auth, users, roles, permissions)
│   ├── Data/                     ← EF Core DbContext
│   ├── Entities/                 ← User, Role, Permission and join tables
│   ├── Extensions/               ← AddPermissionManager / InitializePermissionManagerAsync / admin UI middleware
│   ├── Models/                   ← Request/response DTOs
│   ├── Options/                  ← Settings
│   ├── RateLimiting/             ← Rate limiting
│   ├── RequestLogs/              ← Request logging
│   ├── Security/                 ← Email encryption
│   └── Services/                 ← Permission service, cache (Memory/Redis), tokens, startup sync
├── samples/SampleApi/            ← Sample project running on PostgreSQL + Swagger UI
└── tests/PermissionManager.Tests ← xUnit integration tests
```

## Quick start (sample project)

The sample project uses PostgreSQL. Start it with Docker:

```bash
docker run -d --name pm-postgres \
  -e POSTGRES_USER=admin -e POSTGRES_PASSWORD=admin -e POSTGRES_DB=permissionmanager \
  -p 5432:5432 postgres:18

cd samples/SampleApi
dotnet run
```

If you don't want Docker, swap the `UseNpgsql` line in `Program.cs` for the commented `UseSqlite` line; SQLite needs no setup.

**With the admin UI:** open `http://localhost:5080/pm-admin` and sign in with `admin` / `Admin123!`. Define roles and users there.

**With Swagger (to try the API by hand):**

1. Open `http://localhost:5080/swagger` in your browser.
2. `POST /api/pm/auth/login` → `{ "userName": "admin", "password": "Admin123!" }`
3. No need to paste the token anywhere: Swagger UI stores the token from the login response and adds it to every following request. To switch users, just log in again.
4. `GET /api/pm/permissions` → shows the full controller → method tree.
5. Create a role and grant permissions:
   ```json
   POST /api/pm/roles
   { "name": "Sales", "description": "Can view products", "permissionKeys": ["Products.GetAll", "Products.GetById"] }
   ```
6. Create a user:
   ```json
   POST /api/pm/users
   { "userName": "ali", "password": "Ali12345", "roleIds": [2] }
   ```
7. Sign in as `ali`: `GET /api/products` → **200**, `DELETE /api/products/1` → **403**.

## Admin UI

While your app is running, open `http://localhost:PORT/pm-admin` and sign in as admin.

- **Users:** add users, activate/deactivate, change passwords and assign one or more roles. Below that, the permissions the user has through their roles are shown read-only, labelled with the role they come from.
- **Roles:** add and delete roles and pick permissions from the controller → method tree. Click a controller header to select all of its methods at once.
- **Only the SuperAdmin can sign in to the UI.** Any other user who signs in sees "Only the SuperAdmin can access this screen".
- The SuperAdmin role can't be selected in the user form; there is a single SuperAdmin who can't remove their own role, delete or deactivate their own account.

- The left sidebar switches between the **Users** and **Roles** pages. After creating, saving, assigning roles, deleting or unlocking, a "Done" dialog appears; deletes ask for confirmation first.
- **Multilingual:** pick the language at the top right and on the sign-in screen (Turkish and English for now). The choice is remembered in the browser; the browser's language is used on first visit.

To change the address set `"AdminUiPath": "/admin"`; to turn it off set `"EnableAdminUi": false`.

### Adding / removing languages

Translations live in `src/PermissionManager/AdminUi/i18n/`, one **key-value JSON** file per language:

```json
// en.json
{
  "_name": "English",       // name shown in the language picker
  "_locale": "en-US",       // date/time format
  "nav.users": "Users",
  "users.create": "Create user",
  "roles.userCount": "{n} users",
  ...
}
```

- **New language:** copy `en.json` to e.g. `de.json` and translate the values. After rebuilding the package it shows up in the language picker automatically; no code changes.
- **Removing a language:** delete the file.
- Missing keys fall back to English. Placeholders such as `{n}` and `{name}` must stay as they are.
- Server error responses carry a stable `code` (e.g. `"code": "username_taken"`); the UI translates it with the `errors.username_taken` key. Your own frontend can use the same codes.

## Adding it to your project

### 1) Install the package

```bash
dotnet add package PermissionManager.AspNetCore --prerelease
```

To build it from source instead:

```bash
dotnet pack src/PermissionManager -c Release -o ./artifacts
dotnet nuget add source /full/path/PermissionManager/artifacts --name LocalPackages
dotnet add package PermissionManager.AspNetCore --prerelease
```

### 2) Program.cs

```csharp
builder.Services.AddControllers();

builder.Services.AddPermissionManager(o =>
{
    builder.Configuration.GetSection("PermissionManager").Bind(o);
    o.ConfigureDbContext = db => db.UseSqlServer(builder.Configuration.GetConnectionString("Default"));
    o.UseAdmin("admin", builder.Configuration["AdminPassword"]!);   // first admin
});

var app = builder.Build();

await app.InitializePermissionManagerAsync();

app.UseAuthentication();
app.UsePermissionManagerRateLimiting();   // rate limiting (when o.UseRateLimiting() is on)
app.UseAuthorization();
app.MapControllers();
app.Run();
```

Add the EF Core provider package (same major version as your .NET) for your database to your own project (e.g. `Microsoft.EntityFrameworkCore.SqlServer`, `Npgsql.EntityFrameworkCore.PostgreSQL`).

`UseAdmin` only runs when the database has **no users at all**, i.e. on first startup. Once the admin exists, later startups don't recreate it or reset its password; the password is changed from the admin UI. If there are no users and no admin details are given, the app stops with a clear error message.

Read the password from user-secrets or an environment variable instead of hard-coding it:

```bash
dotnet user-secrets init
dotnet user-secrets set "AdminPassword" "AStrongPassword!"
```

### 3) appsettings.json

```json
"PermissionManager": {
  "Jwt": {
    "Issuer": "MyApp",
    "Audience": "MyApp",
    "SigningKey": "a-secret-key-of-at-least-32-characters-here",
    "ExpiryMinutes": 15
  }
}
```

That's it. When you add a new controller or method, the app adds it to the permission list on its next startup.

## Attributes

| Attribute | Behavior |
|---|---|
| *(none)* | Requires sign-in + the `Controller.Action` permission |
| `[SkipPermissionCheck]` | Requires sign-in only; not shown in the permission list |
| `[SuperAdminOnly]` | SuperAdmin only; not shown in the permission list or Swagger, can't be granted to anyone |
| `[AllowAnonymous]` | Public |
| `[PermissionDisplay("Delete product", Description = "...")]` | Human-readable permission name in the admin UI (description shown as a tooltip) |
| `[PermissionGroup("Products")]` | The controller's group name in the admin UI |

Permission key format: `Controller.Action`, or `Area.Controller.Action` when an area is used.
Overloads with the same name (`Get()` and `Get(int id)`) share one permission; give the methods different names if you want separate permissions.

### Human-readable permission names

```csharp
[PermissionGroup("Products")]
public class ProductsController : ControllerBase
{
    [HttpDelete("{id:int}")]
    [PermissionDisplay("Delete product", Description = "Permanently deletes the product")]
    public IActionResult Delete(int id) => NoContent();
}
```

When editing a role the admin UI shows "Products › Delete product", with the technical key (`Products.Delete`) in small text below.
Search matches the display name, the description and the key. Names are read from code, so there is no extra database column:
change the attribute and restart. Without an attribute the method name is shown.

Permissions **not given to any role yet** are marked "New" (and the group header shows e.g. "3 new"),
so after adding an endpoint you can quickly see what still needs assigning; the "Only new" checkbox lists just those.

### Minimal APIs

Minimal API endpoints use the same permission system. Add `RequirePermission` to the endpoint (or group) you want to protect:

```csharp
// Each endpoint in the group gets "Reports." + WithName  →  Reports.Daily, Reports.Monthly
var reports = app.MapGroup("/api/reports")
    .RequirePermission("Reports")
    .WithPermissionGroup("Reports");

reports.MapGet("/daily", () => ...).WithName("Daily").WithPermissionDisplay("View daily report");
reports.MapGet("/monthly", () => ...).WithName("Monthly");
reports.MapGet("/ping", () => "pong").SkipPermissionCheck();   // sign-in only
reports.MapGet("/info", () => "...").AllowAnonymous();         // public

// A full key for a single endpoint
app.MapPost("/api/reports/export", () => ...).RequirePermission("Reports.Export");

// SuperAdmin only (hidden from the permission list and Swagger)
app.MapPost("/api/maintenance/reindex", () => ...).SuperAdminOnly();
```

| Usage | Permission key |
|---|---|
| `.RequirePermission("Reports.Export")` (full key containing a dot) | `Reports.Export` |
| `.RequirePermission("Reports")` on a group + `.WithName("Daily")` | `Reports.Daily` |
| `.RequirePermission("Reports")` on a group, no name | `Reports.GET /api/reports/daily` |
| `.RequirePermission()` (no argument) | `Minimal.<WithName>` or `Minimal.GET /path` |

Notes:
- Minimal endpoints without `RequirePermission` are left alone (no check, not listed).
  This is the difference from controllers: controllers are protected by default, minimal APIs opt in.
- Responses match controllers: 401 when not signed in, 403 without permission (`{ "code": "forbidden", "permission": "Reports.Daily" }`).
- Minimal endpoints are usually mapped after `InitializePermissionManagerAsync`, so the permission list is refreshed
  in the background right after the app starts; nothing extra is needed.
- Use `WithName` to keep keys stable; for unnamed endpoints the key changes if the route changes
  (the old permission is then marked "Not in code").

## Management API

| Method | Endpoint | Description |
|---|---|---|
| POST | `/api/pm/auth/login` | Sign in, returns a JWT (public). Body: `userName` or `email` + `password`, depending on the login method |
| GET | `/api/pm/auth/me` | Roles and permissions of the signed-in user |
| GET | `/api/pm/permissions` | All permissions (controller/minimal group → method tree); each has `displayName`, `description`, `roleCount` (0 = new), `isStale` |
| POST | `/api/pm/auth/refresh` | Get new tokens with a refresh token (public) |
| POST | `/api/pm/auth/logout` | Revoke a refresh token (public) |
| GET / POST | `/api/pm/users` | List / create users |
| GET / PUT / DELETE | `/api/pm/users/{id}` | Get / update (email, active) / delete |
| PUT | `/api/pm/users/{id}/password` | Change password (removes the lock, closes sessions) |
| POST | `/api/pm/users/{id}/unlock` | Unlock a locked account |
| POST | `/api/pm/auth/change-password` | Change own password (any signed-in user) |
| POST | `/api/pm/auth/forgot-password` | Send a reset email (public) |
| POST | `/api/pm/auth/reset-password` | Set a new password with the token from the email (public) |
| GET | `/api/pm/auth/sessions` | Own active sessions |
| DELETE | `/api/pm/auth/sessions/{id}` | Sign out one of own sessions |
| POST | `/api/pm/auth/sessions/revoke-others` | Sign out all sessions except this device |
| GET / DELETE | `/api/pm/users/{id}/sessions` | A user's sessions / sign out all |
| DELETE | `/api/pm/users/{id}/sessions/{sessionId}` | Sign out one of a user's sessions |
| GET | `/api/pm/audit` | Audit log (`skip`, `take`, `action`, `search`) |
| GET | `/api/pm/request-logs` | Request logs without bodies (`skip`, `take`, `method`, `status` = `2xx`/`4xx`/`404`…, `path`, `user`, `ip`) |
| GET | `/api/pm/request-logs/{id}` | Full details of one request (headers, bodies, error) |
| PUT | `/api/pm/users/{id}/roles` | Assign roles (`{ "roleIds": [..] }`) |
| GET / POST | `/api/pm/roles` | List / create roles |
| GET / PUT / DELETE | `/api/pm/roles/{id}` | Get / update / delete |
| PUT | `/api/pm/roles/{id}/permissions` | Assign the role's permissions |

**Swagger / OpenAPI:** `[SuperAdminOnly]` endpoints (including user, role and permission management) are **hidden** from the API docs; Swagger only lists `login`, `logout`, `refresh`, `me` and your app's own endpoints. The endpoints keep working (the admin UI uses them). To show them: `"HideSuperAdminOnlyFromApiDocs": false`.

Apart from `auth`, the management endpoints are **SuperAdmin only** (`[SuperAdminOnly]`). They don't appear in the permission list and can't be granted to any role or user; everyone else gets 403. The `SuperAdmin` role can't be assigned to any user through the API either (400).

## Settings

| Setting | Default | Description |
|---|---|---|
| `ConfigureDbContext` | — (required) | EF Core provider |
| `TablePrefix` | `Pm_` | Table name prefix |
| `Schema` | `null` | Database schema |
| `SuperAdminRoleName` | `SuperAdmin` | Role with access to everything |
| `CreateTablesIfMissing` | `true` | Create tables at startup if they don't exist |
| `RemoveStalePermissions` | `false` | Delete permissions of actions removed from code at startup |
| `ConfigureJwtAuthentication` | `true` | Let the package configure JWT auth |
| `EnableManagementApi` | `true` | Enable the `api/pm/...` controllers |
| `EnableAdminUi` | `true` | Enable the built-in admin UI |
| `HideSuperAdminOnlyFromApiDocs` | `true` | Hide `[SuperAdminOnly]` endpoints from Swagger / OpenAPI |
| `AdminUiPath` | `/pm-admin` | Admin UI address |
| `EnableClientScript` | `true` | Serve the frontend helper (`/pm-client.js`) |
| `ClientScriptPath` | `/pm-client.js` | Frontend helper address (types: same name + `.d.ts`) |
| `EmailEncryption.Enabled` / `Key` | `false` / — | Email encryption (`o.UseEmailEncryption(key)` turns it on) |
| `EmailEncryption.OldKeys` | — | Old key(s) when changing the key; moved to the new key at startup |
| `LoginWith` | `UserName` | `UserName`, `Email` or `UserNameOrEmail` |
| `Jwt.ExpiryMinutes` | `15` | Access token lifetime (minutes) |
| `Jwt.EnableRefreshTokens` | `true` | Issue refresh tokens |
| `Jwt.RefreshTokenExpiryDays` | `14` | Refresh token lifetime (days) |
| `Lockout.Enabled` | `true` | Account lockout |
| `Lockout.MaxFailedAttempts` | `5` | Wrong attempts before locking |
| `Lockout.Duration` | `00:15:00` | Lock duration |
| `CacheMode` | `Memory` | `Memory`, `Redis` or `Distributed` |
| `RedisConnectionString` | — | Redis connection (required when `CacheMode = Redis`) |
| `RedisInstanceName` | `PermissionManager:` | Redis key prefix |
| `PermissionCacheDuration` | `00:10:00` | Permission cache duration |
| `Password.MinLength` | `6` | Minimum password length |
| `Password.RequireUppercase` / `RequireLowercase` / `RequireDigit` / `RequireNonAlphanumeric` | `false` | Password rules |
| `Smtp.Host`, `Port`, `UserName`, `Password`, `EnableSsl`, `FromAddress`, `FromName` | — | SMTP server for email |
| `PasswordReset.Enabled` | `true` | Forgot password (needs an email sender) |
| `PasswordReset.TokenLifetime` | `00:30:00` | Reset link lifetime |
| `PasswordReset.ResetUrl` | — | Your own page for the link; admin UI if empty |
| `PasswordReset.AppName` | `PermissionManager` | App name shown in the email |
| `AuditLog.Enabled` | `true` | Audit log |
| `AuditLog.RetentionDays` | `90` | Entries older than this are deleted (0 = never) |
| `RequestLogging.Enabled` | `false` | Request logging (`o.UseRequestLogging()` turns it on) |
| `RateLimiting.Enabled` | `false` | Rate limiting (`o.UseRateLimiting()` turns it on) |
| `RateLimiting.Global` | 100 / minute, per user or IP | Global limit for all requests (`null` = none) |
| `RateLimiting.Auth` | 10 / minute, per IP | Strict limit for login and password endpoints (`null` = none) |
| `RateLimiting.Policies` / `ExcludedPaths` | — | Named rules / paths without a global limit |
| `RequestLogging.WriteToDatabase` / `WriteToLogger` | `true` / `false` | Targets |
| `RequestLogging.CaptureHeaders` / `CaptureRequestBody` / `CaptureResponseBody` | `true` | What to capture |
| `RequestLogging.MaxBodyBytes` | `32768` | Maximum stored body size |
| `RequestLogging.ExcludePaths` | `/swagger`, `/openapi`, `/favicon.ico`, `/health` | Paths that aren't logged |
| `RequestLogging.MaskedFields` | `password`, `accessToken`, `refreshToken`, `token`… | Fields replaced with `***` |
| `RequestLogging.RetentionDays` | `30` | Entries older than this are deleted |

## Login method: user name or email?

You decide in `Program.cs` what users sign in with:

```csharp
builder.Services.AddPermissionManager(o =>
{
    // ...
    o.LoginWithUserName();              // user name + password (default, same as writing nothing)
    // o.LoginWithEmail();              // email + password
    // o.LoginWithUserNameOrEmail();    // user name or email + password

    o.UseAdmin("admin@company.com", "AStrongPassword123!");   // with email login the first argument can be an email
});
```

| | `LoginWithUserName` | `LoginWithEmail` | `LoginWithUserNameOrEmail` |
|---|---|---|---|
| Login request | `{ "userName": "ali", "password": "..." }` | `{ "email": "ali@company.com", "password": "..." }` | `{ "userName": "ali" or "ali@company.com", "password": "..." }` |
| Email | Optional | **Required** | Optional |
| User name | Required | The email is used if left empty | The email is used if left empty |

- Emails are **unique** in every mode and stored in lower case; `Ali@Company.com` and `ali@company.com` are treated as the same.
- In `LoginWithUserNameOrEmail` mode a user name can't match another user's email, so sign-in is never ambiguous.
- The admin UI adapts to the chosen method: the login screen says "Email" or "User name or email", and the email field becomes required in email mode.
- You can also choose it from appsettings: `"LoginWith": "Email"` (`UserName`, `Email`, `UserNameOrEmail`).
- You can change the method later. If you switch from user name to email, add emails from the admin UI for users who don't have one so they can sign in.

## Sessions: access token + refresh token

The login response returns two tokens:

```json
{
  "accessToken": "eyJ...",            // 15 minutes: send as Authorization: Bearer ... on every request
  "expiresAt": "2026-12-18T20:15:00Z",
  "refreshToken": "Xk3...",           // 14 days: only used to get new tokens
  "refreshTokenExpiresAt": "2027-01-01T20:00:00Z",
  "userName": "ali"
}
```

| Endpoint | What it does |
|---|---|
| `POST /api/pm/auth/refresh` `{ "refreshToken": "..." }` | Issues a new access + refresh token and revokes the old one |
| `POST /api/pm/auth/logout` `{ "refreshToken": "..." }` | Revokes the refresh token |

- When a request gets **401**, the frontend calls `refresh` and retries; users don't need to sign in again for 14 days. The admin UI already does this.
- The refresh token **rotates on every use**. If an old token shows up again (it may have been stolen), **all of that user's sessions are closed**.
- Changing the password or deactivating the user revokes all of their refresh tokens.
- Only the SHA-256 hash of a token is stored in the database, never the token itself.
- Lifetimes: `o.UseTokenLifetime(TimeSpan.FromMinutes(15), TimeSpan.FromDays(14))`, or `Jwt.ExpiryMinutes` / `Jwt.RefreshTokenExpiryDays` in appsettings. Turn off with `Jwt.EnableRefreshTokens: false`.

## Account lockout

On by default: after **5 wrong passwords** the account is locked for **15 minutes**.

```csharp
o.UseLockout(maxFailedAttempts: 5, duration: TimeSpan.FromMinutes(15));
// o.DisableLockout();
```

- While locked, even the correct password is rejected. The API returns **429** with the remaining time (seconds) in the `Retry-After` header.
- A successful sign-in resets the failed-attempt counter.
- Locked users are labelled "Locked" in the admin UI and can be unlocked with the **Unlock** button (`POST /api/pm/users/{id}/unlock`). An admin password reset also removes the lock.
- From appsettings: `"Lockout": { "Enabled": true, "MaxFailedAttempts": 5, "Duration": "00:15:00" }`.

## Password rules

```csharp
o.UsePasswordPolicy(minLength: 8, requireUppercase: true, requireLowercase: false, requireDigit: true, requireNonAlphanumeric: false);
```

The rules apply to creating users, changing and resetting passwords, and the `UseAdmin` password. For a password that doesn't comply, the API returns 400 with codes such as `password_too_short`, `password_requires_uppercase`, `password_requires_digit`; the admin UI shows them in the selected language.

## Forgot password (email)

Emails are sent from **your own SMTP server**; you provide the details, just like the database:

```csharp
o.UseSmtp(
    host: "smtp.company.com", port: 587,
    userName: "noreply@company.com", password: builder.Configuration["SmtpPassword"],
    fromAddress: "noreply@company.com", fromName: "Company Admin");
```

or in appsettings:

```json
"PermissionManager": {
  "Smtp": { "Host": "smtp.company.com", "Port": 587, "UserName": "noreply@company.com", "Password": "...", "EnableSsl": true, "FromAddress": "noreply@company.com", "FromName": "Company Admin" }
}
```

If you use a service such as SendGrid, Amazon SES or Mailgun, implement `IPmEmailSender` and call `o.UseEmailSender<MySender>()`.

**Flow:**
1. **Forgot password** on the sign-in screen → enter user name / email (`POST /api/pm/auth/forgot-password`).
2. A **one-time** link valid for 30 minutes goes to the user's registered email (in Turkish or English, following the UI language).
3. The link opens the admin UI's **new password** page. If you have your own frontend, `o.UsePasswordReset("https://app.company.com/reset-password")` sends the link there with `?token=...`; your page calls `POST /api/pm/auth/reset-password`.
4. Once the new password is saved, all of the user's sessions are closed and any lock is removed.

- Whether an account exists is never revealed: the request always returns 204.
- At most one email per minute goes to the same user.
- Without an email sender the feature is off; the link isn't shown on the sign-in screen and the API returns 404 (`password_reset_disabled`).

## Changing your own password

In the admin UI use **Change my password** on the **Security** page (your name at the top right also leads there). API: `POST /api/pm/auth/change-password` `{ "currentPassword": "...", "newPassword": "..." }`; any signed-in user can use it. Sessions on other devices are closed and new tokens are returned for the current one.

## Audit log

Who did what and when. On the **Audit log** page of the admin UI you can filter by action type and search by person/target name.

Recorded: successful / failed sign-ins (with the reason), account locks, sign-outs, suspicious token reuse, password changes / resets, creating / updating / deleting / unlocking users and admin password changes, role assignments (**roles added / removed**), creating / updating / deleting roles, role permission changes (**permissions added / removed**). The IP address is kept too.

- Entries older than 90 days are deleted at startup: `o.UseAuditLog(retentionDays: 180)` (0 = never). To turn it off: `o.DisableAuditLog()`.
- You can write your own app's events too:
  ```csharp
  public class OrdersController(IPmAuditLog audit) : ControllerBase
  {
      [HttpPost("{id}/cancel")]
      public async Task<IActionResult> Cancel(int id)
      {
          // ...
          await audit.WriteAsync("order_cancelled", "order", id.ToString(), $"Order #{id}");
          return Ok();
      }
  }
  ```

## Request logging

Logs every HTTP request: **method, path, query, status code, duration, IP, User-Agent, Referer, signed-in user, the Controller.Method it hit, request headers, request body, response body** and any **error**. Off by default:

```csharp
o.UseRequestLogging();                       // writes to the database (Pm_RequestLogs)

o.UseRequestLogging(log =>
{
    log.ToLogger();                          // also write to ILogger → Serilog to Elastic, Seq, files...
    log.To<ElasticRequestLogSink>();         // your own target
    log.ToDatabase(db => db.UseNpgsql(logConn));   // write logs to a separate database
    log.Exclude("/health", "/metrics");
    log.Mask("nationalId", "iban");          // extra fields to mask
    log.CaptureResponseBody = false;
    log.RetentionDays = 14;
});
```

On the admin UI's **Request logs** page you can filter by method, status (2xx/4xx/5xx), path, user and IP; clicking a row opens the headers and formatted bodies.

**Security and performance:**
- `password`, `currentPassword`, `newPassword`, `accessToken`, `refreshToken`, `token`, `secret`, `apiKey`, `cardNumber`, `cvv`… are replaced with `***` in JSON, forms and query strings. The `Authorization` header is stored as `Bearer ***`, `Cookie` as `***`.
- Only text content (JSON, XML, forms, text) is captured; file/image bodies aren't. Bodies are stored up to 32 KB; the rest is cut.
- Entries are written **in the background in batches**, not during the request, so the API doesn't slow down. If the queue fills up, entries are skipped and requests aren't affected.
- The admin UI page, Swagger, `/openapi`, `/health` and the API that reads the logs aren't logged.
- Behind a proxy / load balancer, add ASP.NET Core's `UseForwardedHeaders()` middleware to get the real client IP.

**Writing to Elasticsearch** — two ways:

1. **Via ILogger (recommended):** `log.ToLogger()` + Serilog's Elasticsearch sink. Every field (`RequestPath`, `StatusCode`, `UserName`, `RequestBody`…) goes as a structured property.
2. **Your own sink:**
   ```csharp
   public class ElasticRequestLogSink(IHttpClientFactory http) : IPmRequestLogSink
   {
       public async Task WriteAsync(IReadOnlyList<PmRequestLog> batch, CancellationToken ct)
       {
           var body = new StringBuilder();
           foreach (var e in batch)
               body.Append("{\"index\":{}}\n").Append(JsonSerializer.Serialize(e)).Append('\n');
           using var content = new StringContent(body.ToString(), Encoding.UTF8, "application/x-ndjson");
           await http.CreateClient("elastic").PostAsync("/request-logs/_bulk", content, ct);
       }
   }
   ```
   Entries arrive in the background in batches (200 by default).

## Rate limiting

A user or IP that sends too many requests gets **429 Too Many Requests**, so your server stays up under heavy
or abusive traffic. Turn it on in two steps:

```csharp
builder.Services.AddPermissionManager(o =>
{
    // ...
    o.UseRateLimiting();   // defaults: 100/minute per user or IP, 10/minute per IP for login
});

var app = builder.Build();
await app.InitializePermissionManagerAsync();

app.UseAuthentication();
app.UsePermissionManagerRateLimiting();   // AFTER UseAuthentication (so limits can be counted per user)
app.UseAuthorization();
```

> If you forget `app.UsePermissionManagerRateLimiting()`, no limit is applied and a warning is logged at startup.

### Settings

```csharp
using PermissionManager.RateLimiting;   // RateLimitKey, RateLimitAlgorithm

o.UseRateLimiting(r =>
{
    // Global limit: applies to every request
    r.GlobalLimit(200, TimeSpan.FromMinutes(1));                       // per user or IP
    // r.GlobalLimit(1000, TimeSpan.FromMinutes(1), RateLimitKey.Ip);  // per IP only
    // r.DisableGlobalLimit();

    // Login, refresh, forgot password, reset password, change password: strict limit against password guessing
    r.AuthLimit(5, TimeSpan.FromMinutes(1));
    // r.DisableAuthLimit();

    // Named rules for heavy endpoints
    r.AddPolicy("reports", 10, TimeSpan.FromMinutes(1));
    r.AddPolicy("upload", 3, TimeSpan.FromMinutes(1), RateLimitKey.User, RateLimitAlgorithm.FixedWindow);

    // Paths excluded from the global limit
    r.Exclude("/health", "/metrics");
});
```

Attach a named rule to an endpoint (with .NET's own attributes):

```csharp
using Microsoft.AspNetCore.RateLimiting;

[EnableRateLimiting("reports")]           // controller or action
public class ReportsController : ControllerBase { ... }

[DisableRateLimiting]                     // no limit at all for this endpoint (including the global one)
public IActionResult Ping() => Ok();

app.MapGet("/api/reports/daily", ...).RequireRateLimiting("reports");   // minimal API
app.MapGroup("/api/reports").RequireRateLimiting("reports");             // whole group
```

A request counts against both the global limit and the named rule; whichever runs out first returns 429.

| Option | Meaning |
|---|---|
| `RateLimitKey.UserOrIp` (default) | Per user when signed in, per IP otherwise |
| `RateLimitKey.Ip` | Per IP |
| `RateLimitKey.User` | Per user (IP for anonymous requests) |
| `RateLimitKey.Everyone` | One shared counter (the endpoint's total capacity) |
| `RateLimitAlgorithm.SlidingWindow` (default) | Counts the last window; no sudden reset at the window boundary |
| `RateLimitAlgorithm.FixedWindow` | Counter resets at the start of each window |
| `RateLimitAlgorithm.TokenBucket` | Allows a burst up to the limit; capacity refills gradually over the window |

It can also be set in `appsettings.json` (if you use `GetSection("PermissionManager").Bind(o)`):

```json
"PermissionManager": {
  "RateLimiting": {
    "Enabled": true,
    "Global": { "PermitLimit": 200, "Window": "00:01:00" },
    "Auth": { "PermitLimit": 5, "Window": "00:01:00", "PartitionBy": "Ip" },
    "Policies": { "reports": { "PermitLimit": 10, "Window": "00:01:00" } },
    "ExcludedPaths": [ "/health" ]
  }
}
```

### Response

```http
HTTP/1.1 429 Too Many Requests
Retry-After: 42

{ "error": "Too many requests", "code": "rate_limited", "retryAfterSeconds": 42, "details": ["42"] }
```

The admin UI shows it as "Too many requests. Try again in 42 seconds."
Rejected requests are logged as warnings; with request logging on, they appear as 429 on the "Request logs" page.

### Notes
- **Behind a proxy / load balancer** (Nginx, IIS, Azure, Cloudflare...) every request seems to come from the proxy's IP
  and everyone shares one counter. Use `app.UseForwardedHeaders(...)` to get the real IP (before `UsePermissionManagerRateLimiting`).
- Counters live **in server memory**; with several servers each keeps its own counter
  (100/minute on 2 servers → up to ~200 in total).
- Even with the global limit off, the name `PmRateLimitPolicies.Auth` (`"pm-auth"`) is used by the package; don't use it for your own rule.
- If you also call `builder.Services.AddRateLimiter(...)` yourself you can add named rules there,
  but don't set `GlobalLimiter` (it would replace the package's one).

## Active sessions

Each sign-in opens a **session** (device): browser/device, IP, sign-in time and last activity are recorded.
The session continues as the refresh token is renewed, and ends on logout.

- On the **Security** page you see your own sessions and sign them out one by one or with "Sign out other sessions".
- The SuperAdmin sees and signs out a user's sessions under **Users → user → Active sessions**.
- A signed-out session's **access token stops working right away** (no waiting for its 15 minutes to run out), and its refresh token is rejected.
- Changing your password signs out your other devices; this device continues. Deactivating a user or an admin
  setting their password signs out all their sessions.

```js
const list = await pm.sessions.list();   // [{ id, deviceName: "Chrome · macOS", ipAddress, createdAt, lastSeenAt, isCurrent }]
await pm.sessions.revoke(list[1].id);
await pm.sessions.revokeOthers();
```

In your own code: inject `IPmSessionService` (`ListAsync`, `RevokeAsync`, `RevokeAllAsync`).

> The session check runs in the package's permission filter: controllers and minimal APIs protected with `RequirePermission`.
> On endpoints outside the package that only use `[Authorize]`, a signed-out session's token keeps working until it expires.

## Email encryption

User emails can be stored **encrypted** in the database. Even if a backup or the table leaks, the emails can't be read.
Login, forgot password, the uniqueness check and the admin UI keep working as usual.

```csharp
builder.Services.AddPermissionManager(o =>
{
    // ...
    o.UseEmailEncryption(builder.Configuration["PmEmailKey"]!);
});
```

Generate a key and keep it **out of your code**, in an environment variable or secret store:

```bash
openssl rand -base64 32
export PmEmailKey="the-generated-key"            # or: dotnet user-secrets set PmEmailKey "..."
```

How it works:

- Emails are encrypted with **AES-256-GCM** (random nonce per record; the same email never looks the same twice).
- An **HMAC-SHA256** digest of the email is stored for lookups; login and "is this email taken?" use it without decrypting.
- The encryption and digest keys are derived separately from your key (HKDF).
- Stored values start with `pm1:...`. No extra columns or tables; it works with existing databases.
- The management API and admin UI (SuperAdmin only) show emails **decrypted**.
- Emails are shortened in the audit log (`v***@company.com`); the `email` field is masked (`***`) in request logs.

**Existing database:** when you turn encryption on later, plain emails are encrypted automatically at startup.

**To turn it off:** use `o.DisableEmailEncryption(key)`; emails are decrypted back to plain text at startup.
You can then remove the line.

Safety checks:

- If there are encrypted emails and no key is given, or **the key is wrong, the app does not start** (a clear error instead of corrupted data).
- The key must be at least 32 characters (or 32 bytes of base64).
- With encryption on, an email can be at most 128 characters (the encrypted value must fit in the 256-character column).

> ⚠️ **If you lose the key, the emails can't be recovered.** Users can still sign in with their user name, but emails
> have to be entered again. Back up the key somewhere safe.

### Changing the key

If the key leaked, or policy requires renewing it, give the new key and add the old one as `oldKeys`:

```csharp
o.UseEmailEncryption(builder.Configuration["PmEmailKey"]!,
                     oldKeys: builder.Configuration["PmEmailKeyOld"]!);
```

1. At startup, emails encrypted with the old key are decrypted and **re-encrypted with the new key right away**.
   Emails are never stored in plain text in between; login and lookups keep working. The log says how many records moved.
2. The switch completes in a single startup. Then remove `oldKeys` and delete the old key.

- Several old keys can be given: `oldKeys: new[] { old1, old2 }`.
- If any email can't be decrypted with any of the given keys, **the app does not start** and no record is changed.
- If you run several servers, update them all to the new settings at the same time: a server left on the old settings can't read emails encrypted with the new key.
- Old keys can also be given when turning encryption off: `o.DisableEmailEncryption(key, oldKeys: old)`.
- In `appsettings.json`: `"EmailEncryption": { "Enabled": true, "Key": "...", "OldKeys": [ "..." ] }`.

## Frontend helper (pm-client.js)

A ready-made JavaScript file for your frontend (plain HTML, React, Vue, Angular...) handles login, token refresh and
**showing buttons/menus by permission**. It has no dependencies and the package serves it automatically:

| Address | Content |
|---|---|
| `/pm-client.js` | The library |
| `/pm-client.d.ts` | TypeScript definitions |

> The frontend helper only makes the UI easier. **The server always does the real check**: a hidden button's
> request still gets 403 without the permission.

### Plain HTML

```html
<script src="https://api.yourcompany.com/pm-client.js"></script>
<script>
  const pm = PermissionManagerClient.create();   // API address comes from the script's address (…/api/pm)
  pm.bindDom();                                  // apply data-pm-* attributes and keep them up to date
  pm.init();                                     // load permissions if a session is stored

  async function signIn() {
    await pm.login("ali", "Password123");        // user name or email (depending on the login mode)
  }
</script>

<button data-pm-permission="Products.Delete">Delete</button>
<button data-pm-permission="Products.Create" data-pm-mode="disable">Add</button>
<nav data-pm-authenticated>…</nav>
<form data-pm-anonymous>…login form…</form>
```

| Attribute | Visible when |
|---|---|
| `data-pm-permission="A.B"` | The user has the permission. Comma list: **any** of them |
| `data-pm-permission-all="A.B,C.D"` | The user has **all** of them |
| `data-pm-role="Accounting"` | One of the user's roles (SuperAdmin always) |
| `data-pm-authenticated` | Signed in |
| `data-pm-anonymous` | Signed out |
| `data-pm-mode="disable"` | **Disables** instead of hiding |

Elements are hidden with `hidden`. If your CSS sets `display: flex` etc., add: `[hidden] { display: none !important; }`

Working example: run the sample project and open `http://localhost:5080/demo.html` (`samples/SampleApi/wwwroot/demo.html`).

### JavaScript API

```js
const pm = PermissionManagerClient.create({
  baseUrl: "https://api.yourcompany.com/api/pm",   // PermissionManager API
  apiUrl: "https://api.yourcompany.com",           // base for api("GET", "/api/products")
  storage: "local",                                // "local" | "session" | "memory" | your own object
  onSessionExpired: () => location.href = "/login"
});

await pm.login("ali", "Password123");   // errors: err.code = invalid_credentials | account_locked | rate_limited
pm.can("Products.Delete");              // true / false (always true for SuperAdmin)
pm.canAny("Products.Create", "Products.Update");
pm.canAll(["Orders.GetAll", "Orders.Cancel"]);
pm.hasRole("Accounting");
pm.user;                                // { id, userName, isSuperAdmin, roles, permissions }

const products = await pm.api("GET", "/api/products");             // adds the token, returns JSON
await pm.api("POST", "/api/products", { name: "Keyboard" });
const res = await pm.fetch("https://api.yourcompany.com/api/files/1"); // plain fetch with the token

await pm.changePassword("old", "new");
await pm.forgotPassword("ali@company.com", "en");
await pm.resetPassword(tokenFromLink, "new");
await pm.loadUser();                    // reload permissions (e.g. after an admin changed roles)
await pm.logout();                      // the refresh token is revoked on the server too

const stop = pm.subscribe((state, reason) => { /* login | logout | refresh | user | expired */ });
```

Errors are `PmError`s: `err.status`, `err.code` (`forbidden`, `rate_limited`, `session_expired`...),
`err.permission` (missing permission on 403), `err.retryAfterSeconds` (on 429).

Done for you:

- The access token is **silently refreshed** 30 seconds before it expires; on a 401 it refreshes once and retries the request.
- Concurrent requests share **one** refresh call (works with refresh token rotation).
- If the refresh token is invalid too, the session is cleared and `onSessionExpired` is called.
- Signing out in one tab signs out the other tabs too (with `storage: "local"`).

### React

```jsx
import PermissionManagerClient from "./pm-client";      // copy pm-client.js + pm-client.d.ts into your project
import { useSyncExternalStore } from "react";

export const pm = PermissionManagerClient.create({ baseUrl: "https://api.yourcompany.com/api/pm" });
pm.init();

export function usePm() {
  return useSyncExternalStore(pm.subscribe, pm.getState);   // { isAuthenticated, user }
}

export function Can({ permission, children }) {
  usePm();
  return pm.can(permission) ? children : null;
}

// <Can permission="Products.Delete"><button>Delete</button></Can>
```

### Vue

```js
import { reactive } from "vue";
import PermissionManagerClient from "./pm-client";

export const pm = PermissionManagerClient.create({ baseUrl: "https://api.yourcompany.com/api/pm" });
export const auth = reactive({ user: null });
pm.subscribe((state) => { auth.user = state.user; });
pm.init();

// In a template: <button v-if="auth.user && pm.can('Products.Delete')">Delete</button>
```

To copy the files into your project: `src/PermissionManager/Client/pm-client.js` and `pm-client.d.ts`
(or download `/pm-client.js` and `/pm-client.d.ts` from the running app).

Notes:

- If the frontend runs on another address (e.g. `localhost:3000` → API on `localhost:5080`), enable **CORS** on the API:
  `builder.Services.AddCors(...)` + `app.UseCors(...)` (allow the `Authorization` header).
- The token is kept in `localStorage` by default. For stricter security use `storage: "memory"` (signed out on reload) or
  `storage: "session"` (signed out when the tab closes). Either way, protect your site against XSS.
- Turn it off with `"EnableClientScript": false`; change its address with `"ClientScriptPath": "/assets/pm.js"`.

## Cache: Memory or Redis?

User permissions are cached so the database isn't hit on every request. You decide which cache to use in `Program.cs`:

```csharp
builder.Services.AddPermissionManager(o =>
{
    // ...
    o.UseMemoryCache();                     // default, same as writing nothing
    // o.UseRedisCache("localhost:6379");   // Redis
    // o.UseDistributedCache();             // another IDistributedCache registered in your app
});
```

| | Memory (default) | Redis |
|---|---|---|
| When | Single server | Multiple servers / containers / load balancer |
| Setup | None | A running Redis |
| When permissions change | Applied immediately | Applied immediately on all servers |

- In Redis mode the package creates **its own Redis connection** and leaves your app's cache settings alone. Keys are written with the `PermissionManager:` prefix (change it with `UseRedisCache(conn, "MyApp:")`).
- If Redis is unreachable the app doesn't crash: permissions keep being read from the database and a warning is logged.
- You can also choose it from appsettings: `"CacheMode": "Redis", "RedisConnectionString": "localhost:6379"`.
- The cache duration is set with `PermissionCacheDuration` (default 10 minutes).

## Is my data safe?

Yes. The package **never deletes tables or records** at startup:

- It creates the database if it doesn't exist and leaves it alone if it does; it only adds **missing `Pm_` tables and columns**. When a new package version brings new tables or columns, existing databases are upgraded automatically at startup. Existing columns are never dropped or changed. Several instances starting at the same time are handled too.
- Users, roles and assignments stay as they are across restarts.
- Passwords are hashed with salted PBKDF2. Emails can optionally be stored encrypted (see [Email encryption](#email-encryption)).
- New controllers/methods are **added** to the permission list; existing permissions are updated.
- The permission and assignments of a method removed from code are **kept** and marked "Not in code" in the admin UI. If the method comes back, the assignments apply again as before. To clean these up automatically, set `"RemoveStalePermissions": true`.

## Tests

```bash
dotnet test
```

`tests/PermissionManager.Tests` starts the app in memory (TestServer) with its own SQLite database for every test and exercises it over HTTP. Covered: request logging (masking, user/endpoint/query, 4xx/5xx and errors, excluded paths, custom sink, separate database), password rules, changing your own password, forgot / reset password (one-time use, expiry, language, custom link, one email per minute), audit log, error codes, hiding SuperAdmin endpoints from Swagger, refresh tokens (rotation, reuse detection, logout, password change), account lockout, adding new tables to an older database, automatic permission discovery, 401/403 behavior, role permissions and combining multiple roles, no direct user permissions, permission changes applying immediately (Memory and Distributed cache), deactivated/deleted users, all three login methods, email uniqueness, first-admin creation, data surviving a restart, and the admin UI.

## Notes

- Upgrading from an older version: permissions granted directly to users are no longer used. If your database has a `Pm_UserPermissions` table, nothing reads it anymore; you can drop it manually.
- The admin UI keeps the token in the browser tab's `sessionStorage`; it is cleared when the tab closes. Use HTTPS in production.
- **Before going to production**, change `Jwt.SigningKey` and the sample admin password. Keep the key in user-secrets or an environment variable.
- The default cache is in-memory. If you run on multiple servers (load balancer), use `UseRedisCache(...)`; otherwise a permission change on one server reaches the others only after up to `PermissionCacheDuration`.
- Tokens of deleted or deactivated users are rejected immediately, even before they expire.
- Account lockout protects existing accounts. Adding ASP.NET Core rate limiting to the login endpoint is also recommended against mass attempts with non-existent user names.
- New tables are added automatically, but if a future version adds a **column** to an existing table, that is not automatic. That's why new data is kept in separate tables.
- On older SQL Server (2014 and earlier): `db.UseSqlServer(conn, o => o.UseCompatibilityLevel(120))`.
