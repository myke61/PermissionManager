using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();

// --- PermissionManager: one-line setup ---
builder.Services.AddPermissionManager(options =>
{
    builder.Configuration.GetSection("PermissionManager").Bind(options);
    options.ConfigureDbContext = db =>
        db.UseNpgsql(builder.Configuration.GetConnectionString("PostgresDb"));
    // SQLite:     db.UseSqlite(builder.Configuration.GetConnectionString("PermissionDb"));
    // SQL Server: db.UseSqlServer(builder.Configuration.GetConnectionString("..."));  (needs the Microsoft.EntityFrameworkCore.SqlServer package)

    // Login method: user name (default), email, or either one.
    options.LoginWithUserName();
    // options.LoginWithEmail();               // email + password (email becomes required and unique)
    // options.LoginWithUserNameOrEmail();     // user name or email + password

    // First admin: created with these details when the database has no users.
    // With email login: options.UseAdmin("admin@company.com", "Admin123!");
    // In production don't put the password in code: options.UseAdmin("admin", builder.Configuration["AdminPassword"]!);
    options.UseAdmin("admin", "Admin123!");

    // Account lockout: 15 minutes after 5 wrong attempts (also configurable via "Lockout" in appsettings)
    // options.UseLockout(maxFailedAttempts: 5, duration: TimeSpan.FromMinutes(15));

    // Token lifetimes: access 15 min, refresh 14 days (also configurable via "Jwt" in appsettings)
    // options.UseTokenLifetime(TimeSpan.FromMinutes(15), TimeSpan.FromDays(14));

    // Password rules (default: at least 6 characters)
    // options.UsePasswordPolicy(minLength: 8, requireUppercase: true, requireDigit: true);

    // Your own SMTP server for forgot-password emails (can also be set via "Smtp" in appsettings)
    // options.UseSmtp("smtp.company.com", 587, "noreply@company.com", builder.Configuration["SmtpPassword"], fromAddress: "noreply@company.com", fromName: "Company");
    // If your own frontend has a reset page: options.UsePasswordReset("https://app.company.com/reset-password");

    // Audit log: on by default, entries older than 90 days are deleted
    // options.UseAuditLog(retentionDays: 180);   // or options.DisableAuditLog();

    // Request logging: logs every request with method, path, IP, user, headers and bodies.
    // Password and token fields are masked. Shown on the "Request logs" page of the admin UI.
    options.UseRequestLogging(log =>
    {
        log.RetentionDays = 30;
        // log.ToLogger();                                   // Elastic / Seq / files via Serilog etc.
        // log.To<ElasticRequestLogSink>();                  // your own target (IPmRequestLogSink)
        // log.ToDatabase(db => db.UseNpgsql("...logdb...")); // logs in a separate database
        // log.Exclude("/health", "/metrics");
        // log.CaptureResponseBody = false;
    });

    // Rate limiting: a user/IP sending too many requests gets 429; the server stays up under load.
    // Defaults: 100 requests per minute per user or IP; 10 per minute per IP on the login/password endpoints.
    options.UseRateLimiting(r =>
    {
        r.GlobalLimit(100, TimeSpan.FromMinutes(1));
        r.AuthLimit(10, TimeSpan.FromMinutes(1));
        r.AddPolicy("reports", 5, TimeSpan.FromMinutes(1));   // [EnableRateLimiting("reports")] / .RequireRateLimiting("reports")
        // r.Exclude("/health");
        // r.DisableGlobalLimit();
    });

    // Store emails encrypted in the database (AES-256-GCM). Keep the key in an environment variable / secret store, not in code.
    // Generate one with: openssl rand -base64 32      If you lose the key the emails can't be recovered!
    // options.UseEmailEncryption(builder.Configuration["PmEmailKey"]!);

    // Permission cache: application memory by default. Running several servers? Use Redis:
    options.UseRedisCache("localhost:6379");
    // options.UseRedisCache(builder.Configuration.GetConnectionString("Redis")!);
});

// ASP.NET Core's built-in OpenAPI generator (/openapi/v1.json)
builder.Services.AddOpenApi();

var app = builder.Build();

// Creates the tables, syncs controller/action permissions and adds the first admin.
await app.InitializePermissionManagerAsync();

// wwwroot/demo.html: frontend helper (/pm-client.js) example → http://localhost:5080/demo.html
app.UseStaticFiles();

app.MapOpenApi();

// Swagger UI is used only as a UI.
// The token from the login response is stored and added to every following request.
app.UseSwaggerUI(ui =>
{
    ui.SwaggerEndpoint("/openapi/v1.json", "Sample API v1");
    ui.UseResponseInterceptor(
        "(res) => { try { if (res.url && res.url.endsWith('/api/pm/auth/login') && res.ok && res.obj && res.obj.accessToken) { localStorage.setItem('pm_token', res.obj.accessToken); } } catch (e) {} return res; }");
    ui.UseRequestInterceptor(
        "(req) => { var t = localStorage.getItem('pm_token'); if (t && !req.url.endsWith('/api/pm/auth/login')) { req.headers['Authorization'] = 'Bearer ' + t; } return req; }");
});

app.UseAuthentication();
app.UsePermissionManagerRateLimiting();   // rate limiting (after UseAuthentication)
app.UseAuthorization();

app.MapControllers();

// ---- Minimal API example ----
// With RequirePermission("Reports") on the group, each endpoint's permission is "Reports.<WithName>".
var reports = app.MapGroup("/api/reports")
    .RequirePermission("Reports")
    .WithPermissionGroup("Reports")
    .RequireRateLimiting("reports")      // 5 requests per minute
    .WithTags("Reports");

reports.MapGet("/daily", () => Results.Ok(new { Date = DateOnly.FromDateTime(DateTime.UtcNow), Orders = 12, Revenue = 4520m }))
    .WithName("Daily")
    .WithPermissionDisplay("View daily report");

reports.MapGet("/monthly", () => Results.Ok(new { Month = DateTime.UtcNow.ToString("yyyy-MM"), Orders = 310, Revenue = 118400m }))
    .WithName("Monthly")
    .WithPermissionDisplay("View monthly report", "Includes revenue and order summary");

// Inside the group but needs no permission (signing in is enough)
reports.MapGet("/ping", () => Results.Ok("pong")).SkipPermissionCheck();

// A full permission key for a single endpoint
app.MapPost("/api/reports/export", () => Results.Ok(new { File = "report.xlsx" }))
    .RequirePermission("Reports.Export")
    .WithPermissionDisplay("Export report")
    .WithTags("Reports");

app.Run();
