using System.Text;
using Microsoft.EntityFrameworkCore;
using PermissionManager.Services;

namespace PermissionManager.Options;

public class PermissionManagerOptions
{
    /// <summary>Database provider. Required. E.g. db => db.UseSqlServer(conn).</summary>
    public Action<DbContextOptionsBuilder>? ConfigureDbContext { get; set; }

    /// <summary>Prefix added to table names (Pm_Users, Pm_Roles ...).</summary>
    public string TablePrefix { get; set; } = "Pm_";

    /// <summary>Optional database schema (SQL Server / PostgreSQL).</summary>
    public string? Schema { get; set; }

    /// <summary>Users in this role can access everything.</summary>
    public string SuperAdminRoleName { get; set; } = "SuperAdmin";

    /// <summary>Create missing tables (and columns) at startup.</summary>
    public bool CreateTablesIfMissing { get; set; } = true;

    /// <summary>
    /// Deletes, at startup, the permissions (and their role assignments) of actions that were removed from code.
    /// Default false: nothing is deleted; such permissions are marked "Not in code" in the admin UI.
    /// </summary>
    public bool RemoveStalePermissions { get; set; } = false;

    /// <summary>Should the package configure JWT Bearer authentication? Set to false to use your own scheme.</summary>
    public bool ConfigureJwtAuthentication { get; set; } = true;

    /// <summary>Enable the user/role/permission management API (api/pm/...).</summary>
    public bool EnableManagementApi { get; set; } = true;

    /// <summary>
    /// Hides [SuperAdminOnly] endpoints (including the package's user/role/permission management) from Swagger / OpenAPI.
    /// The endpoints keep working. login, logout, refresh and me stay visible.
    /// </summary>
    public bool HideSuperAdminOnlyFromApiDocs { get; set; } = true;

    /// <summary>Enable the built-in admin UI (EnableManagementApi must be on too).</summary>
    public bool EnableAdminUi { get; set; } = true;

    /// <summary>Admin UI address.</summary>
    public string AdminUiPath { get; set; } = "/pm-admin";

    /// <summary>Serve the frontend helper (pm-client.js). Default true.</summary>
    public bool EnableClientScript { get; set; } = true;

    /// <summary>Frontend helper address. Type definitions are served next to it with the .d.ts extension.</summary>
    public string ClientScriptPath { get; set; } = "/pm-client.js";

    /// <summary>Login method: UserName (default), Email or UserNameOrEmail.</summary>
    public LoginIdentifier LoginWith { get; set; } = LoginIdentifier.UserName;

    /// <summary>Permission cache: Memory (default), Redis or Distributed.</summary>
    public PermissionCacheMode CacheMode { get; set; } = PermissionCacheMode.Memory;

    /// <summary>Redis connection when CacheMode = Redis. E.g. "localhost:6379" or "redis.company.com:6380,password=...,ssl=true".</summary>
    public string? RedisConnectionString { get; set; }

    /// <summary>Prefix of the Redis keys; separates applications sharing the same Redis.</summary>
    public string RedisInstanceName { get; set; } = "PermissionManager:";

