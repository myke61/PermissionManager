# PermissionManager.AspNetCore

Global authentication and **controller/method-level authorization** for ASP.NET Core, with a built-in admin UI.

- Every `Controller.Action` (and minimal API endpoint with `.RequirePermission()`) is **discovered automatically** and stored as a permission.
- One **global filter** protects every controller; no `[Authorize]` attributes needed.
- **Users → roles → permissions**, managed from the embedded admin UI at `/pm-admin`.
- JWT + rotating refresh tokens, active sessions (sign out a device instantly), account lockout, password rules, forgot password (your SMTP).
- Rate limiting, audit log, request logging (database / ILogger / custom sink), optional email encryption.
- Frontend helper `/pm-client.js` (login, token refresh, `pm.can("Products.Delete")`, hide buttons with `data-pm-permission`).
- Works with any EF Core relational database; tables are created and upgraded automatically.
- Targets .NET 10 (LTS) and .NET 11.

> The package has its own user store (`Pm_Users`). It does not plug into an existing ASP.NET Core Identity user table.

## Quick start

```bash
dotnet add package PermissionManager.AspNetCore --prerelease
dotnet add package Npgsql.EntityFrameworkCore.PostgreSQL   # or the EF Core provider for your database
```

```csharp
builder.Services.AddControllers();

builder.Services.AddPermissionManager(o =>
{
    o.ConfigureDbContext = db => db.UseNpgsql(builder.Configuration.GetConnectionString("Default"));
    o.Jwt.SigningKey = builder.Configuration["Jwt:SigningKey"]!;          // at least 32 characters
    o.UseAdmin("admin", builder.Configuration["AdminPassword"]!);          // first SuperAdmin
});

var app = builder.Build();
await app.InitializePermissionManagerAsync();   // creates/updates tables, syncs permissions, seeds the admin

app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.Run();
```

Open `/pm-admin`, sign in as the admin, create roles, tick the permissions they get, and assign roles to users.
Clients sign in with `POST /api/pm/auth/login` and send the returned token as `Authorization: Bearer ...`.

```csharp
[PermissionGroup("Products")]
public class ProductsController : ControllerBase
{
    [HttpDelete("{id:int}")]
    [PermissionDisplay("Delete product")]          // optional human-readable name → permission "Products.Delete"
    public IActionResult Delete(int id) => NoContent();

    [AllowAnonymous]        public IActionResult Public() => Ok();      // public
    [SkipPermissionCheck]   public IActionResult Mine() => Ok();        // any signed-in user
    [SuperAdminOnly]        public IActionResult Admin() => Ok();       // SuperAdmin only
}

app.MapGet("/api/reports/daily", () => ...).RequirePermission("Reports.Daily");   // minimal APIs
```

## Documentation

Full documentation (all settings, rate limiting, sessions, request logging, email encryption, frontend helper, management API):
**https://github.com/myke61/PermissionManager**