    /// <summary>How long user permissions are cached.</summary>
    public TimeSpan PermissionCacheDuration { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>Password rules (length, upper/lower case, digit, symbol).</summary>
    public PasswordPolicySettings Password { get; set; } = new();

    /// <summary>SMTP server used to send email (password reset emails).</summary>
    public SmtpSettings Smtp { get; set; } = new();

    /// <summary>Forgot password / password reset settings.</summary>
    public PasswordResetSettings PasswordReset { get; set; } = new();

    /// <summary>Audit log (who did what, and when).</summary>
    public AuditLogSettings AuditLog { get; set; } = new();

    /// <summary>Request logging (every HTTP request: method, path, IP, user, body...). Off by default.</summary>
    public PermissionManager.RequestLogs.RequestLoggingOptions RequestLogging { get; set; } = new();

    /// <summary>Rate limiting. Off by default; o.UseRateLimiting() turns it on.</summary>
    public PermissionManager.RateLimiting.RateLimitingOptions RateLimiting { get; set; } = new();

    /// <summary>Encrypting email addresses in the database. Off by default.</summary>
    public EmailEncryptionSettings EmailEncryption { get; set; } = new();

    /// <summary>Custom email sender type set with UseEmailSender&lt;T&gt;().</summary>
    internal Type? EmailSenderType { get; set; }

    public JwtSettings Jwt { get; set; } = new();

    public SeedAdminSettings SeedAdmin { get; set; } = new();

    public LockoutSettings Lockout { get; set; } = new();

    /// <summary>Users sign in with user name + password (default).</summary>
    public PermissionManagerOptions LoginWithUserName()
    {
        LoginWith = LoginIdentifier.UserName;
        return this;
    }

    /// <summary>Users sign in with email + password. Email becomes required and unique.</summary>
    public PermissionManagerOptions LoginWithEmail()
    {
        LoginWith = LoginIdentifier.Email;
        return this;
    }

    /// <summary>Users sign in with user name or email + password.</summary>
    public PermissionManagerOptions LoginWithUserNameOrEmail()
    {
        LoginWith = LoginIdentifier.UserNameOrEmail;
        return this;
    }

    /// <summary>
    /// Password rules. E.g. o.UsePasswordPolicy(minLength: 8, requireUppercase: true, requireDigit: true).
    /// </summary>
    public PermissionManagerOptions UsePasswordPolicy(
        int minLength = 8,
        bool requireUppercase = false,
        bool requireLowercase = false,
        bool requireDigit = false,
        bool requireNonAlphanumeric = false)
    {
        Password.MinLength = minLength;
        Password.RequireUppercase = requireUppercase;
        Password.RequireLowercase = requireLowercase;
        Password.RequireDigit = requireDigit;
        Password.RequireNonAlphanumeric = requireNonAlphanumeric;
        return this;
    }

    /// <summary>
    /// Sends email through your own SMTP server (password reset etc.).
    /// E.g. o.UseSmtp("smtp.company.com", 587, "noreply@company.com", "password", fromAddress: "noreply@company.com").
    /// </summary>
    public PermissionManagerOptions UseSmtp(
        string host,
        int port,
        string? userName,
        string? password,
        string fromAddress,
        string? fromName = null,
        bool enableSsl = true)
    {
        Smtp.Host = host;
        Smtp.Port = port;
        Smtp.UserName = userName;
        Smtp.Password = password;
        Smtp.FromAddress = fromAddress;
        Smtp.FromName = fromName;
        Smtp.EnableSsl = enableSsl;
        return this;
    }

    /// <summary>
    /// Uses your own email sender instead of SMTP (SendGrid, Amazon SES, Mailgun...).
    /// T must implement IPmEmailSender; it is created from DI.
    /// </summary>
    public PermissionManagerOptions UseEmailSender<T>() where T : class, PermissionManager.Services.IPmEmailSender
    {
        EmailSenderType = typeof(T);
        return this;
    }

    /// <summary>
    /// Password reset settings. If resetUrl is given, the link in the email points there (your own frontend):
    /// https://app.company.com/reset-password?token=... Otherwise the built-in page of the admin UI is used.
    /// </summary>
    public PermissionManagerOptions UsePasswordReset(string? resetUrl = null, TimeSpan? tokenLifetime = null)
    {
        PasswordReset.Enabled = true;
        PasswordReset.ResetUrl = resetUrl;
        if (tokenLifetime is { } lifetime)
            PasswordReset.TokenLifetime = lifetime;
        return this;
    }

    /// <summary>Audit log settings. retentionDays: entries older than this are deleted at startup (0 = never).</summary>
    public PermissionManagerOptions UseAuditLog(int retentionDays = 90)
    {
        AuditLog.Enabled = true;
        AuditLog.RetentionDays = retentionDays;
        return this;
    }

    /// <summary>
    /// Logs every HTTP request: method, path, query, status, duration, IP, user, headers, request/response body.
    /// Fields such as passwords and tokens are masked. The default target is the database; also:
    /// log.ToLogger() (Serilog → Elastic etc.), log.To&lt;MySink&gt;(), log.ToDatabase(db => db.UseNpgsql(...)).
    /// </summary>
    public PermissionManagerOptions UseRequestLogging(Action<PermissionManager.RequestLogs.RequestLoggingOptions>? configure = null)
    {
        RequestLogging.Enabled = true;
        configure?.Invoke(RequestLogging);
        return this;
    }

    /// <summary>
    /// Turns on rate limiting: a user/IP sending too many requests gets 429 and the server stays up under load.
    /// Defaults: 100 requests per minute per user or IP, 10 per minute per IP on the login/password endpoints.
    /// E.g. o.UseRateLimiting(r => r.GlobalLimit(200, TimeSpan.FromMinutes(1)).AddPolicy("reports", 10, TimeSpan.FromMinutes(1)));
    /// In Program.cs add app.UsePermissionManagerRateLimiting(); after app.UseAuthentication();.
    /// </summary>
    public PermissionManagerOptions UseRateLimiting(Action<PermissionManager.RateLimiting.RateLimitingOptions>? configure = null)
    {
        RateLimiting.Enabled = true;
        configure?.Invoke(RateLimiting);
        return this;
    }

    /// <summary>
    /// Stores user emails encrypted in the database (AES-256-GCM). Login and lookups keep working.
    /// Existing emails are encrypted at startup. Key: at least 32 characters, or 32 bytes of base64
    /// (generate one with: openssl rand -base64 32). If you lose the key the emails can't be recovered; keep it
    /// in an environment variable / secret store, not in code. E.g. o.UseEmailEncryption(builder.Configuration["PmEmailKey"]!);
    /// </summary>
    /// <remarks>
    /// To change the key, pass the old one too: o.UseEmailEncryption(newKey, oldKeys: oldKey).
    /// At startup emails encrypted with the old key are re-encrypted with the new one; then you can remove oldKeys.
    /// </remarks>
    public PermissionManagerOptions UseEmailEncryption(string key, params string[] oldKeys)
    {
        EmailEncryption.Enabled = true;
        EmailEncryption.Key = key;
        EmailEncryption.OldKeys = oldKeys.ToList();
        return this;
    }

    /// <summary>
    /// Turns email encryption off: encrypted emails are decrypted with the given key at startup and stored in plain text.
    /// </summary>
    public PermissionManagerOptions DisableEmailEncryption(string key, params string[] oldKeys)
    {
        EmailEncryption.Enabled = false;
        EmailEncryption.Key = key;
        EmailEncryption.OldKeys = oldKeys.ToList();
        return this;
    }

    /// <summary>Turns the audit log off.</summary>
    public PermissionManagerOptions DisableAuditLog()
    {
        AuditLog.Enabled = false;
        return this;
    }

    /// <summary>Account lockout settings. E.g. o.UseLockout(maxFailedAttempts: 5, duration: TimeSpan.FromMinutes(15)).</summary>
    public PermissionManagerOptions UseLockout(int maxFailedAttempts = 5, TimeSpan? duration = null)
    {
        Lockout.Enabled = true;
        Lockout.MaxFailedAttempts = maxFailedAttempts;
        Lockout.Duration = duration ?? TimeSpan.FromMinutes(15);
        return this;
    }

    /// <summary>Turns account lockout off.</summary>
    public PermissionManagerOptions DisableLockout()
    {
        Lockout.Enabled = false;
        return this;
    }

    /// <summary>Token lifetimes. E.g. o.UseTokenLifetime(TimeSpan.FromMinutes(15), TimeSpan.FromDays(14)).</summary>
    public PermissionManagerOptions UseTokenLifetime(TimeSpan accessToken, TimeSpan? refreshToken = null)
    {
        Jwt.ExpiryMinutes = Math.Max(1, (int)accessToken.TotalMinutes);
        if (refreshToken is { } r)
            Jwt.RefreshTokenExpiryDays = Math.Max(1, (int)r.TotalDays);
        return this;
    }

    /// <summary>Caches permissions in the application's memory (default). Ideal for a single server.</summary>
    public PermissionManagerOptions UseMemoryCache()
    {
        CacheMode = PermissionCacheMode.Memory;
        return this;
    }

    /// <summary>
    /// Caches permissions in Redis. With several servers, permission changes apply everywhere immediately.
    /// The package creates its own Redis connection and doesn't affect the application's other cache settings.
    /// </summary>
    public PermissionManagerOptions UseRedisCache(string connectionString, string? instanceName = null)
    {
        CacheMode = PermissionCacheMode.Redis;
        RedisConnectionString = connectionString;
        if (!string.IsNullOrWhiteSpace(instanceName))
            RedisInstanceName = instanceName;
        return this;
    }

    /// <summary>Uses the IDistributedCache already registered in the application (SQL Server cache etc.).</summary>
    public PermissionManagerOptions UseDistributedCache()
    {
        CacheMode = PermissionCacheMode.Distributed;
        return this;
    }

    /// <summary>
    /// Defines the first admin user. If the database has no users, it is created at the first startup
    /// in the SuperAdmin role. Does nothing if users already exist.
    /// With email login the first argument can be an email: UseAdmin("admin@company.com", "password").
    /// </summary>
    public PermissionManagerOptions UseAdmin(string userName, string password, string? email = null)
    {
        SeedAdmin.Enabled = true;
        SeedAdmin.UserName = userName;
        SeedAdmin.Password = password;
        SeedAdmin.Email = email;
        return this;
    }

    internal void Validate()
    {
        if (ConfigureDbContext is null)
            throw new InvalidOperationException(
                "PermissionManager: ConfigureDbContext must be set. E.g. o.ConfigureDbContext = db => db.UseSqlServer(conn);");

        if (ConfigureJwtAuthentication && Encoding.UTF8.GetByteCount(Jwt.SigningKey ?? string.Empty) < 32)
            throw new InvalidOperationException(
                "PermissionManager: Jwt.SigningKey must be at least 32 bytes (32 characters).");

        if (EnableAdminUi && (string.IsNullOrWhiteSpace(AdminUiPath) || !AdminUiPath.StartsWith('/') || AdminUiPath.Trim('/').Length == 0))
            throw new InvalidOperationException("PermissionManager: AdminUiPath must start with '/' (e.g. \"/pm-admin\").");

        if (EnableClientScript && (string.IsNullOrWhiteSpace(ClientScriptPath) || !ClientScriptPath.StartsWith('/') || !ClientScriptPath.EndsWith(".js", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("PermissionManager: ClientScriptPath must start with '/' and end with .js (e.g. \"/pm-client.js\").");

        if (CacheMode == PermissionCacheMode.Redis && string.IsNullOrWhiteSpace(RedisConnectionString))
            throw new InvalidOperationException(
                "PermissionManager: Redis cache selected but no connection given. E.g. o.UseRedisCache(\"localhost:6379\");");

        if (Lockout.Enabled && (Lockout.MaxFailedAttempts < 1 || Lockout.Duration <= TimeSpan.Zero))
            throw new InvalidOperationException("PermissionManager: Lockout.MaxFailedAttempts must be at least 1 and Lockout.Duration greater than zero.");

        if (Password.MinLength < 1)
            throw new InvalidOperationException("PermissionManager: Password.MinLength must be at least 1.");

        if (!string.IsNullOrWhiteSpace(Smtp.Host) && string.IsNullOrWhiteSpace(Smtp.FromAddress))
            throw new InvalidOperationException("PermissionManager: Smtp.FromAddress (sender address) must be set.");

        if (Jwt.ExpiryMinutes < 1 || Jwt.RefreshTokenExpiryDays < 1)
            throw new InvalidOperationException("PermissionManager: Jwt.ExpiryMinutes and Jwt.RefreshTokenExpiryDays must be at least 1.");

        if (string.IsNullOrWhiteSpace(SuperAdminRoleName))
            throw new InvalidOperationException("PermissionManager: SuperAdminRoleName can't be empty.");

        RateLimiting.Validate();

        if (EmailEncryption.Enabled && string.IsNullOrWhiteSpace(EmailEncryption.Key))
            throw new InvalidOperationException("PermissionManager: email encryption is on but no key was given (EmailEncryption.Key).");
        if (!string.IsNullOrWhiteSpace(EmailEncryption.Key))
            PermissionManager.Security.PmEmailProtector.KeyBytes(EmailEncryption.Key);   // is the key valid?
        if (EmailEncryption.OldKeys.Count > 0 && string.IsNullOrWhiteSpace(EmailEncryption.Key))
            throw new InvalidOperationException("PermissionManager: EmailEncryption.OldKeys given without a current key (Key).");
        foreach (var oldKey in EmailEncryption.OldKeys.Where(k => !string.IsNullOrWhiteSpace(k)))
            PermissionManager.Security.PmEmailProtector.KeyBytes(oldKey);
    }
}

/// <summary>What users sign in with.</summary>
public enum LoginIdentifier
{
    /// <summary>User name + password (default).</summary>
    UserName,

    /// <summary>Email + password. Email is required and unique for every user.</summary>
    Email,

    /// <summary>User name or email + password.</summary>
    UserNameOrEmail
}

/// <summary>Email encryption settings.</summary>
public class EmailEncryptionSettings
{
    /// <summary>When on, emails are written encrypted and existing plain emails are encrypted at startup.</summary>
    public bool Enabled { get; set; }

    /// <summary>Key (at least 32 characters or 32 bytes of base64). If given while off, encrypted emails are decrypted at startup.</summary>
    public string? Key { get; set; }

    /// <summary>
    /// Old key(s) when changing the key. Used only for decrypting; at startup emails encrypted with them
    /// are re-encrypted with Key. Empty it once the switch is done.
    /// </summary>
    public List<string> OldKeys { get; set; } = new();
}

public class JwtSettings
{
    public string Issuer { get; set; } = "PermissionManager";
    public string Audience { get; set; } = "PermissionManager";
    public string SigningKey { get; set; } = string.Empty;

    /// <summary>Access token lifetime. Keep it short when refresh tokens are on.</summary>
    public int ExpiryMinutes { get; set; } = 15;

    /// <summary>Also return a refresh token in the login response?</summary>
    public bool EnableRefreshTokens { get; set; } = true;

    /// <summary>Refresh token lifetime (days). Each refresh issues a new token and revokes the old one.</summary>
    public int RefreshTokenExpiryDays { get; set; } = 14;
}

public class PasswordPolicySettings
{
    public int MinLength { get; set; } = 6;
    public bool RequireUppercase { get; set; }
    public bool RequireLowercase { get; set; }
    public bool RequireDigit { get; set; }
    public bool RequireNonAlphanumeric { get; set; }
}

public class SmtpSettings
{
    /// <summary>SMTP server. SMTP isn't used when empty.</summary>
    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    public string? UserName { get; set; }
    public string? Password { get; set; }
    public bool EnableSsl { get; set; } = true;
    public string? FromAddress { get; set; }
    public string? FromName { get; set; }

    internal bool IsConfigured => !string.IsNullOrWhiteSpace(Host) && !string.IsNullOrWhiteSpace(FromAddress);
}

public class PasswordResetSettings
{
    /// <summary>Is forgot password on? An email sender (SMTP or custom) must be configured.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>How long a reset link stays valid.</summary>
    public TimeSpan TokenLifetime { get; set; } = TimeSpan.FromMinutes(30);

    /// <summary>
    /// Page the link in the email points to (e.g. your own frontend). ?token=... is appended.
    /// When empty, the built-in reset page of the admin UI is used.
    /// </summary>
    public string? ResetUrl { get; set; }

    /// <summary>Email language when the request doesn't give one. "tr" or "en".</summary>
    public string DefaultLanguage { get; set; } = "en";

    /// <summary>Application name shown in the email.</summary>
    public string AppName { get; set; } = "PermissionManager";
}

public class AuditLogSettings
{
    public bool Enabled { get; set; } = true;

    /// <summary>Entries older than this many days are deleted at startup. 0 = never.</summary>
    public int RetentionDays { get; set; } = 90;
}

public class LockoutSettings
{
    /// <summary>Temporarily lock the account after repeated wrong passwords.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Number of wrong attempts before locking.</summary>
    public int MaxFailedAttempts { get; set; } = 5;

    /// <summary>Lock duration.</summary>
    public TimeSpan Duration { get; set; } = TimeSpan.FromMinutes(15);
}

public class SeedAdminSettings
{
    /// <summary>The first admin is created when the database has no users.</summary>
    public bool Enabled { get; set; } = true;
    public string UserName { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string? Email { get; set; }
}
